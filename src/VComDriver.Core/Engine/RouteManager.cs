using VComDriver.Core.Driver;
using VComDriver.Core.Model;
using VComDriver.Core.Util;

namespace VComDriver.Core.Engine;

public sealed class RouteValidationException : Exception
{
    public RouteValidationException(string message) : base(message)
    {
    }
}

/// <summary>Owns the configured routes: provisions driver pairs, persists the config, starts and stops runtimes.</summary>
public sealed class RouteManager : IDisposable
{
    private readonly IVirtualPortDriver _driver;
    private readonly ConfigStore _store;
    private readonly TrafficHub _hub;
    private readonly object _lock = new();
    private readonly List<RouteRuntime> _runtimes = new();

    public RouteManager(IVirtualPortDriver driver, ConfigStore store, TrafficHub hub)
    {
        _driver = driver;
        _store = store;
        _hub = hub;
    }

    public AppConfig Config { get; private set; } = new();

    public event Action<RouteRuntime>? RouteStateChanged;

    public IReadOnlyList<RouteRuntime> Runtimes
    {
        get
        {
            lock (_lock)
            {
                return _runtimes.ToList();
            }
        }
    }

    public void Load()
    {
        lock (_lock)
        {
            Config = _store.Load();
            foreach (var definition in Config.Routes)
            {
                Attach(Build(definition));
            }
        }
    }

    public void SaveConfig()
    {
        lock (_lock)
        {
            _store.Save(Config);
        }
    }

    public RouteDefinition? FindDefinition(Guid id)
    {
        lock (_lock)
        {
            return Config.Routes.FirstOrDefault(r => r.Id == id);
        }
    }

    public void StartAutoStartRoutes()
    {
        foreach (var runtime in Runtimes.Where(r => r.Definition.AutoStart || r.IsPassive))
        {
            runtime.Start();
        }
    }

    /// <summary>COM names already taken by Windows or by configured routes.</summary>
    public HashSet<string> GetReservedPortNames()
    {
        var names = new HashSet<string>(PortNames.Existing(), StringComparer.OrdinalIgnoreCase);
        lock (_lock)
        {
            foreach (var route in Config.Routes)
            {
                names.UnionWith(route.VisiblePorts());
            }
        }
        return names;
    }

    /// <summary>Names a new port should not be offered: taken ones plus numbers Windows keeps for other devices.</summary>
    public HashSet<string> GetNamesToAvoid()
    {
        var names = GetReservedPortNames();
        names.UnionWith(PortNames.Reserved());
        return names;
    }

    /// <summary>Requested names that are free to use but still logged in the Windows COM port database,
    /// so com0com will ask before taking them.</summary>
    public async Task<IReadOnlyList<string>> FindReservedNamesAsync(IEnumerable<string> requested, CancellationToken ct = default)
    {
        var taken = GetReservedPortNames();
        foreach (var pair in await _driver.ListPairsAsync(ct))
        {
            taken.UnionWith(new[] { pair.PortNameA, pair.PortNameB }.OfType<string>());
        }

        var reserved = PortNames.Reserved();
        return requested
            .Select(p => PortNames.TryNormalize(p, out var name) ? name : null)
            .OfType<string>()
            .Where(name => reserved.Contains(name) && !taken.Contains(name))
            .Distinct()
            .ToList();
    }

    /// <summary>State of every COM name Windows, the driver or a route knows about.</summary>
    public async Task<PortOverview> GetPortOverviewAsync(CancellationToken ct = default)
    {
        var virtualNames = (await _driver.ListPairsAsync(ct))
            .SelectMany(p => new[] { p.PortNameA, p.PortNameB })
            .OfType<string>()
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var devices = await Task.Run(PortDevices.AllDeviceNames, ct);

        List<RouteDefinition> routes;
        lock (_lock)
        {
            routes = Config.Routes.ToList();
        }

        var avoid = GetNamesToAvoid();
        avoid.UnionWith(virtualNames);

        var ports = await Task.WhenAll(avoid
            .Where(name => PortNames.TryNormalize(name, out _))
            .OrderBy(PortNames.Number)
            .Select(name => DescribeAsync(name, routes, virtualNames, devices)));
        return new PortOverview(ports, PortNames.SuggestFree(avoid, 8, start: 1));
    }

    private async Task<PortStatus> DescribeAsync(string name, List<RouteDefinition> routes, HashSet<string> virtualNames,
        Dictionary<string, string> devices)
    {
        bool Is(string? other) => string.Equals(name, other, StringComparison.OrdinalIgnoreCase);

        var provider = routes.FirstOrDefault(r => r.VisiblePorts().Any(Is));
        var device = provider is not null ? $"Virtual port of route \"{provider.Name}\""
            : virtualNames.Contains(name) ? "com0com virtual port"
            : devices.GetValueOrDefault(name);

        if (!PortDevices.DosDeviceExists(name))
        {
            return provider is not null || virtualNames.Contains(name)
                ? new PortStatus(name, PortAvailability.NotWorking, device, "Windows has not started this virtual port.")
                : new PortStatus(name, PortAvailability.Reserved, device,
                    device is null ? "Number kept by Windows; no matching device found." : "Number kept for this device, which is not connected.");
        }

        var (state, detail) = await PortProbe.CheckAsync(name);
        if (state == PortAvailability.Busy)
        {
            var user = Runtimes.FirstOrDefault(r => r.State == RouteState.Running &&
                (Is(r.Definition.SourcePort) || r.Definition.SourcePorts.Any(Is) || Is(r.Definition.Printer.SerialPort)));
            if (user is not null)
            {
                detail = $"In use by route \"{user.Definition.Name}\".";
            }
        }
        return new PortStatus(name, state, device, detail);
    }

    public async Task<RouteRuntime> CreateAsync(RouteDefinition definition, CancellationToken ct = default)
    {
        var driverPairs = await _driver.ListPairsAsync(ct);
        Validate(definition, driverPairs);

        var requests = definition.Kind switch
        {
            RouteKind.Pair when !definition.MonitorTraffic =>
                new List<PairRequest> { new(definition.PortA, definition.PortB, definition.EmulateBaudRate) },
            RouteKind.Pair =>
                new List<PairRequest> { new(definition.PortA, null), new(definition.PortB, null) },
            RouteKind.Split =>
                definition.VirtualPorts.Select(v => new PairRequest(v, null)).ToList(),
            _ =>
                new List<PairRequest> { new(definition.VirtualPorts[0], null) },
        };

        // Reuse working pairs that already provide the port with a hidden end and belong to no route
        // (e.g. made by hand with setupc); create the rest.
        var adopted = requests.Select(r => r.PortNameB is null ? FindAdoptable(r.PortNameA, driverPairs) : null).ToList();
        var toCreate = requests.Where((_, i) => adopted[i] is null).ToList();
        var fresh = toCreate.Count > 0 ? await _driver.CreatePairsAsync(toCreate, ct) : Array.Empty<VirtualPairInfo>();
        var next = 0;
        var created = adopted.Select(a => a ?? fresh[next++]).ToList();

        definition.Pairs = created.Select((pair, i) => new ProvisionedPair
        {
            DriverIndex = pair.Index,
            VisiblePort = requests[i].PortNameA!,
            InternalPort = pair.OpenNameB,
        }).ToList();

        RouteRuntime runtime;
        lock (_lock)
        {
            Config.Routes.Add(definition);
            _store.Save(Config);
            runtime = Build(definition);
            Attach(runtime);
        }

        if (definition.AutoStart || runtime.IsPassive)
        {
            await Task.Run(runtime.Start, ct);
        }
        return runtime;
    }

    public async Task DeleteAsync(RouteRuntime runtime, CancellationToken ct = default)
    {
        await Task.Run(runtime.Stop, ct);
        await _driver.RemovePairsAsync(runtime.Definition.Pairs.Select(p => p.DriverIndex).ToList(), ct);

        lock (_lock)
        {
            runtime.StateChanged -= OnRuntimeStateChanged;
            _runtimes.Remove(runtime);
            Config.Routes.Remove(runtime.Definition);
            _store.Save(Config);
        }
    }

    private RouteRuntime Build(RouteDefinition d)
    {
        static EndpointSpec Hidden(ProvisionedPair p) =>
            new(p.InternalPort, p.VisiblePort, new SerialSettings { BaudRate = 115200 });

        if (d.Pairs.Count == 0 && !d.IsPassive)
        {
            return new PassivePairRuntime(d, _hub); // damaged config entry; shown, can be deleted
        }

        return d.Kind switch
        {
            RouteKind.Pair when d.IsPassive => new PassivePairRuntime(d, _hub),
            RouteKind.Pair => new HubRuntime(d, _hub, Hidden(d.Pairs[0]), d.Pairs.Skip(1).Select(Hidden).ToList()),
            RouteKind.Split => new HubRuntime(d, _hub,
                new EndpointSpec(d.SourcePort!, d.SourcePort!, d.SourceSettings),
                d.Pairs.Select(Hidden).ToList()),
            RouteKind.Join => new HubRuntime(d, _hub, Hidden(d.Pairs[0]),
                d.SourcePorts.Select(s => new EndpointSpec(s, s, d.SourceSettings)).ToList()),
            RouteKind.Printer when d.Printer.Target == PrintTarget.SerialPort => new HubRuntime(d, _hub, Hidden(d.Pairs[0]),
                new[] { new EndpointSpec(d.Printer.SerialPort, d.Printer.SerialPort, d.SourceSettings) }),
            RouteKind.Printer => new PrinterRuntime(d, _hub),
            _ => throw new NotSupportedException(d.Kind.ToString()),
        };
    }

    private void Attach(RouteRuntime runtime)
    {
        runtime.StateChanged += OnRuntimeStateChanged;
        _runtimes.Add(runtime);
    }

    private void OnRuntimeStateChanged(RouteRuntime runtime) => RouteStateChanged?.Invoke(runtime);

    private void Validate(RouteDefinition d, IReadOnlyList<VirtualPairInfo> driverPairs)
    {
        d.Name = (d.Name ?? "").Trim();
        if (d.Name.Length == 0)
        {
            throw new RouteValidationException("Enter a name for this route.");
        }

        lock (_lock)
        {
            if (Config.Routes.Any(r => r.Name.Equals(d.Name, StringComparison.OrdinalIgnoreCase)))
            {
                throw new RouteValidationException($"A route named \"{d.Name}\" already exists.");
            }
        }

        var existing = new HashSet<string>(PortNames.Existing(), StringComparer.OrdinalIgnoreCase);
        var reserved = GetReservedPortNames();
        foreach (var pair in driverPairs)
        {
            if (pair.PortNameA is { } a)
            {
                reserved.Add(a);
            }
            if (pair.PortNameB is { } b)
            {
                reserved.Add(b);
            }
        }

        var newPorts = new List<string>();
        switch (d.Kind)
        {
            case RouteKind.Pair:
                d.PortA = Require(d.PortA, "port A");
                d.PortB = Require(d.PortB, "port B");
                newPorts.Add(d.PortA);
                newPorts.Add(d.PortB);
                break;

            case RouteKind.Split:
                d.SourcePort = Require(d.SourcePort, "the port to split");
                if (!existing.Contains(d.SourcePort))
                {
                    throw new RouteValidationException($"{d.SourcePort} was not found on this computer.");
                }
                d.VirtualPorts = d.VirtualPorts.Select(v => Require(v, "the virtual ports")).ToList();
                if (d.VirtualPorts.Count == 0)
                {
                    throw new RouteValidationException("Add at least one virtual port for applications to open.");
                }
                newPorts.AddRange(d.VirtualPorts);
                break;

            case RouteKind.Join:
                d.VirtualPorts = new List<string> { Require(d.VirtualPorts.FirstOrDefault(), "the joined port") };
                d.SourcePorts = d.SourcePorts.Select(s => Require(s, "the source ports"))
                    .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                if (d.SourcePorts.Count == 0)
                {
                    throw new RouteValidationException("Select at least one source port to join.");
                }
                var missing = d.SourcePorts.FirstOrDefault(s => !existing.Contains(s));
                if (missing is not null)
                {
                    throw new RouteValidationException($"{missing} was not found on this computer.");
                }
                newPorts.AddRange(d.VirtualPorts);
                break;

            case RouteKind.Printer:
                d.VirtualPorts = new List<string> { Require(d.VirtualPorts.FirstOrDefault(), "the printer port") };
                switch (d.Printer.Target)
                {
                    case PrintTarget.WindowsPrinter when !PrinterRuntime.IsPrinterInstalled(d.Printer.PrinterName):
                        throw new RouteValidationException("Choose an installed Windows printer.");
                    case PrintTarget.UsbPort when string.IsNullOrWhiteSpace(d.Printer.UsbPort):
                        throw new RouteValidationException("Choose the USB printer port. Switch the printer on and click Refresh if it is not listed.");
                    case PrintTarget.SerialPort:
                        d.Printer.SerialPort = Require(d.Printer.SerialPort, "the printer's COM port");
                        if (!existing.Contains(d.Printer.SerialPort))
                        {
                            throw new RouteValidationException($"{d.Printer.SerialPort} was not found on this computer. Plug in the adapter first.");
                        }
                        break;
                }
                newPorts.AddRange(d.VirtualPorts);
                if (d.Printer.Target == PrintTarget.SerialPort && newPorts.Contains(d.Printer.SerialPort, StringComparer.OrdinalIgnoreCase))
                {
                    throw new RouteValidationException("The virtual port and the printer's COM port must be different.");
                }
                break;
        }

        var duplicate = newPorts.GroupBy(p => p, StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Count() > 1);
        if (duplicate is not null)
        {
            throw new RouteValidationException($"{duplicate.Key} is used more than once.");
        }

        // A port backed by an unused pair with a hidden end is reused instead of created (not for plain pairs,
        // whose two ends are both visible).
        var hiddenEndRoute = d.Kind != RouteKind.Pair || d.MonitorTraffic;
        var taken = newPorts.FirstOrDefault(p => reserved.Contains(p) && !(hiddenEndRoute && FindAdoptable(p, driverPairs) is not null));
        if (taken is not null)
        {
            throw new RouteValidationException(DescribeTakenPort(taken, driverPairs));
        }
    }

    /// <summary>An existing, working pair whose visible end is <paramref name="port"/>, whose other end is hidden,
    /// and which no route owns.</summary>
    private VirtualPairInfo? FindAdoptable(string? port, IReadOnlyList<VirtualPairInfo> driverPairs)
    {
        if (port is null)
        {
            return null;
        }

        HashSet<int> owned;
        lock (_lock)
        {
            owned = Config.Routes.SelectMany(r => r.Pairs).Select(p => p.DriverIndex).ToHashSet();
        }

        return driverPairs.FirstOrDefault(p =>
            string.Equals(p.PortNameA, port, StringComparison.OrdinalIgnoreCase) &&
            p.PortNameB is null &&
            !owned.Contains(p.Index) &&
            Com0comDriver.MissingDevices(new[] { p }).Count == 0);
    }

    /// <summary>Says what already holds a COM name and how to free it.</summary>
    private string DescribeTakenPort(string port, IReadOnlyList<VirtualPairInfo> driverPairs)
    {
        lock (_lock)
        {
            var route = Config.Routes.FirstOrDefault(r => r.VisiblePorts().Contains(port, StringComparer.OrdinalIgnoreCase));
            if (route is not null)
            {
                return $"{port} is already used by the route \"{route.Name}\". Delete that route first, or choose a different port name.";
            }
        }

        var pair = driverPairs.FirstOrDefault(p =>
            string.Equals(p.PortNameA, port, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(p.PortNameB, port, StringComparison.OrdinalIgnoreCase));
        if (pair is not null)
        {
            return $"{port} is a com0com virtual port left over from earlier (driver pair {pair.Index}), not managed by this app. " +
                   "Open the Driver page, remove that pair, then create this port again.";
        }

        var device = PortDevices.FindDeviceName(port);
        if (device is not null)
        {
            return $"{port} belongs to \"{device}\" on this computer. Choose a different port name, or give that device another number: " +
                   "Device Manager → Ports (COM & LPT) → the device → Properties → Port Settings → Advanced → COM Port Number.";
        }

        return $"{port} already exists on this computer. Choose a different port name.";
    }

    private static string Require(string? value, string what) =>
        PortNames.TryNormalize(value, out var name)
            ? name
            : throw new RouteValidationException($"Enter a valid COM port name for {what} (for example COM10).");

    public void Dispose()
    {
        foreach (var runtime in Runtimes)
        {
            runtime.Stop();
        }
    }
}

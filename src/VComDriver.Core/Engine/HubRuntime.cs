using VComDriver.Core.Model;

namespace VComDriver.Core.Engine;

public sealed record EndpointSpec(string OpenName, string DisplayName, SerialSettings Settings);

/// <summary>
/// Connects one primary port to N secondary ports:
/// data read from the primary goes to every secondary, data read from any secondary goes to the primary.
/// <list type="bullet">
/// <item>Split: primary = real port, secondaries = hidden ends of the virtual ports apps open.</item>
/// <item>Join: primary = hidden end of the joined virtual port, secondaries = the source ports.</item>
/// <item>Monitored pair: primary/secondary = hidden ends of the two virtual ports.</item>
/// </list>
/// </summary>
public sealed class HubRuntime : RouteRuntime
{
    private readonly EndpointSpec _primarySpec;
    private readonly IReadOnlyList<EndpointSpec> _secondarySpecs;
    private readonly object _signalLock = new();
    private PortEndpoint? _primary;
    private List<PortEndpoint> _secondaries = new();
    private string _secondaryLabel = "";

    public HubRuntime(RouteDefinition definition, TrafficHub hub, EndpointSpec primary, IReadOnlyList<EndpointSpec> secondaries)
        : base(definition, hub)
    {
        _primarySpec = primary;
        _secondarySpecs = secondaries;
    }

    protected override void OnStart()
    {
        var opened = new List<PortEndpoint>();
        try
        {
            var primary = OpenEndpoint(_primarySpec, opened);
            var secondaries = _secondarySpecs.Select(s => OpenEndpoint(s, opened)).ToList();
            _primary = primary;
            _secondaries = secondaries;
        }
        catch
        {
            foreach (var endpoint in opened)
            {
                endpoint.Dispose();
            }
            _primary = null;
            _secondaries = new();
            throw;
        }

        _secondaryLabel = string.Join(", ", _secondaries.Select(s => s.DisplayName));
        _primary.DataReceived += OnPrimaryData;
        foreach (var secondary in _secondaries)
        {
            secondary.DataReceived += OnSecondaryData;
        }

        foreach (var endpoint in opened)
        {
            endpoint.PinsChanged += _ => UpdateSignals();
            endpoint.Error += (ep, message) => SetDetail($"{ep.DisplayName}: {message}");
        }

        UpdateSignals();
    }

    protected override void OnStop()
    {
        _primary?.Dispose();
        foreach (var secondary in _secondaries)
        {
            secondary.Dispose();
        }
        _primary = null;
        _secondaries = new();
    }

    private static PortEndpoint OpenEndpoint(EndpointSpec spec, List<PortEndpoint> opened)
    {
        var endpoint = new PortEndpoint(spec.OpenName, spec.DisplayName, spec.Settings);
        opened.Add(endpoint);
        endpoint.Open();
        return endpoint;
    }

    private void OnPrimaryData(PortEndpoint source, byte[] data)
    {
        foreach (var secondary in _secondaries)
        {
            secondary.Write(data);
        }
        Publish(source.DisplayName, _secondaryLabel, data);
    }

    private void OnSecondaryData(PortEndpoint source, byte[] data)
    {
        var primary = _primary;
        if (primary is null)
        {
            return;
        }
        primary.Write(data);
        Publish(source.DisplayName, primary.DisplayName, data);
    }

    /// <summary>
    /// With com0com's default wiring an application's RTS appears as CTS on the hidden end and its DTR as DSR.
    /// Mirroring copies each side's inputs to the other side's outputs; otherwise all outputs stay asserted.
    /// </summary>
    private void UpdateSignals()
    {
        lock (_signalLock)
        {
            var primary = _primary;
            if (primary is null)
            {
                return;
            }

            if (!Definition.MirrorSignals)
            {
                foreach (var endpoint in _secondaries.Append(primary))
                {
                    endpoint.SetRts(true);
                    endpoint.SetDtr(true);
                }
                return;
            }

            var cts = primary.CtsHolding;
            var dsr = primary.DsrHolding;
            foreach (var secondary in _secondaries)
            {
                secondary.SetRts(cts);
                secondary.SetDtr(dsr);
            }

            primary.SetRts(_secondaries.Any(s => s.CtsHolding));
            primary.SetDtr(_secondaries.Any(s => s.DsrHolding));
        }
    }
}

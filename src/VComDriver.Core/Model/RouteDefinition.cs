namespace VComDriver.Core.Model;

public enum RouteKind
{
    /// <summary>Two virtual ports linked to each other (null-modem).</summary>
    Pair,
    /// <summary>One real port shared by several virtual ports, so several applications can use it at once.</summary>
    Split,
    /// <summary>Several ports combined into one virtual port.</summary>
    Join,
    /// <summary>A virtual port whose output is sent to a Windows printer.</summary>
    Printer,
}

public enum PrintMode
{
    /// <summary>Bytes are sent to the spooler untouched (ESC/P, PCL, ZPL, ESC/POS...).</summary>
    Raw,
    /// <summary>Bytes are decoded as text and rendered by Windows on any printer.</summary>
    Text,
}

/// <summary>A com0com (or future native driver) pair created for a route.</summary>
public sealed class ProvisionedPair
{
    /// <summary>Driver pair index (CNCA{n}/CNCB{n} for com0com).</summary>
    public int DriverIndex { get; set; }

    /// <summary>The COM name applications open, e.g. COM20.</summary>
    public string VisiblePort { get; set; } = "";

    /// <summary>The name the engine opens for the other end, e.g. CNCB3 (or a second COM name for a direct pair).</summary>
    public string InternalPort { get; set; } = "";
}

public sealed class PrinterOptions
{
    public string PrinterName { get; set; } = "";
    public PrintMode Mode { get; set; } = PrintMode.Text;

    /// <summary>A print job ends after this many milliseconds without new data.</summary>
    public int IdleTimeoutMs { get; set; } = 1500;

    public string FontName { get; set; } = "Consolas";
    public float FontSize { get; set; } = 10f;
    public int CodePage { get; set; } = 437;
    public bool Landscape { get; set; }
    public int MarginHundredthsInch { get; set; } = 50;
}

/// <summary>A persisted route: what the user configured plus the driver pairs created for it.</summary>
public sealed class RouteDefinition
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "";
    public RouteKind Kind { get; set; }
    public bool AutoStart { get; set; } = true;
    public bool LogToFile { get; set; }

    /// <summary>Mirror RTS/CTS and DTR/DSR between the two sides; when off, lines are held asserted.</summary>
    public bool MirrorSignals { get; set; } = true;

    /// <summary>Ask the driver to emulate baud-rate timing (direct pairs only).</summary>
    public bool EmulateBaudRate { get; set; }

    // ---- Pair ----
    public string? PortA { get; set; }
    public string? PortB { get; set; }

    /// <summary>Route the pair through the engine so traffic can be monitored and logged.</summary>
    public bool MonitorTraffic { get; set; }

    // ---- Split / Join ----
    /// <summary>Split: the real port that is shared.</summary>
    public string? SourcePort { get; set; }

    /// <summary>Join: the ports whose data is combined.</summary>
    public List<string> SourcePorts { get; set; } = new();

    /// <summary>Split: the virtual ports given to applications. Join / Printer: one entry, the virtual port.</summary>
    public List<string> VirtualPorts { get; set; } = new();

    /// <summary>Settings used to open real ports (split source, join sources).</summary>
    public SerialSettings SourceSettings { get; set; } = new();

    // ---- Printer ----
    public PrinterOptions Printer { get; set; } = new();

    // ---- Driver bookkeeping ----
    public List<ProvisionedPair> Pairs { get; set; } = new();

    /// <summary>True when the driver alone links the ports and the engine has nothing to run.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsPassive => Kind == RouteKind.Pair && !MonitorTraffic;

    public string Describe() => Kind switch
    {
        RouteKind.Pair => $"{PortA} ⇄ {PortB}",
        RouteKind.Split => $"{SourcePort} → {string.Join(", ", VirtualPorts)}",
        RouteKind.Join => $"{string.Join(" + ", SourcePorts)} → {VirtualPorts.FirstOrDefault()}",
        RouteKind.Printer => $"{VirtualPorts.FirstOrDefault()} → {Printer.PrinterName}",
        _ => "",
    };

    /// <summary>The COM names this route publishes to applications.</summary>
    public IEnumerable<string> VisiblePorts() => Kind == RouteKind.Pair
        ? new[] { PortA, PortB }.OfType<string>()
        : VirtualPorts;
}

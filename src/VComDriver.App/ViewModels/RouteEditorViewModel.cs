using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO.Ports;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VComDriver.Core.Model;
using VComDriver.Core.Printing;
using VComDriver.Core.Util;

namespace VComDriver.App.ViewModels;

public sealed partial class SelectablePort : ObservableObject
{
    public SelectablePort(string name) => Name = name;

    public string Name { get; }

    [ObservableProperty]
    private bool _isSelected;
}

public sealed record CodePageOption(int Id, string Label);

public sealed record PrintTargetOption(PrintTarget Value, string Label);

/// <summary>Backs the "new route" dialog for all four route kinds.</summary>
public sealed partial class RouteEditorViewModel : ObservableObject
{
    public RouteEditorViewModel(RouteKind kind, IReadOnlyList<string> existingPorts, ISet<string> reservedPorts,
        IReadOnlyList<string> printers, string? defaultPrinter)
    {
        Kind = kind;
        ExistingPorts = existingPorts;
        Printers = printers;
        JoinSources = new ObservableCollection<SelectablePort>(existingPorts.Select(p => new SelectablePort(p)));

        var suggestions = PortNames.SuggestFree(reservedPorts, 3);
        string Suggest(int i) => i < suggestions.Count ? suggestions[i] : "";

        switch (kind)
        {
            case RouteKind.Pair:
                _name = "Virtual pair";
                _portA = Suggest(0);
                _portB = Suggest(1);
                _mirrorSignals = true;
                break;
            case RouteKind.Split:
                _name = "Shared port";
                _sourcePort = existingPorts.FirstOrDefault();
                _virtualPortsText = $"{Suggest(0)}, {Suggest(1)}";
                _mirrorSignals = false;
                break;
            case RouteKind.Join:
                _name = "Joined port";
                _virtualPort = Suggest(0);
                _mirrorSignals = false;
                break;
            case RouteKind.Printer:
                _name = "Printer port";
                _virtualPort = Suggest(0);
                _printerName = printers.Contains(defaultPrinter ?? "") ? defaultPrinter : printers.FirstOrDefault();
                _serialTargetPort = existingPorts.FirstOrDefault();
                RefreshUsbPorts();
                // A connected USB printer without a queue is the usual receipt-printer case: start there.
                _printTarget = UsbPorts.Any(p => p.Queues.Count == 0) || printers.Count == 0
                    ? PrintTarget.UsbPort
                    : PrintTarget.WindowsPrinter;
                break;
        }
    }

    /// <summary>Opens the COM port list; set by the owner of the dialog.</summary>
    public Action? ShowPortsRequested { get; init; }

    [RelayCommand]
    private void ShowPorts() => ShowPortsRequested?.Invoke();

    // ---------- Printer targets ----------

    public IReadOnlyList<PrintTargetOption> PrintTargets { get; } = new[]
    {
        new PrintTargetOption(PrintTarget.WindowsPrinter, "Windows printer"),
        new PrintTargetOption(PrintTarget.UsbPort, "USB printer port (direct, raw)"),
        new PrintTargetOption(PrintTarget.SerialPort, "Serial / USB-serial COM port"),
    };

    public ObservableCollection<UsbPrinterPort> UsbPorts { get; } = new();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsWindowsTarget), nameof(IsUsbTarget), nameof(IsSerialTarget),
        nameof(ShowSerialSettings), nameof(ShowMirror), nameof(ShowTextOptions), nameof(ShowCut), nameof(ShowIdle))]
    private PrintTarget _printTarget;

    [ObservableProperty] private UsbPrinterPort? _selectedUsbPort;
    [ObservableProperty] private string? _serialTargetPort;
    [ObservableProperty] private bool _cutAfterJob = true;
    [ObservableProperty] private int _feedLinesBeforeCut = 4;
    [ObservableProperty] private string? _testResult;
    [ObservableProperty] private bool _testSucceeded;

    public bool IsWindowsTarget => IsPrinter && PrintTarget == PrintTarget.WindowsPrinter;
    public bool IsUsbTarget => IsPrinter && PrintTarget == PrintTarget.UsbPort;
    public bool IsSerialTarget => IsPrinter && PrintTarget == PrintTarget.SerialPort;
    public bool ShowTextOptions => IsWindowsTarget && PrintMode == PrintMode.Text;
    public bool ShowCut => IsUsbTarget || (IsWindowsTarget && PrintMode == PrintMode.Raw);
    public bool ShowIdle => IsPrinter && !IsSerialTarget;

    [RelayCommand]
    private void RefreshUsbPorts()
    {
        var current = SelectedUsbPort?.PortName;
        UsbPorts.Clear();
        try
        {
            foreach (var port in UsbPrinterPorts.Enumerate())
            {
                UsbPorts.Add(port);
            }
        }
        catch (Exception ex)
        {
            TestResult = $"Could not list USB printers: {ex.Message}";
            TestSucceeded = false;
        }

        SelectedUsbPort = UsbPorts.FirstOrDefault(p => p.PortName == current)
            ?? UsbPorts.FirstOrDefault(p => p.Queues.Count == 0)
            ?? UsbPorts.FirstOrDefault();
    }

    [RelayCommand]
    private async Task TestPrintAsync()
    {
        if (SelectedUsbPort is not { } port)
        {
            TestSucceeded = false;
            TestResult = "Choose a USB printer port first.";
            return;
        }

        TestResult = $"Sending a test receipt to {port.PortName}…";
        try
        {
            await UsbPrinterPorts.SendAsync(port.PortName, EscPos.TestReceipt("Virtual COM Manager test"), TimeSpan.FromSeconds(15));
            TestSucceeded = true;
            TestResult = $"Sent to {port.PortName}. A short receipt should print and be cut.";
        }
        catch (Exception ex)
        {
            TestSucceeded = false;
            TestResult = $"Test failed: {ex.Message}";
        }
    }

    public RouteKind Kind { get; }

    public string Title => Kind switch
    {
        RouteKind.Pair => "New virtual port pair",
        RouteKind.Split => "Split a port",
        RouteKind.Join => "Join ports",
        RouteKind.Printer => "New printer port",
        _ => "New route",
    };

    public string Subtitle => Kind switch
    {
        RouteKind.Pair => "Two linked virtual COM ports. Whatever one application writes to one port, the other reads from the other.",
        RouteKind.Split => "Share one real port between several applications. Each application opens its own virtual port.",
        RouteKind.Join => "Combine several ports into one virtual port. Data from every source arrives on it, and writes go to all sources.",
        RouteKind.Printer => "A virtual COM port that prints. Data an application sends to it goes to a USB printer, a serial printer, or any Windows printer.",
        _ => "",
    };

    public bool IsPair => Kind == RouteKind.Pair;
    public bool IsSplit => Kind == RouteKind.Split;
    public bool IsJoin => Kind == RouteKind.Join;
    public bool IsPrinter => Kind == RouteKind.Printer;
    public bool ShowVirtualPort => IsJoin || IsPrinter;
    public bool ShowSerialSettings => IsSplit || IsJoin || IsSerialTarget;
    public bool ShowMirror => IsSplit || IsJoin || IsSerialTarget || (IsPair && MonitorTraffic);
    public bool ShowLogging => !IsPair || MonitorTraffic;

    public IReadOnlyList<string> ExistingPorts { get; }
    public IReadOnlyList<string> Printers { get; }
    public ObservableCollection<SelectablePort> JoinSources { get; }

    public IReadOnlyList<int> BaudRates { get; } = new[] { 300, 1200, 2400, 4800, 9600, 14400, 19200, 38400, 57600, 115200, 230400, 460800, 921600 };
    public IReadOnlyList<int> DataBitsOptions { get; } = new[] { 5, 6, 7, 8 };
    public IReadOnlyList<Parity> Parities { get; } = Enum.GetValues<Parity>();
    public IReadOnlyList<StopBits> StopBitsOptions { get; } = new[] { StopBits.One, StopBits.OnePointFive, StopBits.Two };
    public IReadOnlyList<Handshake> Handshakes { get; } = Enum.GetValues<Handshake>();
    public IReadOnlyList<PrintMode> PrintModes { get; } = Enum.GetValues<PrintMode>();
    public IReadOnlyList<string> Fonts { get; } = new[] { "Consolas", "Cascadia Mono", "Courier New", "Lucida Console" };

    public IReadOnlyList<CodePageOption> CodePages { get; } = new[]
    {
        new CodePageOption(437, "OEM United States (437)"),
        new CodePageOption(850, "OEM Multilingual Latin (850)"),
        new CodePageOption(1252, "Windows Western (1252)"),
        new CodePageOption(28591, "ISO 8859-1 Latin 1"),
        new CodePageOption(65001, "UTF-8"),
    };

    [ObservableProperty] private string _name = "";
    [ObservableProperty] private string? _errorText;
    [ObservableProperty] private bool _autoStart = true;
    [ObservableProperty] private bool _logToFile;
    [ObservableProperty] private bool _mirrorSignals;

    // Pair
    [ObservableProperty] private string _portA = "";
    [ObservableProperty] private string _portB = "";
    [ObservableProperty] private bool _emulateBaudRate;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowMirror), nameof(ShowLogging))]
    private bool _monitorTraffic;

    // Split / Join / Printer
    [ObservableProperty] private string? _sourcePort;
    [ObservableProperty] private string _virtualPortsText = "";
    [ObservableProperty] private string _virtualPort = "";

    // Serial settings for real ports
    [ObservableProperty] private int _baudRate = 9600;
    [ObservableProperty] private int _dataBits = 8;
    [ObservableProperty] private Parity _parity = Parity.None;
    [ObservableProperty] private StopBits _stopBits = StopBits.One;
    [ObservableProperty] private Handshake _handshake = Handshake.None;

    // Printer
    [ObservableProperty] private string? _printerName;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowTextOptions), nameof(ShowCut))]
    private PrintMode _printMode = PrintMode.Text;
    [ObservableProperty] private int _idleTimeoutMs = 1500;
    [ObservableProperty] private string _fontName = "Consolas";
    [ObservableProperty] private double _fontSize = 10;
    [ObservableProperty] private int _codePage = 437;
    [ObservableProperty] private bool _landscape;

    public string ConfirmText => "Create";

    /// <summary>Quick checks before closing the dialog; the route manager does the full validation.</summary>
    public bool Validate()
    {
        string? error = null;
        if (string.IsNullOrWhiteSpace(Name))
        {
            error = "Enter a name for this route.";
        }
        else if (IsPair && (!PortNames.TryNormalize(PortA, out _) || !PortNames.TryNormalize(PortB, out _)))
        {
            error = "Enter two valid COM port names, for example COM10 and COM11.";
        }
        else if (IsSplit && string.IsNullOrWhiteSpace(SourcePort))
        {
            error = "Choose the port to share.";
        }
        else if (IsSplit && PortNames.ParseList(VirtualPortsText).Count == 0)
        {
            error = "Enter at least one virtual port name.";
        }
        else if (ShowVirtualPort && !PortNames.TryNormalize(VirtualPort, out _))
        {
            error = "Enter a valid COM port name, for example COM20.";
        }
        else if (IsJoin && !JoinSources.Any(s => s.IsSelected))
        {
            error = "Select at least one source port to join.";
        }
        else if (IsWindowsTarget && string.IsNullOrWhiteSpace(PrinterName))
        {
            error = "Choose a printer.";
        }
        else if (IsUsbTarget && SelectedUsbPort is null)
        {
            error = "No USB printer port selected. Switch the printer on, connect it, and click Refresh.";
        }
        else if (IsSerialTarget && !PortNames.TryNormalize(SerialTargetPort, out _))
        {
            error = "Choose the COM port the printer is connected to.";
        }
        else if (ShowIdle && (IdleTimeoutMs < 100 || IdleTimeoutMs > 600_000))
        {
            error = "The end-of-job delay must be between 100 and 600000 milliseconds.";
        }

        ErrorText = error;
        return error is null;
    }

    public RouteDefinition Build() => new()
    {
        Name = Name.Trim(),
        Kind = Kind,
        AutoStart = AutoStart,
        LogToFile = ShowLogging && LogToFile,
        MirrorSignals = MirrorSignals,
        EmulateBaudRate = IsPair && !MonitorTraffic && EmulateBaudRate,
        PortA = IsPair ? PortA : null,
        PortB = IsPair ? PortB : null,
        MonitorTraffic = IsPair && MonitorTraffic,
        SourcePort = IsSplit ? SourcePort : null,
        SourcePorts = IsJoin ? JoinSources.Where(s => s.IsSelected).Select(s => s.Name).ToList() : new(),
        VirtualPorts = IsSplit ? PortNames.ParseList(VirtualPortsText)
            : ShowVirtualPort ? new List<string> { VirtualPort } : new(),
        SourceSettings = new SerialSettings
        {
            BaudRate = BaudRate,
            DataBits = DataBits,
            Parity = Parity,
            StopBits = StopBits,
            Handshake = Handshake,
        },
        Printer = new PrinterOptions
        {
            Target = PrintTarget,
            PrinterName = IsWindowsTarget ? PrinterName ?? "" : "",
            UsbPort = IsUsbTarget ? SelectedUsbPort?.PortName ?? "" : "",
            SerialPort = IsSerialTarget ? SerialTargetPort ?? "" : "",
            CutAfterJob = ShowCut && CutAfterJob,
            FeedLinesBeforeCut = FeedLinesBeforeCut,
            Mode = IsUsbTarget ? PrintMode.Raw : PrintMode,
            IdleTimeoutMs = IdleTimeoutMs,
            FontName = FontName,
            FontSize = (float)FontSize,
            CodePage = CodePage,
            Landscape = Landscape,
        },
    };
}

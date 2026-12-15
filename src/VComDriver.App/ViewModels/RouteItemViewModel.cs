using System.Windows;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using VComDriver.Core.Engine;
using VComDriver.Core.Model;

namespace VComDriver.App.ViewModels;

public sealed class RouteItemViewModel : ObservableObject
{
    public RouteItemViewModel(RouteRuntime runtime)
    {
        Runtime = runtime;
    }

    public RouteRuntime Runtime { get; }
    public RouteDefinition Definition => Runtime.Definition;

    public string Name => Definition.Name;
    public string Description => Definition.Describe();

    public string KindText => Definition.Kind switch
    {
        RouteKind.Pair => Definition.MonitorTraffic ? "Port pair, monitored" : "Port pair",
        RouteKind.Split => "Split port",
        RouteKind.Join => "Joined ports",
        RouteKind.Printer => Definition.Printer.Target switch
        {
            PrintTarget.UsbPort => "Printer port, USB direct",
            PrintTarget.SerialPort => "Printer port, serial",
            _ => Definition.Printer.Mode == PrintMode.Raw ? "Printer port, raw" : "Printer port, text",
        },
        _ => "",
    };

    public string KindGlyph => Definition.Kind switch
    {
        RouteKind.Pair => "",
        RouteKind.Split => "",
        RouteKind.Join => "",
        RouteKind.Printer => "",
        _ => "",
    };

    public Brush KindBrush => Resource(Definition.Kind switch
    {
        RouteKind.Split => "TealBrush",
        RouteKind.Join => "WarningBrush",
        RouteKind.Printer => "CyanBrush",
        _ => "AccentBrush",
    });

    public Brush KindSoftBrush => Resource(Definition.Kind switch
    {
        RouteKind.Split => "TealSoftBrush",
        RouteKind.Join => "AmberSoftBrush",
        RouteKind.Printer => "CyanSoftBrush",
        _ => "AccentSoftBrush",
    });

    public string StateText => Runtime.IsPassive
        ? "Active"
        : Runtime.State switch
        {
            RouteState.Running => "Running",
            RouteState.Faulted => "Error",
            _ => "Stopped",
        };

    public Brush StateBrush => Resource(Runtime.IsPassive
        ? "SuccessBrush"
        : Runtime.State switch
        {
            RouteState.Running => "SuccessBrush",
            RouteState.Faulted => "DangerBrush",
            _ => "SubtleBrush",
        });

    public string Detail => Runtime.StatusDetail
        ?? (Runtime.IsPassive ? "Linked inside the driver" : Runtime.State == RouteState.Stopped ? "Not running" : "");

    public string TrafficText => Runtime.IsPassive ? "—" : FormatBytes(Runtime.BytesForwarded);

    public bool CanStart => !Runtime.IsPassive && Runtime.State != RouteState.Running;
    public bool CanStop => !Runtime.IsPassive && Runtime.State == RouteState.Running;

    public void Refresh() => OnPropertyChanged(string.Empty);

    public static string FormatBytes(long bytes) => bytes switch
    {
        < 1024 => $"{bytes} B",
        < 1024 * 1024 => $"{bytes / 1024.0:0.0} KB",
        _ => $"{bytes / (1024.0 * 1024.0):0.0} MB",
    };

    private static Brush Resource(string key) => (Brush)Application.Current.Resources[key];
}

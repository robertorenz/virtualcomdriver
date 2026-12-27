using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VComDriver.Core.Engine;
using VComDriver.Core.Util;

namespace VComDriver.App.ViewModels;

public sealed record PortStatusRow(PortStatus Port)
{
    public string Name => Port.Name;
    public string Device => Port.Device ?? "Unknown device";
    public string Detail => Port.Detail;

    public string StateText => Port.State switch
    {
        PortAvailability.Available => "Available",
        PortAvailability.Busy => "Busy",
        PortAvailability.Reserved => "Reserved",
        _ => "Not working",
    };

    public Brush StateBrush => Resource(Port.State switch
    {
        PortAvailability.Available => "SuccessBrush",
        PortAvailability.Busy => "WarningBrush",
        PortAvailability.Reserved => "MutedBrush",
        _ => "DangerBrush",
    });

    public Brush StateSoftBrush => Resource(Port.State switch
    {
        PortAvailability.Available => "SuccessSoftBrush",
        PortAvailability.Busy => "WarningSoftBrush",
        PortAvailability.Reserved => "AppBackgroundBrush",
        _ => "DangerSoftBrush",
    });

    private static Brush Resource(string key) => (Brush)Application.Current.FindResource(key);
}

/// <summary>Backs the "COM ports" dialog: which ports are available, busy, reserved or not working.</summary>
public sealed partial class PortOverviewViewModel : ObservableObject
{
    private readonly RouteManager _manager;

    public PortOverviewViewModel(RouteManager manager)
    {
        _manager = manager;
        RefreshCommand.Execute(null);
    }

    public ObservableCollection<PortStatusRow> Ports { get; } = new();

    [ObservableProperty] private string _summary = "Checking ports…";
    [ObservableProperty] private string _freeNames = "…";

    [RelayCommand]
    private async Task RefreshAsync()
    {
        Summary = "Checking ports…";
        try
        {
            var overview = await _manager.GetPortOverviewAsync();
            Ports.Clear();
            foreach (var port in overview.Ports)
            {
                Ports.Add(new PortStatusRow(port));
            }
            FreeNames = overview.FreeNames.Count > 0 ? string.Join(", ", overview.FreeNames) : "None";
            Summary = Summarize(overview.Ports);
        }
        catch (Exception ex)
        {
            Summary = $"Could not check the ports: {ex.Message}";
        }
    }

    private static string Summarize(IReadOnlyList<PortStatus> ports)
    {
        int Count(PortAvailability state) => ports.Count(p => p.State == state);
        return ports.Count == 0
            ? "No COM ports were found on this computer."
            : $"{Count(PortAvailability.Available)} available, {Count(PortAvailability.Busy)} busy, " +
              $"{Count(PortAvailability.Reserved)} reserved, {Count(PortAvailability.NotWorking)} not working";
    }
}

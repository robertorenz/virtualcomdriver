using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VComDriver.App.Services;
using VComDriver.Core.Driver;
using VComDriver.Core.Engine;

namespace VComDriver.App.ViewModels;

public sealed record DriverPairRow(int Index, string PortA, string PortB, string? Owner, bool NotStarted = false)
{
    public string OwnerText =>
        (NotStarted ? "⚠ Not started by Windows (driver not running). " : "") + (Owner ?? "Not used by any route");
    public bool IsOrphan => Owner is null;
}

public sealed partial class DriverViewModel : ObservableObject
{
    private readonly IVirtualPortDriver _driver;
    private readonly RouteManager _manager;
    private readonly IDialogService _dialogs;
    private readonly Func<string, Func<Task>, Task> _runBusy;

    public DriverViewModel(IVirtualPortDriver driver, RouteManager manager, IDialogService dialogs, Func<string, Func<Task>, Task> runBusy)
    {
        _driver = driver;
        _manager = manager;
        _dialogs = dialogs;
        _runBusy = runBusy;
        _minimizeToTray = manager.Config.MinimizeToTray;
    }

    public ObservableCollection<DriverPairRow> Pairs { get; } = new();

    [ObservableProperty] private bool _isInstalled;

    /// <summary>Installed and not blocked by Windows.</summary>
    [ObservableProperty] private bool _isWorking;

    [ObservableProperty] private bool _isChecking = true;
    [ObservableProperty] private string _statusTitle = "Checking driver…";
    [ObservableProperty] private string _statusMessage = "";
    [ObservableProperty] private string? _location;
    [ObservableProperty] private bool _minimizeToTray;

    public string DriverName => _driver.DisplayName;

    [RelayCommand]
    public async Task RefreshAsync()
    {
        IsChecking = true;
        var status = await Task.Run(_driver.GetStatus);
        IsInstalled = status.Installed;
        StatusTitle = status.Installed ? $"{status.DisplayName} driver ready" : "Driver not installed";
        StatusMessage = status.Message;
        Location = status.Location;

        var blocked = await Task.Run(_driver.GetBlockReason);
        var working = status.Installed && blocked is null;

        Pairs.Clear();
        if (status.Installed)
        {
            try
            {
                var pairs = await _driver.ListPairsAsync();
                var owners = _manager.Runtimes
                    .SelectMany(r => r.Definition.Pairs.Select(p => (p.DriverIndex, r.Definition.Name)))
                    .ToDictionary(x => x.DriverIndex, x => x.Name);

                foreach (var pair in pairs)
                {
                    Pairs.Add(new DriverPairRow(
                        pair.Index,
                        pair.PortNameA ?? $"{pair.OpenNameA} (internal)",
                        pair.PortNameB ?? $"{pair.OpenNameB} (internal)",
                        owners.GetValueOrDefault(pair.Index),
                        Com0comDriver.MissingDevices(new[] { pair }).Count > 0));
                }
                if (blocked is null && Pairs.Any(p => p.NotStarted))
                {
                    working = false;
                    StatusTitle = $"{status.DisplayName} driver not running";
                    StatusMessage = "Windows did not start some com0com ports, so programs cannot open them. " +
                                    "Restart Windows, or remove those pairs below and create them again.";
                }
            }
            catch (Exception ex)
            {
                StatusMessage = $"{status.Message} Could not list port pairs: {ex.Message}";
            }
        }
        if (status.Installed && blocked is not null)
        {
            StatusTitle = $"{status.DisplayName} driver blocked";
            StatusMessage = blocked;
        }
        IsWorking = working;
        IsChecking = false;
    }

    [RelayCommand]
    private void OpenDownloadPage() =>
        Process.Start(new ProcessStartInfo(Com0comDriver.DownloadUrl) { UseShellExecute = true });

    [RelayCommand]
    private async Task BrowseSetupcAsync()
    {
        var path = _dialogs.PickOpenFile("setupc.exe|setupc.exe", "Locate com0com setupc.exe");
        if (path is null)
        {
            return;
        }

        _manager.Config.SetupcPath = path;
        _manager.SaveConfig();
        await RefreshAsync();
    }

    [RelayCommand]
    private async Task RemovePairAsync(DriverPairRow? row)
    {
        if (row is null)
        {
            return;
        }

        if (row.Owner is not null)
        {
            _dialogs.Info("Pair is in use",
                $"This pair belongs to the route \"{row.Owner}\". Delete the route on the Ports & Routes page to remove its ports.");
            return;
        }

        if (!_dialogs.Confirm("Remove port pair",
                $"Remove the driver pair {row.PortA} ⇄ {row.PortB}?\n\nApplications that have these ports open will lose them.",
                "Remove", danger: true))
        {
            return;
        }

        try
        {
            await _runBusy("Removing port pair…", () => _driver.RemovePairsAsync(new[] { row.Index }));
        }
        catch (DriverException ex)
        {
            _dialogs.Error("Could not remove the pair", ex.Message, ex.Details);
        }
        await RefreshAsync();
    }

    partial void OnMinimizeToTrayChanged(bool value)
    {
        _manager.Config.MinimizeToTray = value;
        _manager.SaveConfig();
    }
}

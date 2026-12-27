using System;
using System.Collections.ObjectModel;
using System.Drawing.Printing;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VComDriver.App.Services;
using VComDriver.Core.Driver;
using VComDriver.Core.Engine;
using VComDriver.Core.Model;
using VComDriver.Core.Util;

namespace VComDriver.App.ViewModels;

public sealed partial class MainViewModel : ObservableObject
{
    private readonly RouteManager _manager;
    private readonly IDialogService _dialogs;
    private readonly IVirtualPortDriver _driver;

    public MainViewModel(RouteManager manager, IVirtualPortDriver driver, TrafficHub hub, IDialogService dialogs, string logDirectory)
    {
        _manager = manager;
        _dialogs = dialogs;
        _driver = driver;
        Monitor = new MonitorViewModel(hub, dialogs, logDirectory);
        Driver = new DriverViewModel(driver, manager, dialogs, RunBusyAsync);

        foreach (var runtime in manager.Runtimes)
        {
            Routes.Add(new RouteItemViewModel(runtime));
        }

        Routes.CollectionChanged += (_, _) => OnRoutesChanged();
        OnRoutesChanged();

        manager.RouteStateChanged += runtime => Application.Current.Dispatcher.BeginInvoke(() =>
            Routes.FirstOrDefault(r => r.Runtime == runtime)?.Refresh());

        var refresh = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        refresh.Tick += (_, _) =>
        {
            foreach (var route in Routes)
            {
                route.Refresh();
            }
            OnPropertyChanged(nameof(RunningCount));
        };
        refresh.Start();

        _ = Driver.RefreshAsync();
    }

    public ObservableCollection<RouteItemViewModel> Routes { get; } = new();
    public MonitorViewModel Monitor { get; }
    public DriverViewModel Driver { get; }

    [ObservableProperty] private string _currentPage = "Routes";
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private string _busyText = "";

    public bool HasRoutes => Routes.Count > 0;
    public int RunningCount => Routes.Count(r => r.Runtime.IsPassive || r.Runtime.State == RouteState.Running);

    private void OnRoutesChanged()
    {
        OnPropertyChanged(nameof(HasRoutes));
        OnPropertyChanged(nameof(RunningCount));
        Monitor.SetRouteNames(Routes.Select(r => r.Name));
    }

    public async Task RunBusyAsync(string text, Func<Task> work)
    {
        BusyText = text;
        IsBusy = true;
        try
        {
            await work();
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void Navigate(string page) => CurrentPage = page;

    [RelayCommand]
    private void ShowPorts() => _dialogs.ShowPorts(new PortOverviewViewModel(_manager));

    /// <summary>Asks before using a number Windows still keeps for another device. False: choose another name.</summary>
    private async Task<bool> ConfirmReservedNamesAsync(RouteDefinition definition)
    {
        var reserved = await _manager.FindReservedNamesAsync(definition.VisiblePorts());
        if (reserved.Count == 0)
        {
            return true;
        }

        var devices = await Task.Run(PortDevices.AllDeviceNames);
        var lines = reserved.Select(p => devices.TryGetValue(p, out var device)
            ? $"• {p}: kept for \"{device}\", which is not connected"
            : $"• {p}: kept by Windows, but no matching device was found");
        var free = string.Join(", ", PortNames.SuggestFree(_manager.GetNamesToAvoid(), 3));
        return _dialogs.Confirm("Port number is reserved",
            $"{string.Join("\n", lines)}\n\n" +
            $"It is safer to choose a free number, such as {free}.\n\n" +
            "If you use it anyway, com0com shows its own message saying the port is \"in use\". Click Continue there.",
            "Use it anyway", danger: true);
    }

    [RelayCommand]
    private async Task NewRouteAsync(string kindName)
    {
        var kind = Enum.Parse<RouteKind>(kindName);

        if (!Driver.IsInstalled)
        {
            _dialogs.Error("Driver required",
                "Virtual COM ports are provided by the com0com driver, which is not installed yet.\n\n" +
                "Open the Driver page for the download link, install com0com, and then try again.");
            CurrentPage = "Driver";
            return;
        }

        if (await Task.Run(_driver.GetBlockReason) is { } blocked)
        {
            _dialogs.Error("Windows is blocking the driver", blocked);
            CurrentPage = "Driver";
            return;
        }

        var printers = PrinterSettings.InstalledPrinters.Cast<string>().OrderBy(p => p).ToList();
        string? defaultPrinter = null;
        try
        {
            defaultPrinter = new PrinterSettings().PrinterName;
        }
        catch (Exception)
        {
            // No default printer is fine.
        }

        var editor = new RouteEditorViewModel(kind, PortNames.Existing(), _manager.GetNamesToAvoid(), printers, defaultPrinter)
        {
            ShowPortsRequested = ShowPorts,
        };

        while (_dialogs.EditRoute(editor))
        {
            var definition = editor.Build();
            if (!await ConfirmReservedNamesAsync(definition))
            {
                continue; // back to the editor
            }

            try
            {
                RouteRuntime? runtime = null;
                await RunBusyAsync("Creating virtual ports… approve the administrator prompt if Windows asks.",
                    async () => runtime = await _manager.CreateAsync(definition));
                Routes.Add(new RouteItemViewModel(runtime!));
                _ = Driver.RefreshAsync();
                return;
            }
            catch (RouteValidationException ex)
            {
                editor.ErrorText = ex.Message; // reopen the dialog with the problem shown inline
            }
            catch (DriverException ex)
            {
                _dialogs.Error("Could not create the virtual ports", ex.Message, ex.Details);
                return;
            }
        }
    }

    [RelayCommand]
    private async Task StartRouteAsync(RouteItemViewModel? item)
    {
        if (item is null)
        {
            return;
        }
        await Task.Run(item.Runtime.Start);
        item.Refresh();
        if (item.Runtime.State == RouteState.Faulted)
        {
            _dialogs.Error($"Could not start \"{item.Name}\"", item.Runtime.StatusDetail ?? "The route could not be started.");
        }
    }

    [RelayCommand]
    private async Task StopRouteAsync(RouteItemViewModel? item)
    {
        if (item is null)
        {
            return;
        }
        await Task.Run(item.Runtime.Stop);
        item.Refresh();
    }

    [RelayCommand]
    private async Task StartAllAsync()
    {
        foreach (var route in Routes.Where(r => r.CanStart).ToList())
        {
            await Task.Run(route.Runtime.Start);
            route.Refresh();
        }
        OnPropertyChanged(nameof(RunningCount));
    }

    [RelayCommand]
    private async Task StopAllAsync()
    {
        foreach (var route in Routes.Where(r => r.CanStop).ToList())
        {
            await Task.Run(route.Runtime.Stop);
            route.Refresh();
        }
        OnPropertyChanged(nameof(RunningCount));
    }

    [RelayCommand]
    private async Task DeleteRouteAsync(RouteItemViewModel? item)
    {
        if (item is null)
        {
            return;
        }

        var ports = string.Join(", ", item.Definition.VisiblePorts());
        if (!_dialogs.Confirm("Delete route",
                $"Delete \"{item.Name}\" and remove its virtual ports ({ports})?\n\n" +
                "Applications that have these ports open will lose their connection.",
                "Delete", danger: true))
        {
            return;
        }

        try
        {
            await RunBusyAsync("Removing virtual ports…", () => _manager.DeleteAsync(item.Runtime));
            Routes.Remove(item);
            _ = Driver.RefreshAsync();
        }
        catch (DriverException ex)
        {
            item.Refresh();
            _dialogs.Error("Could not remove the virtual ports", ex.Message, ex.Details);
        }
    }
}

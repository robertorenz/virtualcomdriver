using System;
using System.ComponentModel;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using VComDriver.App.Services;
using VComDriver.App.ViewModels;
using VComDriver.App.Views;
using VComDriver.Core.Driver;
using VComDriver.Core.Engine;
using VComDriver.Core.Model;

namespace VComDriver.App;

public partial class App : Application
{
    private const string ShowSignalName = @"Local\VComDriver.ShowWindow";

    /// <summary>Held while running; the installer checks it (AppMutex) before upgrading or uninstalling.</summary>
    private const string AppMutexName = "VComDriver.AppMutex";

    private EventWaitHandle? _showSignal;
    private Mutex? _appMutex;
    private RouteManager? _manager;
    private TrafficLogger? _logger;
    private TrayIcon? _tray;
    private MainWindow? _window;
    private bool _exiting;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // Single instance: a second launch just brings the running window forward.
        _showSignal = new EventWaitHandle(false, EventResetMode.AutoReset, ShowSignalName, out var createdNew);
        if (!createdNew)
        {
            _showSignal.Set();
            Shutdown();
            return;
        }
        _appMutex = new Mutex(false, AppMutexName);
        var listener = new Thread(() =>
        {
            while (_showSignal.WaitOne())
            {
                if (_exiting)
                {
                    return;
                }
                Dispatcher.BeginInvoke(ShowMainWindow);
            }
        }) { IsBackground = true, Name = "ShowWindowListener" };
        listener.Start();

        var dialogs = new DialogService();
        DispatcherUnhandledException += (_, args) =>
        {
            dialogs.Error("Unexpected error", args.Exception.Message, args.Exception.ToString());
            args.Handled = true;
        };
        TaskScheduler.UnobservedTaskException += (_, args) => args.SetObserved();

        var store = new ConfigStore();
        var driver = new Com0comDriver(() => _manager?.Config.SetupcPath);
        var hub = new TrafficHub();

        _manager = new RouteManager(driver, store, hub);
        try
        {
            _manager.Load();
        }
        catch (Exception ex)
        {
            dialogs.Error("Could not load settings", $"The configuration in {store.FilePath} could not be read.", ex.ToString());
        }

        _logger = new TrafficLogger(hub, store.LogDirectory, _manager.FindDefinition);

        var viewModel = new MainViewModel(_manager, driver, hub, dialogs, store.LogDirectory);
        _window = new MainWindow { DataContext = viewModel, Icon = AppIcon.CreateImageSource(64) };
        _window.Closing += OnMainWindowClosing;
        MainWindow = _window;

        _tray = new TrayIcon(ShowMainWindow, ExitApplication);
        SessionEnding += (_, _) => ExitApplication();

        // "--minimized" is used by the "start with Windows" entry: run in the tray only.
        if (!Array.Exists(e.Args, a => string.Equals(a, "--minimized", StringComparison.OrdinalIgnoreCase)))
        {
            _window.Show();
        }

        _manager.StartAutoStartRoutes();
    }

    private void ShowMainWindow()
    {
        if (_window is null)
        {
            return;
        }

        _window.Show();
        if (_window.WindowState == WindowState.Minimized)
        {
            _window.WindowState = WindowState.Normal;
        }
        _window.Activate();
    }

    private void OnMainWindowClosing(object? sender, CancelEventArgs e)
    {
        if (_exiting)
        {
            return;
        }

        if (_manager?.Config.MinimizeToTray == true)
        {
            e.Cancel = true;
            _window?.Hide();
            _tray?.ShowRunningHint();
            return;
        }

        e.Cancel = true;
        Dispatcher.BeginInvoke(ExitApplication);
    }

    private void ExitApplication()
    {
        if (_exiting)
        {
            return;
        }
        _exiting = true;

        _manager?.Dispose();
        _logger?.Dispose();
        _tray?.Dispose();
        _showSignal?.Set(); // release the listener thread
        _window?.Close();
        Shutdown();
    }
}

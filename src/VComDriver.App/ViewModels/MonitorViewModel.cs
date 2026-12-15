using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Data;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VComDriver.App.Services;
using VComDriver.Core.Engine;
using VComDriver.Core.Util;

namespace VComDriver.App.ViewModels;

public enum DataDisplay
{
    HexAndAscii,
    Hex,
    Ascii,
}

public sealed class TrafficEntry : ObservableObject
{
    private const int MaxShownBytes = 256;
    private DataDisplay _display;

    public TrafficEntry(TrafficEvent e, DataDisplay display)
    {
        Time = e.Timestamp.ToString("HH:mm:ss.fff");
        Route = e.RouteName;
        From = e.From;
        To = e.To;
        Length = e.Data.Length;
        Hex = HexFormat.ToHex(e.Data, MaxShownBytes);
        Ascii = HexFormat.ToAscii(e.Data, MaxShownBytes);
        _display = display;
    }

    public string Time { get; }
    public string Route { get; }
    public string From { get; }
    public string To { get; }
    public int Length { get; }
    public string Hex { get; }
    public string Ascii { get; }

    public string Data => _display switch
    {
        DataDisplay.Hex => Hex,
        DataDisplay.Ascii => Ascii,
        _ => $"{Hex}   |{Ascii}|",
    };

    public void SetDisplay(DataDisplay display)
    {
        _display = display;
        OnPropertyChanged(nameof(Data));
    }
}

public sealed record DisplayOption(DataDisplay Value, string Label);

/// <summary>Live traffic view. Engine threads enqueue; a UI timer drains in batches.</summary>
public sealed partial class MonitorViewModel : ObservableObject
{
    public const string AllRoutes = "All routes";
    private const int MaxEntries = 5000;
    private const int MaxPending = 20_000;

    private readonly IDialogService _dialogs;
    private readonly string _logDirectory;
    private readonly ConcurrentQueue<TrafficEvent> _pending = new();
    private readonly ObservableCollection<TrafficEntry> _entries = new();
    private volatile bool _paused;

    public MonitorViewModel(TrafficHub hub, IDialogService dialogs, string logDirectory)
    {
        _dialogs = dialogs;
        _logDirectory = logDirectory;
        Entries = CollectionViewSource.GetDefaultView(_entries);
        Entries.Filter = o => SelectedRoute == AllRoutes || ((TrafficEntry)o).Route == SelectedRoute;

        hub.Published += e =>
        {
            if (!_paused && _pending.Count < MaxPending)
            {
                _pending.Enqueue(e);
            }
        };

        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
        timer.Tick += (_, _) => Drain();
        timer.Start();
    }

    public ICollectionView Entries { get; }
    public ObservableCollection<string> RouteFilters { get; } = new() { AllRoutes };

    public IReadOnlyList<DisplayOption> DisplayOptions { get; } = new[]
    {
        new DisplayOption(DataDisplay.HexAndAscii, "Hex + ASCII"),
        new DisplayOption(DataDisplay.Hex, "Hex"),
        new DisplayOption(DataDisplay.Ascii, "ASCII"),
    };

    [ObservableProperty] private string _selectedRoute = AllRoutes;
    [ObservableProperty] private DataDisplay _display = DataDisplay.HexAndAscii;
    [ObservableProperty] private bool _isPaused;
    [ObservableProperty] private long _totalBytes;
    [ObservableProperty] private long _totalEvents;

    public string TotalBytesText => RouteItemViewModel.FormatBytes(TotalBytes);

    public void SetRouteNames(IEnumerable<string> names)
    {
        var wanted = names.ToList();
        foreach (var stale in RouteFilters.Skip(1).Where(r => !wanted.Contains(r)).ToList())
        {
            RouteFilters.Remove(stale);
        }
        foreach (var name in wanted.Where(n => !RouteFilters.Contains(n)))
        {
            RouteFilters.Add(name);
        }
        if (!RouteFilters.Contains(SelectedRoute))
        {
            SelectedRoute = AllRoutes;
        }
    }

    partial void OnSelectedRouteChanged(string value) => Entries.Refresh();

    partial void OnIsPausedChanged(bool value) => _paused = value;

    partial void OnDisplayChanged(DataDisplay value)
    {
        foreach (var entry in _entries)
        {
            entry.SetDisplay(value);
        }
    }

    partial void OnTotalBytesChanged(long value) => OnPropertyChanged(nameof(TotalBytesText));

    private void Drain()
    {
        var batch = 0;
        while (batch < 1000 && _pending.TryDequeue(out var e))
        {
            _entries.Insert(0, new TrafficEntry(e, Display));
            TotalBytes += e.Data.Length;
            TotalEvents++;
            batch++;
        }

        while (_entries.Count > MaxEntries)
        {
            _entries.RemoveAt(_entries.Count - 1);
        }
    }

    [RelayCommand]
    private void Clear()
    {
        _pending.Clear();
        _entries.Clear();
        TotalBytes = 0;
        TotalEvents = 0;
    }

    [RelayCommand]
    private void Export()
    {
        var path = _dialogs.PickSaveFile("Text log (*.log)|*.log|All files (*.*)|*.*", $"traffic-{DateTime.Now:yyyyMMdd-HHmmss}.log");
        if (path is null)
        {
            return;
        }

        var sb = new StringBuilder();
        foreach (var entry in Entries.Cast<TrafficEntry>().Reverse())
        {
            sb.AppendLine($"{entry.Time}  {entry.Route}  {entry.From} -> {entry.To}  [{entry.Length}]  {entry.Hex}  |{entry.Ascii}|");
        }

        try
        {
            File.WriteAllText(path, sb.ToString());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _dialogs.Error("Export failed", ex.Message);
        }
    }

    [RelayCommand]
    private void OpenLogFolder()
    {
        Directory.CreateDirectory(_logDirectory);
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", $"\"{_logDirectory}\"") { UseShellExecute = true });
    }
}

using System.Drawing.Printing;
using System.Threading.Channels;
using VComDriver.Core.Model;
using VComDriver.Core.Printing;

namespace VComDriver.Core.Engine;

/// <summary>
/// A virtual port that behaves like a serial printer: data written by applications is collected,
/// and when the port has been idle for <see cref="PrinterOptions.IdleTimeoutMs"/> it is sent to a Windows
/// printer as one job, either raw or rendered as text.
/// </summary>
public sealed class PrinterRuntime : RouteRuntime
{
    private const int MaxJobBytes = 16 * 1024 * 1024;

    private readonly object _bufferLock = new();
    private readonly MemoryStream _buffer = new();
    private PortEndpoint? _endpoint;
    private Timer? _idleTimer;
    private Channel<byte[]>? _jobs;
    private Task? _worker;
    private int _jobNumber;
    private int _jobsPrinted;

    public PrinterRuntime(RouteDefinition definition, TrafficHub hub) : base(definition, hub)
    {
    }

    private PrinterOptions Options => Definition.Printer;

    protected override void OnStart()
    {
        string? startNote = null;
        if (Options.Target == PrintTarget.UsbPort)
        {
            // A USB printer may be switched off when the route starts; jobs fail until it is back.
            if (UsbPrinterPorts.Find(Options.UsbPort) is null)
            {
                startNote = $"{Options.UsbPort} is not connected right now.";
            }
        }
        else if (!IsPrinterInstalled(Options.PrinterName))
        {
            throw new InvalidOperationException($"The printer \"{Options.PrinterName}\" is not installed.");
        }

        var pair = Definition.Pairs.FirstOrDefault()
            ?? throw new InvalidOperationException("This route has no virtual port. Delete it and create it again.");

        _jobs = Channel.CreateUnbounded<byte[]>(new UnboundedChannelOptions { SingleReader = true });
        _worker = Task.Run(PrintLoopAsync);
        _idleTimer = new Timer(_ => FlushBuffer(), null, Timeout.Infinite, Timeout.Infinite);

        _endpoint = new PortEndpoint(pair.InternalPort, pair.VisiblePort, new SerialSettings { BaudRate = 115200 });
        _endpoint.DataReceived += OnData;
        _endpoint.Open();
        // Report "printer ready" to the application: CTS and DSR asserted.
        _endpoint.SetRts(true);
        _endpoint.SetDtr(true);

        if (startNote is not null)
        {
            Task.Run(() => SetDetail(startNote));
        }
    }

    protected override void OnStop()
    {
        _endpoint?.Dispose();
        _endpoint = null;
        _idleTimer?.Dispose();
        _idleTimer = null;
        FlushBuffer();
        _jobs?.Writer.TryComplete();
        _worker?.Wait(TimeSpan.FromSeconds(20));
        _jobs = null;
        _worker = null;
    }

    private void OnData(PortEndpoint source, byte[] data)
    {
        bool full;
        lock (_bufferLock)
        {
            _buffer.Write(data);
            full = _buffer.Length >= MaxJobBytes;
        }

        if (full)
        {
            FlushBuffer();
        }
        else
        {
            _idleTimer?.Change(Math.Max(100, Options.IdleTimeoutMs), Timeout.Infinite);
        }

        Publish(source.DisplayName, $"Printer: {Options.TargetLabel}", data);
    }

    private void FlushBuffer()
    {
        byte[] job;
        lock (_bufferLock)
        {
            if (_buffer.Length == 0)
            {
                return;
            }
            job = _buffer.ToArray();
            _buffer.SetLength(0);
        }
        _jobs?.Writer.TryWrite(job);
    }

    private async Task PrintLoopAsync()
    {
        var reader = _jobs!.Reader;
        await foreach (var job in reader.ReadAllAsync())
        {
            var docName = $"{Definition.Name} - job {Interlocked.Increment(ref _jobNumber)}";
            try
            {
                if (Options.Target == PrintTarget.UsbPort)
                {
                    await UsbPrinterPorts.SendAsync(Options.UsbPort, WithCut(job), TimeSpan.FromSeconds(60));
                }
                else if (Options.Mode == PrintMode.Raw)
                {
                    RawPrinter.Send(Options.PrinterName, docName, WithCut(job));
                }
                else
                {
                    var text = TextJobFormatter.Decode(job, Options.CodePage);
                    if (string.IsNullOrWhiteSpace(text))
                    {
                        continue;
                    }
                    TextPrinter.Print(Options.PrinterName, docName, text, Options);
                }

                var printed = Interlocked.Increment(ref _jobsPrinted);
                SetDetail($"{printed} job{(printed == 1 ? "" : "s")} printed, last at {DateTime.Now:t}");
            }
            catch (Exception ex)
            {
                SetDetail($"Print failed: {ex.Message}");
            }
        }
    }

    private byte[] WithCut(byte[] job) =>
        Options.CutAfterJob ? EscPos.AppendFeedAndCut(job, Options.FeedLinesBeforeCut) : job;

    public static bool IsPrinterInstalled(string name) =>
        !string.IsNullOrWhiteSpace(name)
        && PrinterSettings.InstalledPrinters.Cast<string>().Any(p => string.Equals(p, name, StringComparison.OrdinalIgnoreCase));
}

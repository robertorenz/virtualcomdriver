using System.IO.Ports;
using System.Threading.Channels;
using VComDriver.Core.Model;

namespace VComDriver.Core.Engine;

/// <summary>
/// One open serial port (real, or the hidden end of a virtual pair) with a background reader
/// and a queued writer, so a slow or unconnected port never stalls the others in a route.
/// </summary>
public sealed class PortEndpoint : IDisposable
{
    private static readonly TimeSpan WriteTimeout = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(50);

    private readonly SerialSettings _settings;
    private readonly Channel<byte[]> _outbox = Channel.CreateBounded<byte[]>(
        new BoundedChannelOptions(4096) { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true });
    private readonly CancellationTokenSource _stop = new();
    private Win32Serial? _port;
    private Task? _reader, _writer, _poller;
    private bool _rts, _dtr;
    private volatile bool _cts, _dsr;
    private volatile bool _closed;

    public PortEndpoint(string openName, string displayName, SerialSettings settings)
    {
        OpenName = openName;
        DisplayName = displayName;
        _settings = settings;
    }

    public string OpenName { get; }
    public string DisplayName { get; }

    public event Action<PortEndpoint, byte[]>? DataReceived;
    public event Action<PortEndpoint>? PinsChanged;
    public event Action<PortEndpoint, string>? Error;

    public bool CtsHolding => _cts;
    public bool DsrHolding => _dsr;

    public void Open()
    {
        _port = Win32Serial.Open(OpenName, _settings);
        if (_port.GetModemStatus() is { } pins)
        {
            (_cts, _dsr) = pins;
        }

        var ct = _stop.Token;
        _reader = Task.Run(() => ReadLoopAsync(ct));
        _writer = Task.Run(() => WriteLoopAsync(ct));
        _poller = Task.Run(() => PollLoopAsync(ct));
    }

    /// <summary>Queues data for writing. Never blocks.</summary>
    public void Write(byte[] data)
    {
        if (!_closed && data.Length > 0)
        {
            _outbox.Writer.TryWrite(data);
        }
    }

    public void SetRts(bool value)
    {
        if (_settings.Handshake is Handshake.RequestToSend or Handshake.RequestToSendXOnXOff || _rts == value)
        {
            return;
        }
        _rts = value;
        Try(() => _port?.SetRts(value));
    }

    public void SetDtr(bool value)
    {
        if (_dtr == value)
        {
            return;
        }
        _dtr = value;
        Try(() => _port?.SetDtr(value));
    }

    private async Task ReadLoopAsync(CancellationToken ct)
    {
        var buffer = new byte[64 * 1024];
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var read = await _port!.ReadAsync(buffer, ct);
                if (read > 0)
                {
                    DataReceived?.Invoke(this, buffer.AsSpan(0, read).ToArray());
                }
            }
            catch (Exception ex) when (IsIoFailure(ex))
            {
                if (_closed)
                {
                    return;
                }
                Error?.Invoke(this, ex.Message);
                await Delay(500, ct); // don't spin if the port has gone away
            }
        }
    }

    private async Task WriteLoopAsync(CancellationToken ct)
    {
        try
        {
            await foreach (var chunk in _outbox.Reader.ReadAllAsync(ct))
            {
                try
                {
                    await _port!.WriteAsync(chunk, WriteTimeout, ct);
                }
                catch (TimeoutException)
                {
                    Error?.Invoke(this, $"write timed out, {chunk.Length} bytes dropped (is anything connected?)");
                }
                catch (Exception ex) when (IsIoFailure(ex))
                {
                    if (_closed)
                    {
                        return;
                    }
                    Error?.Invoke(this, ex.Message);
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private async Task PollLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            await Delay((int)PollInterval.TotalMilliseconds, ct);
            if (_closed)
            {
                return;
            }

            try
            {
                if (_port!.GetModemStatus() is { } pins && (pins.Cts != _cts || pins.Dsr != _dsr))
                {
                    (_cts, _dsr) = pins;
                    PinsChanged?.Invoke(this);
                }

                var errors = _port.TakeErrors();
                if (errors != 0)
                {
                    Error?.Invoke(this, DescribeErrors(errors));
                }
            }
            catch (Exception ex) when (IsIoFailure(ex))
            {
            }
        }
    }

    private static string DescribeErrors(uint e)
    {
        if ((e & 0x8) != 0) return "framing error (check baud rate and line settings)";
        if ((e & 0x2) != 0) return "receive overrun, data lost";
        if ((e & 0x1) != 0) return "input buffer overflow, data lost";
        if ((e & 0x4) != 0) return "parity error";
        if ((e & 0x100) != 0) return "output buffer full";
        return $"line error 0x{e:X}";
    }

    public void Dispose()
    {
        if (_closed)
        {
            return;
        }

        _closed = true;
        _outbox.Writer.TryComplete();
        _stop.Cancel();
        Try(() => _port?.Dispose());
        try
        {
            Task.WaitAll(new[] { _reader, _writer, _poller }.OfType<Task>().ToArray(), TimeSpan.FromSeconds(2));
        }
        catch (AggregateException)
        {
        }
        _stop.Dispose();
    }

    private static bool IsIoFailure(Exception ex) =>
        ex is IOException or InvalidOperationException or UnauthorizedAccessException or ObjectDisposedException or OperationCanceledException;

    private static async Task Delay(int ms, CancellationToken ct)
    {
        try
        {
            await Task.Delay(ms, ct);
        }
        catch (OperationCanceledException)
        {
        }
    }

    private static void Try(Action action)
    {
        try
        {
            action();
        }
        catch (Exception ex) when (IsIoFailure(ex))
        {
        }
    }
}

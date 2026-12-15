using System.IO.Ports;
using System.Text;
using System.Threading.Channels;
using VComDriver.Core.Model;

namespace VComDriver.Core.Engine;

/// <summary>
/// One open serial port (real, or the hidden end of a virtual pair) with event-driven reads
/// and a queued writer, so a slow or unconnected port never stalls the others in a route.
/// </summary>
public sealed class PortEndpoint : IDisposable
{
    private readonly SerialPort _port;
    private readonly Channel<byte[]> _outbox = Channel.CreateBounded<byte[]>(
        new BoundedChannelOptions(4096) { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true });
    private Task? _writer;
    private volatile bool _closed;

    public PortEndpoint(string openName, string displayName, SerialSettings settings)
    {
        OpenName = openName;
        DisplayName = displayName;
        _port = new SerialPort(openName, settings.BaudRate, settings.Parity, settings.DataBits, settings.StopBits)
        {
            Handshake = settings.Handshake,
            ReadBufferSize = 64 * 1024,
            WriteBufferSize = 64 * 1024,
            WriteTimeout = 1000,
            ReceivedBytesThreshold = 1,
            Encoding = Encoding.Latin1,
        };
    }

    public string OpenName { get; }
    public string DisplayName { get; }

    public event Action<PortEndpoint, byte[]>? DataReceived;
    public event Action<PortEndpoint>? PinsChanged;
    public event Action<PortEndpoint, string>? Error;

    public bool CtsHolding => Safe(() => _port.CtsHolding);
    public bool DsrHolding => Safe(() => _port.DsrHolding);

    public void Open()
    {
        _port.Open();
        try
        {
            _port.DiscardInBuffer();
        }
        catch (IOException)
        {
        }

        _port.DataReceived += OnDataReceived;
        _port.PinChanged += OnPinChanged;
        _port.ErrorReceived += OnErrorReceived;
        _writer = Task.Run(WriteLoopAsync);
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
        if (_port.Handshake is Handshake.RequestToSend or Handshake.RequestToSendXOnXOff)
        {
            return;
        }
        Try(() =>
        {
            if (_port.RtsEnable != value)
            {
                _port.RtsEnable = value;
            }
        });
    }

    public void SetDtr(bool value) => Try(() =>
    {
        if (_port.DtrEnable != value)
        {
            _port.DtrEnable = value;
        }
    });

    private void OnDataReceived(object sender, SerialDataReceivedEventArgs e)
    {
        try
        {
            var count = _port.BytesToRead;
            if (count <= 0)
            {
                return;
            }

            var buffer = new byte[count];
            var read = _port.Read(buffer, 0, count);
            if (read <= 0)
            {
                return;
            }
            if (read < count)
            {
                Array.Resize(ref buffer, read);
            }

            DataReceived?.Invoke(this, buffer);
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or TimeoutException)
        {
            if (!_closed)
            {
                Error?.Invoke(this, ex.Message);
            }
        }
    }

    private void OnPinChanged(object sender, SerialPinChangedEventArgs e) => PinsChanged?.Invoke(this);

    private void OnErrorReceived(object sender, SerialErrorReceivedEventArgs e) => Error?.Invoke(this, e.EventType switch
    {
        SerialError.Frame => "framing error (check baud rate and line settings)",
        SerialError.Overrun => "receive overrun, data lost",
        SerialError.RXOver => "input buffer overflow, data lost",
        SerialError.RXParity => "parity error",
        SerialError.TXFull => "output buffer full",
        _ => e.EventType.ToString(),
    });

    private async Task WriteLoopAsync()
    {
        await foreach (var chunk in _outbox.Reader.ReadAllAsync())
        {
            try
            {
                _port.Write(chunk, 0, chunk.Length);
            }
            catch (TimeoutException)
            {
                Error?.Invoke(this, $"write timed out, {chunk.Length} bytes dropped (is anything connected?)");
            }
            catch (Exception ex) when (ex is IOException or InvalidOperationException or UnauthorizedAccessException)
            {
                if (_closed)
                {
                    return;
                }
                Error?.Invoke(this, ex.Message);
            }
        }
    }

    public void Dispose()
    {
        if (_closed)
        {
            return;
        }

        _closed = true;
        _outbox.Writer.TryComplete();
        _port.DataReceived -= OnDataReceived;
        _port.PinChanged -= OnPinChanged;
        _port.ErrorReceived -= OnErrorReceived;
        Try(_port.Close);
        _port.Dispose();
        _writer?.Wait(TimeSpan.FromSeconds(2));
    }

    private bool Safe(Func<bool> read)
    {
        try
        {
            return _port.IsOpen && read();
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException)
        {
            return false;
        }
    }

    private static void Try(Action action)
    {
        try
        {
            action();
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or UnauthorizedAccessException)
        {
        }
    }
}

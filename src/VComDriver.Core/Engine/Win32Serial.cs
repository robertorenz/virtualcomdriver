using System.ComponentModel;
using System.IO.Ports;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using VComDriver.Core.Model;

namespace VComDriver.Core.Engine;

/// <summary>
/// Minimal Win32 serial port. Unlike System.IO.Ports.SerialPort it opens any device name,
/// including com0com's hidden ends (\\.\CNCB0), which SerialPort rejects because they do
/// not start with "COM".
/// </summary>
internal sealed class Win32Serial : IDisposable
{
    private const uint GENERIC_READ = 0x80000000, GENERIC_WRITE = 0x40000000;
    private const uint OPEN_EXISTING = 3, FILE_FLAG_OVERLAPPED = 0x40000000;
    private const uint PURGE_RXCLEAR = 0x8, PURGE_TXCLEAR = 0x4;
    private const uint SETRTS = 3, CLRRTS = 4, SETDTR = 5, CLRDTR = 6;
    private const uint MS_CTS_ON = 0x10, MS_DSR_ON = 0x20;

    private readonly SafeFileHandle _handle;
    private readonly FileStream _stream;

    private Win32Serial(SafeFileHandle handle)
    {
        _handle = handle;
        _stream = new FileStream(handle, FileAccess.ReadWrite, bufferSize: 0, isAsync: true);
    }

    public static Win32Serial Open(string name, SerialSettings settings)
    {
        var path = name.StartsWith(@"\\", StringComparison.Ordinal) ? name : @"\\.\" + name;
        var handle = CreateFileW(path, GENERIC_READ | GENERIC_WRITE, 0, IntPtr.Zero, OPEN_EXISTING, FILE_FLAG_OVERLAPPED, IntPtr.Zero);
        if (handle.IsInvalid)
        {
            var error = Marshal.GetLastWin32Error();
            handle.Dispose();
            throw new IOException(error switch
            {
                2 or 3 => $"{name} does not exist (the virtual port was removed, or the com0com driver is not running).",
                5 => $"{name} is in use by another program.",
                _ => $"{name} could not be opened: {new Win32Exception(error).Message}",
            });
        }

        try
        {
            Configure(handle, name, settings);
            return new Win32Serial(handle);
        }
        catch
        {
            handle.Dispose();
            throw;
        }
    }

    /// <summary>Opens and closes the port. Returns 0 if that worked, otherwise the Win32 error.</summary>
    public static int TryOpen(string name)
    {
        using var handle = CreateFileW(@"\\.\" + name, GENERIC_READ | GENERIC_WRITE, 0, IntPtr.Zero, OPEN_EXISTING, FILE_FLAG_OVERLAPPED, IntPtr.Zero);
        return handle.IsInvalid ? Marshal.GetLastWin32Error() : 0;
    }

    private static void Configure(SafeFileHandle handle, string name, SerialSettings s)
    {
        SetupComm(handle, 64 * 1024, 64 * 1024);

        var dcb = new DCB { DCBlength = (uint)Marshal.SizeOf<DCB>() };
        if (!GetCommState(handle, ref dcb))
        {
            throw new IOException($"{name} is not a serial port: {new Win32Exception(Marshal.GetLastWin32Error()).Message}");
        }

        var rtsFlow = s.Handshake is Handshake.RequestToSend or Handshake.RequestToSendXOnXOff;
        var xonFlow = s.Handshake is Handshake.XOnXOff or Handshake.RequestToSendXOnXOff;
        uint flags = 1;                                   // fBinary
        if (s.Parity != Parity.None) flags |= 1u << 1;    // fParity
        if (rtsFlow) flags |= 1u << 2;                    // fOutxCtsFlow
        flags |= 1u << 7;                                 // fTXContinueOnXoff
        if (xonFlow) flags |= (1u << 8) | (1u << 9);      // fOutX, fInX
        if (rtsFlow) flags |= 2u << 12;                   // fRtsControl = RTS_CONTROL_HANDSHAKE
        // DTR and (without handshake) RTS start disabled, like SerialPort; the route mirrors them.

        dcb.Flags = flags;
        dcb.BaudRate = (uint)s.BaudRate;
        dcb.ByteSize = (byte)s.DataBits;
        dcb.Parity = (byte)s.Parity;                      // None/Odd/Even/Mark/Space = 0..4, same as Win32
        dcb.StopBits = s.StopBits switch { StopBits.OnePointFive => 1, StopBits.Two => 2, _ => 0 };
        dcb.XonChar = 0x11;
        dcb.XoffChar = 0x13;
        dcb.XonLim = 2048;
        dcb.XoffLim = 512;
        if (!SetCommState(handle, ref dcb))
        {
            throw new IOException($"{name} rejected the line settings {s}: {new Win32Exception(Marshal.GetLastWin32Error()).Message}");
        }

        // Reads return as soon as any byte arrives, or empty after 500 ms. Writes have no driver
        // timeout; the caller cancels them instead.
        var timeouts = new COMMTIMEOUTS
        {
            ReadIntervalTimeout = uint.MaxValue,
            ReadTotalTimeoutMultiplier = uint.MaxValue,
            ReadTotalTimeoutConstant = 500,
        };
        SetCommTimeouts(handle, ref timeouts);
        PurgeComm(handle, PURGE_RXCLEAR | PURGE_TXCLEAR);
    }

    public Task<int> ReadAsync(Memory<byte> buffer, CancellationToken ct) => _stream.ReadAsync(buffer, ct).AsTask();

    public async Task WriteAsync(byte[] data, TimeSpan timeout, CancellationToken ct)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeout);
        try
        {
            await _stream.WriteAsync(data, cts.Token);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new TimeoutException();
        }
    }

    public void SetRts(bool on) => EscapeCommFunction(_handle, on ? SETRTS : CLRRTS);

    public void SetDtr(bool on) => EscapeCommFunction(_handle, on ? SETDTR : CLRDTR);

    /// <summary>Modem input lines; null if the port is gone.</summary>
    public (bool Cts, bool Dsr)? GetModemStatus() =>
        !_handle.IsClosed && GetCommModemStatus(_handle, out var status)
            ? ((status & MS_CTS_ON) != 0, (status & MS_DSR_ON) != 0)
            : null;

    /// <summary>Line errors since the last call (CE_* flags), 0 if none.</summary>
    public uint TakeErrors() => !_handle.IsClosed && ClearCommError(_handle, out var errors, IntPtr.Zero) ? errors : 0;

    public void Dispose()
    {
        _stream.Dispose(); // closes the handle, which aborts pending reads and writes
        _handle.Dispose();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DCB
    {
        public uint DCBlength;
        public uint BaudRate;
        public uint Flags;
        public ushort wReserved;
        public ushort XonLim;
        public ushort XoffLim;
        public byte ByteSize;
        public byte Parity;
        public byte StopBits;
        public byte XonChar;
        public byte XoffChar;
        public byte ErrorChar;
        public byte EofChar;
        public byte EvtChar;
        public ushort wReserved1;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct COMMTIMEOUTS
    {
        public uint ReadIntervalTimeout;
        public uint ReadTotalTimeoutMultiplier;
        public uint ReadTotalTimeoutConstant;
        public uint WriteTotalTimeoutMultiplier;
        public uint WriteTotalTimeoutConstant;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(string name, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetupComm(SafeFileHandle h, uint inQueue, uint outQueue);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetCommState(SafeFileHandle h, ref DCB dcb);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetCommState(SafeFileHandle h, ref DCB dcb);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetCommTimeouts(SafeFileHandle h, ref COMMTIMEOUTS timeouts);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool PurgeComm(SafeFileHandle h, uint flags);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool EscapeCommFunction(SafeFileHandle h, uint function);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetCommModemStatus(SafeFileHandle h, out uint status);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool ClearCommError(SafeFileHandle h, out uint errors, IntPtr stat);
}

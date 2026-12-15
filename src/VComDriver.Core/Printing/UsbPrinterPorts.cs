using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace VComDriver.Core.Printing;

/// <summary>A USB printer port as Windows names it (USB001...), with the device it belongs to.</summary>
public sealed record UsbPrinterPort(string PortName, string DevicePath, string Description, IReadOnlyList<string> Queues)
{
    public string Display
    {
        get
        {
            var text = $"{PortName} – {Description}";
            return Queues.Count > 0 ? $"{text}  (queue: {string.Join(", ", Queues)})" : text;
        }
    }
}

/// <summary>
/// Finds USB printers through the usbprint device interface and writes to them directly,
/// bypassing the spooler, the same way the USB port monitor does. Works with or without a printer driver.
/// </summary>
public static class UsbPrinterPorts
{
    private static readonly Guid UsbPrintInterface = new("28d78fad-5a12-11d1-ae5b-0000f803a8c2");
    private const int ChunkSize = 4096;

    public static IReadOnlyList<UsbPrinterPort> Enumerate()
    {
        var queuesByPort = ReadQueuePorts();
        var result = new List<UsbPrinterPort>();
        var guid = UsbPrintInterface;

        var info = SetupDiGetClassDevsW(ref guid, IntPtr.Zero, IntPtr.Zero, DIGCF_PRESENT | DIGCF_DEVICEINTERFACE);
        if (info == INVALID_HANDLE_VALUE)
        {
            return result;
        }

        try
        {
            for (uint index = 0; ; index++)
            {
                var iface = new SP_DEVICE_INTERFACE_DATA { cbSize = Marshal.SizeOf<SP_DEVICE_INTERFACE_DATA>() };
                if (!SetupDiEnumDeviceInterfaces(info, IntPtr.Zero, ref guid, index, ref iface))
                {
                    break;
                }

                var devInfo = new SP_DEVINFO_DATA { cbSize = Marshal.SizeOf<SP_DEVINFO_DATA>() };
                var path = GetDevicePath(info, ref iface, ref devInfo);
                if (path is null)
                {
                    continue;
                }

                var portName = ReadPortName(info, ref iface) ?? $"USB{index + 1:000}";
                var description = ReadDescription(info, ref devInfo) ?? "USB printer";
                result.Add(new UsbPrinterPort(portName, path, description,
                    queuesByPort.TryGetValue(portName, out var queues) ? queues : Array.Empty<string>()));
            }
        }
        finally
        {
            SetupDiDestroyDeviceInfoList(info);
        }

        return result.OrderBy(p => p.PortName, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public static UsbPrinterPort? Find(string portName) =>
        Enumerate().FirstOrDefault(p => string.Equals(p.PortName, portName, StringComparison.OrdinalIgnoreCase));

    /// <summary>Sends one job to the printer. Throws if the port is not connected or the printer stops accepting data.</summary>
    public static async Task SendAsync(string portName, byte[] data, TimeSpan timeout, CancellationToken ct = default)
    {
        var port = Find(portName)
            ?? throw new InvalidOperationException($"{portName} is not connected. Check that the printer is switched on and plugged in.");

        using var handle = CreateFileW(port.DevicePath, GENERIC_READ | GENERIC_WRITE, FILE_SHARE_READ | FILE_SHARE_WRITE,
            IntPtr.Zero, OPEN_EXISTING, FILE_FLAG_OVERLAPPED, IntPtr.Zero);
        if (handle.IsInvalid)
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(), $"Cannot open {portName}.");
        }

        using var stream = new FileStream(handle, FileAccess.Write, 1, isAsync: true);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(timeout);
        try
        {
            for (var offset = 0; offset < data.Length; offset += ChunkSize)
            {
                await stream.WriteAsync(data.AsMemory(offset, Math.Min(ChunkSize, data.Length - offset)), limit.Token);
            }
            await stream.FlushAsync(limit.Token);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new TimeoutException($"{portName} stopped accepting data (offline, out of paper, or cover open?).");
        }
    }

    private static string? GetDevicePath(IntPtr info, ref SP_DEVICE_INTERFACE_DATA iface, ref SP_DEVINFO_DATA devInfo)
    {
        SetupDiGetDeviceInterfaceDetailW(info, ref iface, IntPtr.Zero, 0, out var required, IntPtr.Zero);
        if (required <= 0)
        {
            return null;
        }

        var buffer = Marshal.AllocHGlobal(required);
        try
        {
            // cbSize of SP_DEVICE_INTERFACE_DETAIL_DATA_W: 8 on 64-bit, 6 on 32-bit.
            Marshal.WriteInt32(buffer, IntPtr.Size == 8 ? 8 : 6);
            if (!SetupDiGetDeviceInterfaceDetailW(info, ref iface, buffer, required, out _, ref devInfo))
            {
                return null;
            }
            return Marshal.PtrToStringUni(buffer + 4);
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    private static string? ReadPortName(IntPtr info, ref SP_DEVICE_INTERFACE_DATA iface)
    {
        var hkey = SetupDiOpenDeviceInterfaceRegKey(info, ref iface, 0, KEY_READ);
        if (hkey == INVALID_HANDLE_VALUE)
        {
            return null;
        }

        using var key = RegistryKey.FromHandle(new SafeRegistryHandle(hkey, ownsHandle: true));
        if (key.GetValue("Port Number") is int number)
        {
            var baseName = key.GetValue("Base Name") as string;
            return $"{(string.IsNullOrWhiteSpace(baseName) ? "USB" : baseName)}{number:000}";
        }
        return null;
    }

    private static string? ReadDescription(IntPtr info, ref SP_DEVINFO_DATA devInfo)
    {
        // The product string the printer reports (e.g. "TM-T20II") is more useful than "USB Printing Support".
        var key = DEVPKEY_Device_BusReportedDeviceDesc;
        var buffer = new byte[1024];
        if (SetupDiGetDevicePropertyW(info, ref devInfo, ref key, out _, buffer, buffer.Length, out var size, 0) && size > 2)
        {
            var text = Encoding.Unicode.GetString(buffer, 0, size).TrimEnd('\0').Trim();
            if (text.Length > 0)
            {
                return text;
            }
        }

        foreach (var property in new[] { SPDRP_FRIENDLYNAME, SPDRP_DEVICEDESC })
        {
            if (SetupDiGetDeviceRegistryPropertyW(info, ref devInfo, property, out _, buffer, buffer.Length, out size) && size > 2)
            {
                var text = Encoding.Unicode.GetString(buffer, 0, size).TrimEnd('\0').Trim();
                if (text.Length > 0)
                {
                    return text;
                }
            }
        }
        return null;
    }

    /// <summary>Map of port name (USB001) to the Windows print queues that use it.</summary>
    private static Dictionary<string, List<string>> ReadQueuePorts()
    {
        var map = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        using var printers = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Print\Printers");
        if (printers is null)
        {
            return map;
        }

        foreach (var name in printers.GetSubKeyNames())
        {
            using var printer = printers.OpenSubKey(name);
            if (printer?.GetValue("Port") is not string ports)
            {
                continue;
            }

            foreach (var port in ports.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (!map.TryGetValue(port, out var list))
                {
                    map[port] = list = new List<string>();
                }
                list.Add(name);
            }
        }
        return map;
    }

    // ---- Win32 ----
    private const uint DIGCF_PRESENT = 0x02;
    private const uint DIGCF_DEVICEINTERFACE = 0x10;
    private const uint SPDRP_DEVICEDESC = 0x00;
    private const uint SPDRP_FRIENDLYNAME = 0x0C;
    private const int KEY_READ = 0x20019;
    private const uint GENERIC_READ = 0x80000000;
    private const uint GENERIC_WRITE = 0x40000000;
    private const uint FILE_SHARE_READ = 0x1;
    private const uint FILE_SHARE_WRITE = 0x2;
    private const uint OPEN_EXISTING = 3;
    private const uint FILE_FLAG_OVERLAPPED = 0x40000000;
    private static readonly IntPtr INVALID_HANDLE_VALUE = new(-1);

    private static DEVPROPKEY DEVPKEY_Device_BusReportedDeviceDesc =
        new() { fmtid = new Guid("540b947e-8b40-45bc-a8a2-6a0b894cbda2"), pid = 4 };

    [StructLayout(LayoutKind.Sequential)]
    private struct SP_DEVICE_INTERFACE_DATA
    {
        public int cbSize;
        public Guid InterfaceClassGuid;
        public int Flags;
        public IntPtr Reserved;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SP_DEVINFO_DATA
    {
        public int cbSize;
        public Guid ClassGuid;
        public int DevInst;
        public IntPtr Reserved;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DEVPROPKEY
    {
        public Guid fmtid;
        public uint pid;
    }

    [DllImport("setupapi.dll", SetLastError = true)]
    private static extern IntPtr SetupDiGetClassDevsW(ref Guid classGuid, IntPtr enumerator, IntPtr parent, uint flags);

    [DllImport("setupapi.dll", SetLastError = true)]
    private static extern bool SetupDiEnumDeviceInterfaces(IntPtr info, IntPtr devInfo, ref Guid guid, uint index, ref SP_DEVICE_INTERFACE_DATA data);

    [DllImport("setupapi.dll", SetLastError = true)]
    private static extern bool SetupDiGetDeviceInterfaceDetailW(IntPtr info, ref SP_DEVICE_INTERFACE_DATA data, IntPtr detail, int size, out int required, IntPtr devInfo);

    [DllImport("setupapi.dll", SetLastError = true)]
    private static extern bool SetupDiGetDeviceInterfaceDetailW(IntPtr info, ref SP_DEVICE_INTERFACE_DATA data, IntPtr detail, int size, out int required, ref SP_DEVINFO_DATA devInfo);

    [DllImport("setupapi.dll", SetLastError = true)]
    private static extern IntPtr SetupDiOpenDeviceInterfaceRegKey(IntPtr info, ref SP_DEVICE_INTERFACE_DATA data, int reserved, int samDesired);

    [DllImport("setupapi.dll", SetLastError = true)]
    private static extern bool SetupDiGetDevicePropertyW(IntPtr info, ref SP_DEVINFO_DATA devInfo, ref DEVPROPKEY key, out uint type, byte[] buffer, int size, out int required, uint flags);

    [DllImport("setupapi.dll", SetLastError = true)]
    private static extern bool SetupDiGetDeviceRegistryPropertyW(IntPtr info, ref SP_DEVINFO_DATA devInfo, uint property, out uint type, byte[] buffer, int size, out int required);

    [DllImport("setupapi.dll", SetLastError = true)]
    private static extern bool SetupDiDestroyDeviceInfoList(IntPtr info);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern SafeFileHandle CreateFileW(string name, uint access, uint share, IntPtr security, uint creation, uint flags, IntPtr template);
}

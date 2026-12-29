using Microsoft.Win32;

namespace VComDriver.Core.Util;

/// <summary>Finds which Plug and Play device owns a COM name, so errors can say who holds it.</summary>
public static class PortDevices
{
    /// <summary>True if Windows currently has a device named <paramref name="name"/> (e.g. COM2 or CNCB1),
    /// i.e. CreateFile("\\.\name") can reach a driver.</summary>
    public static bool DosDeviceExists(string name)
    {
        var buffer = new char[1024];
        return QueryDosDeviceW(name, buffer, buffer.Length) != 0;
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode, SetLastError = true)]
    private static extern uint QueryDosDeviceW(string name, [System.Runtime.InteropServices.Out] char[] target, int max);

    /// <summary>The device's friendly name (e.g. "Communications Port (COM2)"), or null if not found.</summary>
    public static string? FindDeviceName(string portName) => AllDeviceNames().GetValueOrDefault(portName);

    /// <summary>Friendly device name per COM name, for every device Windows knows, connected or not.</summary>
    public static Dictionary<string, string> AllDeviceNames()
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        using var enumKey = OpenOrNull(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Enum");
        foreach (var bus in enumKey?.GetSubKeyNames() ?? Array.Empty<string>())
        {
            using var busKey = OpenOrNull(enumKey!, bus);
            foreach (var device in busKey?.GetSubKeyNames() ?? Array.Empty<string>())
            {
                using var deviceKey = OpenOrNull(busKey!, device);
                foreach (var instance in deviceKey?.GetSubKeyNames() ?? Array.Empty<string>())
                {
                    using var parameters = OpenOrNull(deviceKey!, instance + @"\Device Parameters");
                    if (parameters?.GetValue("PortName") is not string name || string.IsNullOrWhiteSpace(name))
                    {
                        continue;
                    }

                    using var instanceKey = OpenOrNull(deviceKey!, instance);
                    var friendly = instanceKey?.GetValue("FriendlyName") as string
                        ?? instanceKey?.GetValue("DeviceDesc") as string;
                    result.TryAdd(name.Trim(), Clean(friendly) ?? $@"{bus}\{device}");
                }
            }
        }
        return result;
    }

    /// <summary>Device Manager problem codes of all present devices under Enum\<paramref name="devicePath"/>
    /// (e.g. ROOT\COM0COM); 0 means the device is running.</summary>
    public static List<int> ProblemCodes(string devicePath)
    {
        var result = new List<int>();
        using var key = OpenOrNull(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Enum\" + devicePath);
        foreach (var instance in key?.GetSubKeyNames() ?? Array.Empty<string>())
        {
            if (CM_Locate_DevNodeW(out var node, $@"{devicePath}\{instance}", 0) == 0 &&
                CM_Get_DevNode_Status(out var status, out var problem, node, 0) == 0)
            {
                result.Add((status & DN_HAS_PROBLEM) != 0 ? (int)problem : 0);
            }
        }
        return result;
    }

    /// <summary>Instance names of the devices under Enum\<paramref name="devicePath"/> that are present now.</summary>
    public static List<string> PresentInstances(string devicePath)
    {
        using var key = OpenOrNull(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Enum\" + devicePath);
        return (key?.GetSubKeyNames() ?? Array.Empty<string>())
            .Where(instance => CM_Locate_DevNodeW(out _, $@"{devicePath}\{instance}", 0) == 0)
            .ToList();
    }

    /// <summary>A value from the device's "Device Parameters" key, or null if it has none.</summary>
    public static object? ReadParameter(string instanceId, string name)
    {
        using var key = OpenOrNull(Registry.LocalMachine, $@"SYSTEM\CurrentControlSet\Enum\{instanceId}\Device Parameters");
        return key?.GetValue(name);
    }

    private const uint DN_HAS_PROBLEM = 0x400;

    [System.Runtime.InteropServices.DllImport("cfgmgr32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern uint CM_Locate_DevNodeW(out uint node, string instanceId, uint flags);

    [System.Runtime.InteropServices.DllImport("cfgmgr32.dll")]
    private static extern uint CM_Get_DevNode_Status(out uint status, out uint problem, uint node, uint flags);

    private static RegistryKey? OpenOrNull(RegistryKey parent, string name)
    {
        try
        {
            return parent.OpenSubKey(name);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            return null; // some device keys are not readable without elevation
        }
    }

    // DeviceDesc can be "@oem12.inf,%desc%;Readable name".
    private static string? Clean(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }
        var semicolon = value.LastIndexOf(';');
        return value.StartsWith('@') && semicolon >= 0 ? value[(semicolon + 1)..] : value;
    }
}

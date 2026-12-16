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
    public static string? FindDeviceName(string portName)
    {
        try
        {
            using var enumKey = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Enum");
            if (enumKey is null)
            {
                return null;
            }

            foreach (var bus in enumKey.GetSubKeyNames())
            {
                using var busKey = enumKey.OpenSubKey(bus);
                if (busKey is null)
                {
                    continue;
                }

                foreach (var device in busKey.GetSubKeyNames())
                {
                    using var deviceKey = busKey.OpenSubKey(device);
                    if (deviceKey is null)
                    {
                        continue;
                    }

                    foreach (var instance in deviceKey.GetSubKeyNames())
                    {
                        using var parameters = deviceKey.OpenSubKey(instance + @"\Device Parameters");
                        if (parameters?.GetValue("PortName") is string name &&
                            name.Trim().Equals(portName, StringComparison.OrdinalIgnoreCase))
                        {
                            using var instanceKey = deviceKey.OpenSubKey(instance);
                            var friendly = instanceKey?.GetValue("FriendlyName") as string
                                ?? instanceKey?.GetValue("DeviceDesc") as string;
                            return Clean(friendly) ?? $@"{bus}\{device}";
                        }
                    }
                }
            }
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            // fall through: unknown owner
        }

        return null;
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

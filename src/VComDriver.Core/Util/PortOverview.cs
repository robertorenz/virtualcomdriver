using VComDriver.Core.Engine;

namespace VComDriver.Core.Util;

public enum PortAvailability
{
    /// <summary>The port exists and nothing has it open.</summary>
    Available,
    /// <summary>The port exists and a program (or a route of this app) has it open.</summary>
    Busy,
    /// <summary>No such port right now, but Windows keeps the number for a device.</summary>
    Reserved,
    /// <summary>The port is configured but cannot be opened.</summary>
    NotWorking,
}

/// <param name="Device">What provides the port, or null when unknown.</param>
public sealed record PortStatus(string Name, PortAvailability State, string? Device, string Detail);

/// <param name="Ports">Every COM name that exists, is configured, or is reserved, in numeric order.</param>
/// <param name="FreeNames">The lowest numbers a new port can take without a conflict.</param>
public sealed record PortOverview(IReadOnlyList<PortStatus> Ports, IReadOnlyList<string> FreeNames);

public static class PortProbe
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(4);

    /// <summary>Opens and immediately closes the port to see whether it is free. Windows has no way to ask
    /// this without opening it. Some drivers (Bluetooth) block while opening, hence the time limit.</summary>
    public static async Task<(PortAvailability State, string Detail)> CheckAsync(string name)
    {
        try
        {
            return Describe(await Task.Run(() => Win32Serial.TryOpen(name)).WaitAsync(Timeout));
        }
        catch (TimeoutException)
        {
            return (PortAvailability.NotWorking, "The device did not respond.");
        }
    }

    /// <param name="error">Win32 error from opening the port; 0 if it opened.</param>
    internal static (PortAvailability State, string Detail) Describe(int error) => error switch
    {
        0 => (PortAvailability.Available, "Ready to use."),
        5 or 32 => (PortAvailability.Busy, "Open in another program."),
        2 or 3 => (PortAvailability.NotWorking, "Windows has not started this port."),
        _ => (PortAvailability.NotWorking, new System.ComponentModel.Win32Exception(error).Message),
    };
}

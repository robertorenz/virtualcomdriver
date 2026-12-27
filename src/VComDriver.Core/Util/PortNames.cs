using System.IO.Ports;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace VComDriver.Core.Util;

public static partial class PortNames
{
    [GeneratedRegex(@"^COM([1-9]\d{0,2})$", RegexOptions.IgnoreCase)]
    private static partial Regex ComRegex();

    /// <summary>Accepts "com10", " COM10 " or "10" and returns "COM10". Valid range COM1–COM255.</summary>
    public static bool TryNormalize(string? input, out string name)
    {
        name = (input ?? "").Trim().ToUpperInvariant();
        if (name.Length > 0 && name.All(char.IsDigit))
        {
            name = "COM" + name;
        }

        var match = ComRegex().Match(name);
        return match.Success && int.Parse(match.Groups[1].Value) <= 255;
    }

    public static int Number(string name)
    {
        var match = ComRegex().Match(name);
        return match.Success ? int.Parse(match.Groups[1].Value) : int.MaxValue;
    }

    /// <summary>Splits "COM20, COM21; com22" into its parts (not validated).</summary>
    public static List<string> ParseList(string? text) =>
        (text ?? "")
            .Split(new[] { ',', ';', ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToList();

    /// <summary>COM ports Windows currently publishes (HARDWARE\DEVICEMAP\SERIALCOMM).</summary>
    public static IReadOnlyList<string> Existing()
    {
        try
        {
            return SerialPort.GetPortNames()
                .Select(p => p.Trim().ToUpperInvariant())
                .Where(p => ComRegex().IsMatch(p))
                .Distinct()
                .OrderBy(Number)
                .ToList();
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            return Array.Empty<string>();
        }
    }

    /// <summary>COM numbers Windows keeps for a device in its COM port database, whether or not the device is
    /// connected. com0com's setupc stops and asks about these ("already logged as in use").</summary>
    public static IReadOnlyList<string> Reserved()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\COM Name Arbiter");
            return ParseDatabase(key?.GetValue("ComDB") as byte[]);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            return Array.Empty<string>();
        }
    }

    /// <summary>The database is a bit field: bit 0 of byte 0 is COM1.</summary>
    internal static IReadOnlyList<string> ParseDatabase(byte[]? bits)
    {
        var result = new List<string>();
        for (var i = 0; bits is not null && i < Math.Min(bits.Length * 8, 255); i++)
        {
            if ((bits[i / 8] & (1 << (i % 8))) != 0)
            {
                result.Add($"COM{i + 1}");
            }
        }
        return result;
    }

    /// <summary>Returns the lowest free COM names at or above <paramref name="start"/>.</summary>
    public static List<string> SuggestFree(ISet<string> used, int count, int start = 10)
    {
        var result = new List<string>();
        for (var n = start; n <= 255 && result.Count < count; n++)
        {
            var name = $"COM{n}";
            if (!used.Contains(name))
            {
                result.Add(name);
            }
        }
        return result;
    }
}

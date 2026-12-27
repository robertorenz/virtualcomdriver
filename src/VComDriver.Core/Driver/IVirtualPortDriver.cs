namespace VComDriver.Core.Driver;

/// <summary>
/// The kernel-driver boundary. Everything above it (routing, printing, UI) is driver-agnostic.
/// The first implementation drives com0com; a native KMDF driver can implement the same contract.
/// </summary>
public interface IVirtualPortDriver
{
    string DisplayName { get; }

    DriverStatus GetStatus();

    /// <summary>Why Windows refuses to run the installed driver, or null if it is not known to be blocked.</summary>
    string? GetBlockReason();

    Task<IReadOnlyList<VirtualPairInfo>> ListPairsAsync(CancellationToken ct = default);

    /// <summary>Creates all pairs in one operation (one elevation prompt), in request order.
    /// Either every pair is created or none is.</summary>
    Task<IReadOnlyList<VirtualPairInfo>> CreatePairsAsync(IReadOnlyList<PairRequest> requests, CancellationToken ct = default);

    Task RemovePairsAsync(IReadOnlyCollection<int> indexes, CancellationToken ct = default);
}

/// <param name="PortNameA">COM name for end A, or null for a hidden end.</param>
/// <param name="PortNameB">COM name for end B, or null for a hidden end the engine opens.</param>
public sealed record PairRequest(string? PortNameA, string? PortNameB, bool EmulateBaudRate = false);

public sealed record DriverStatus(bool Installed, string DisplayName, string? Location, string Message);

public sealed class VirtualPairInfo
{
    public int Index { get; init; }
    public Dictionary<string, string> ParamsA { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, string> ParamsB { get; init; } = new(StringComparer.OrdinalIgnoreCase);

    public string? PortNameA => VisibleName(ParamsA);
    public string? PortNameB => VisibleName(ParamsB);

    /// <summary>Name to pass to CreateFile (without the \\.\ prefix).</summary>
    public string OpenNameA => PortNameA ?? $"CNCA{Index}";
    public string OpenNameB => PortNameB ?? $"CNCB{Index}";

    private static string? VisibleName(Dictionary<string, string> p)
    {
        if (!p.TryGetValue("PortName", out var name) || string.IsNullOrWhiteSpace(name) || name == "-")
        {
            return null;
        }

        // com0com 3.x: "PortName=COM#" means "Ports class, number chosen by setupc".
        if (name == "COM#" && p.TryGetValue("RealPortName", out var real) && !string.IsNullOrWhiteSpace(real))
        {
            return real.ToUpperInvariant();
        }

        return name.ToUpperInvariant();
    }
}

public sealed class DriverException : Exception
{
    public DriverException(string message, string? details = null) : base(message)
    {
        Details = details;
    }

    /// <summary>Raw tool output, for the "details" part of an error dialog.</summary>
    public string? Details { get; }
}

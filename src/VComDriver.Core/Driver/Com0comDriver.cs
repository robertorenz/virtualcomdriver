using System.ComponentModel;
using System.Diagnostics;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using VComDriver.Core.Util;

namespace VComDriver.Core.Driver;

/// <summary>
/// Drives the com0com null-modem emulator through its <c>setupc.exe</c> command-line tool.
/// Listing runs unelevated; creating and removing pairs runs one elevated batch per operation,
/// so the user sees a single UAC prompt even when a route needs several pairs.
/// </summary>
public sealed partial class Com0comDriver : IVirtualPortDriver
{
    public const string DownloadUrl = "https://sourceforge.net/projects/com0com/files/com0com/2.2.2.0/";
    private const string ServiceKey = @"SYSTEM\CurrentControlSet\Services\com0com";
    private const string ParametersKey = ServiceKey + @"\Parameters";
    private const string PortDevicePath = @"COM0COM\PORT";

    // The bus device is filed under its hardware ID or its setup class, depending on how it was installed.
    private static readonly string[] BusDevicePaths = { @"ROOT\COM0COM", @"ROOT\CNCPORTS" };

    private readonly Func<string?> _pathOverride;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public Com0comDriver(Func<string?>? pathOverride = null)
    {
        _pathOverride = pathOverride ?? (() => null);
    }

    public string DisplayName => "com0com";

    public string? LocateSetupc()
    {
        var configured = _pathOverride();
        if (!string.IsNullOrWhiteSpace(configured))
        {
            var candidate = Directory.Exists(configured) ? Path.Combine(configured, "setupc.exe") : configured;
            return File.Exists(candidate) ? candidate : null;
        }

        foreach (var folder in new[] { Environment.SpecialFolder.ProgramFilesX86, Environment.SpecialFolder.ProgramFiles })
        {
            var root = Environment.GetFolderPath(folder);
            if (string.IsNullOrEmpty(root))
            {
                continue;
            }

            var candidate = Path.Combine(root, "com0com", "setupc.exe");
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    public DriverStatus GetStatus()
    {
        var setupc = LocateSetupc();
        using var service = Registry.LocalMachine.OpenSubKey(ServiceKey);

        if (setupc is null)
        {
            return new DriverStatus(false, DisplayName, null, service is not null
                ? "The com0com driver is registered, but setupc.exe was not found. Point the app to its folder."
                : "com0com is not installed. Install the signed com0com driver to create virtual ports.");
        }

        var version = FileVersionInfo.GetVersionInfo(setupc).FileVersion;
        var versionText = string.IsNullOrWhiteSpace(version) ? "" : $" (setupc {version})";
        return new DriverStatus(true, DisplayName, setupc, service is not null
            ? $"Driver installed and ready{versionText}."
            : $"setupc.exe found{versionText}. The driver service is installed with the first pair.");
    }

    public string? GetBlockReason()
    {
        var driverFile = Path.Combine(Environment.SystemDirectory, "drivers", "com0com.sys");
        var version = File.Exists(driverFile) ? FileVersionInfo.GetVersionInfo(driverFile).FileVersion : null;
        return DescribeBlock(
            BusDevicePaths.SelectMany(PortDevices.ProblemCodes).ToList(), version);
    }

    internal static string? DescribeBlock(IReadOnlyCollection<int> problemCodes, string? version)
    {
        // 48: blocked from starting; 52: digital signature not accepted. One running device proves the driver loads.
        var code = problemCodes.FirstOrDefault(c => c is 48 or 52);
        if (code == 0 || problemCodes.Contains(0))
        {
            return null;
        }

        var name = string.IsNullOrWhiteSpace(version) ? "com0com driver" : $"com0com {version.Trim()} driver";
        var fix = version?.TrimStart().StartsWith("3.", StringComparison.Ordinal) == true
            ? "Uninstall com0com 3.0, restart Windows, and install the older com0com 2.2.2.0 (x64, signed) package instead."
            : "Secure Boot, Memory integrity or the Windows driver policy can cause this. Ask your administrator before changing those settings.";
        return $"Windows is blocking the {name} because it does not accept its digital signature (Device Manager code {code}). " +
               $"Virtual ports cannot work until this is fixed. {fix}";
    }

    public async Task<IReadOnlyList<VirtualPairInfo>> ListPairsAsync(CancellationToken ct = default)
    {
        var setupc = LocateSetupc();
        if (setupc is not null)
        {
            try
            {
                var psi = new ProcessStartInfo(setupc, "--silent list")
                {
                    WorkingDirectory = Path.GetDirectoryName(setupc)!,
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true,
                };

                using var process = Process.Start(psi);
                if (process is not null)
                {
                    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    timeout.CancelAfter(TimeSpan.FromSeconds(30));
                    var stdout = process.StandardOutput.ReadToEndAsync(timeout.Token);
                    var stderr = process.StandardError.ReadToEndAsync(timeout.Token);
                    try
                    {
                        await process.WaitForExitAsync(timeout.Token);
                    }
                    catch (OperationCanceledException)
                    {
                        try
                        {
                            process.Kill(entireProcessTree: true);
                        }
                        catch (InvalidOperationException)
                        {
                        }
                        throw;
                    }

                    if (process.ExitCode == 0)
                    {
                        // Unelevated setupc may list nothing; then read the registry below. Whether a listed
                        // pair really works is checked separately (MissingDevices).
                        var pairs = Com0comParser.ParseList(await stdout + "\n" + await stderr);
                        if (pairs.Count > 0)
                        {
                            return pairs;
                        }
                    }
                }
            }
            catch (Win32Exception)
            {
                // e.g. ERROR_ELEVATION_REQUIRED (740): fall back to the registry below.
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
            }
        }

        return ReadPairsFromRegistry();
    }

    public async Task<IReadOnlyList<VirtualPairInfo>> CreatePairsAsync(IReadOnlyList<PairRequest> requests, CancellationToken ct = default)
    {
        if (requests.Count == 0)
        {
            return Array.Empty<VirtualPairInfo>();
        }

        var setupc = RequireSetupc();
        if (GetBlockReason() is { } blocked)
        {
            throw new DriverException(blocked);
        }

        var before = (await ListPairsAsync(ct)).Select(p => p.Index).ToHashSet();

        // A new pair takes the lowest unused number, so clear what removed pairs left behind under it.
        var commands = LeftoverSettings()
            .Select(ForgetCommand)
            .Concat(requests.Select(r => InstallCommand(setupc, r)))
            .ToList();
        var (exitCode, output) = await RunBatchAsync(setupc, commands, ct);

        var fresh = (await ListPairsAsync(ct)).Where(p => !before.Contains(p.Index)).ToList();
        var matched = new List<VirtualPairInfo>();
        foreach (var request in requests)
        {
            var match = fresh.FirstOrDefault(p => !matched.Contains(p)
                && string.Equals(p.PortNameA, request.PortNameA, StringComparison.OrdinalIgnoreCase));
            if (match is null)
            {
                break;
            }
            matched.Add(match);
        }

        if (exitCode != 0 || matched.Count != requests.Count)
        {
            if (fresh.Count > 0)
            {
                try
                {
                    await RunBatchAsync(setupc, RemoveCommands(setupc, fresh.Select(p => p.Index)), CancellationToken.None);
                }
                catch (DriverException)
                {
                    // Best effort: leftovers show up as unowned pairs on the Driver page.
                }
            }

            throw new DriverException("com0com could not create the requested virtual ports.", output);
        }

        // setupc can record a pair even when Windows refuses to start the driver (unsigned 3.0 package,
        // Memory integrity). Make sure the ports really exist before reporting success.
        var missing = await WaitForDevicesAsync(matched, TimeSpan.FromSeconds(8), ct);
        if (missing.Count > 0)
        {
            try
            {
                await RunBatchAsync(setupc, RemoveCommands(setupc, matched.Select(p => p.Index)), CancellationToken.None);
            }
            catch (DriverException)
            {
            }

            throw new DriverException(
                $"com0com accepted the request, but Windows did not start the port ({string.Join(", ", missing)} does not exist). " +
                (GetBlockReason() ?? "Check Device Manager for a com0com device with a warning, and restart Windows if com0com was just installed."),
                output);
        }

        return matched;
    }

    /// <summary>Names (visible or internal) of the given pairs that Windows has not created yet.</summary>
    public static List<string> MissingDevices(IEnumerable<VirtualPairInfo> pairs) =>
        pairs.SelectMany(p => new[] { p.OpenNameA, p.OpenNameB })
            .Where(name => !PortDevices.DosDeviceExists(name))
            .ToList();

    private static async Task<List<string>> WaitForDevicesAsync(IReadOnlyList<VirtualPairInfo> pairs, TimeSpan timeout, CancellationToken ct)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (true)
        {
            var missing = MissingDevices(pairs);
            if (missing.Count == 0 || DateTime.UtcNow >= deadline)
            {
                return missing;
            }
            await Task.Delay(250, ct);
        }
    }

    public async Task RemovePairsAsync(IReadOnlyCollection<int> indexes, CancellationToken ct = default)
    {
        if (indexes.Count == 0)
        {
            return;
        }

        var setupc = RequireSetupc();
        var (exitCode, output) = await RunBatchAsync(setupc, RemoveCommands(setupc, indexes), ct);
        if (exitCode != 0)
        {
            throw new DriverException("com0com could not remove the virtual ports.", output);
        }
    }

    private string RequireSetupc() =>
        LocateSetupc() ?? throw new DriverException("com0com is not installed (setupc.exe was not found).");

    private static string BuildParams(string? portName, bool emulateBaudRate)
    {
        var text = $"PortName={(string.IsNullOrWhiteSpace(portName) ? "-" : portName)}";
        return emulateBaudRate ? text + ",EmuBR=yes" : text;
    }

    // No --silent for install: with it, setupc quietly answers "no" to questions such as
    // "COM2 is already logged as in use, use it anyway?" and leaves a half-made pair behind.
    private static string InstallCommand(string setupc, PairRequest r) =>
        $"\"{setupc}\" install {BuildParams(r.PortNameA, r.EmulateBaudRate)} {BuildParams(r.PortNameB, r.EmulateBaudRate)}\r\n" +
        "if errorlevel 1 exit /b 1";

    /// <summary>com0com 2.2.2.0 deletes the devices of a removed pair but keeps its settings, port names included.
    /// Delete those too, so the names are free again.</summary>
    internal static List<string> RemoveCommands(string setupc, IEnumerable<int> indexes) =>
        indexes.SelectMany(i => new[]
        {
            $"\"{setupc}\" --silent remove {i}\r\nif errorlevel 1 exit /b 1",
            ForgetCommand($"CNCA{i}"),
            ForgetCommand($"CNCB{i}"),
        }).ToList();

    // Fails harmlessly when the end has no stored settings.
    private static string ForgetCommand(string port) =>
        $"\"%SystemRoot%\\System32\\reg.exe\" delete \"HKLM\\{ParametersKey}\\{port}\" /f >nul 2>&1";

    private async Task<(int ExitCode, string Output)> RunBatchAsync(string setupc, IReadOnlyList<string> commands, CancellationToken ct)
    {
        var toolDir = Path.GetDirectoryName(setupc)!;
        var workDir = Path.Combine(Path.GetTempPath(), "VComDriver");
        Directory.CreateDirectory(workDir);
        var id = Guid.NewGuid().ToString("N");
        var script = Path.Combine(workDir, $"setupc-{id}.cmd");
        var log = Path.Combine(workDir, $"setupc-{id}.log");

        var sb = new StringBuilder();
        sb.AppendLine("@echo off");
        sb.AppendLine($"cd /d \"{toolDir}\"");
        foreach (var command in commands)
        {
            sb.AppendLine(command);
        }
        sb.AppendLine("exit /b 0");
        await File.WriteAllTextAsync(script, sb.ToString(), new UTF8Encoding(false), ct);

        var psi = new ProcessStartInfo("cmd.exe", $"/d /s /c \"\"{script}\" > \"{log}\" 2>&1\"")
        {
            WorkingDirectory = toolDir,
            WindowStyle = ProcessWindowStyle.Hidden,
        };
        if (IsElevated())
        {
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
        }
        else
        {
            psi.UseShellExecute = true;
            psi.Verb = "runas";
        }

        await _gate.WaitAsync(ct);
        try
        {
            using var process = Process.Start(psi) ?? throw new DriverException("Could not start setupc.exe.");
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromMinutes(5));
            await process.WaitForExitAsync(timeout.Token);
            var output = File.Exists(log) ? await File.ReadAllTextAsync(log, CancellationToken.None) : "";
            return (process.ExitCode, output.Trim());
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            throw new DriverException("Administrator approval was declined. Creating or removing virtual ports needs administrator rights.");
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new DriverException("setupc.exe did not finish within 5 minutes.");
        }
        finally
        {
            _gate.Release();
            TryDelete(script);
            TryDelete(log);
        }
    }

    [GeneratedRegex(@"^CNC([AB])(\d+)$", RegexOptions.IgnoreCase)]
    private static partial Regex PortKeyRegex();

    internal static IReadOnlyList<VirtualPairInfo> ReadPairsFromRegistry()
    {
        var settings = ReadSettings();
        return BuildPairs(settings, ExistingIndexes(settings.Keys));
    }

    /// <summary>Ports (CNCA1...) that still have stored settings although their pair was removed.</summary>
    private static List<string> LeftoverSettings()
    {
        var ports = ReadSettings().Keys;
        var existing = ExistingIndexes(ports);
        return ports.Where(port => PairIndex(port) is { } index && !existing.Contains(index)).ToList();
    }

    /// <summary>Numbers of the pairs Windows has a device for, running or not.</summary>
    private static HashSet<int> ExistingIndexes(IEnumerable<string> configuredPorts)
    {
        var ports = PortDevices.PresentInstances(PortDevicePath);

        // A pair whose driver cannot start has no port devices, only its bus device, which holds the pair number.
        var buses = BusDevicePaths
            .SelectMany(path => PortDevices.PresentInstances(path)
                .Select(instance => PortDevices.ReadParameter($@"{path}\{instance}", "PortNum") as int?))
            .ToList();
        if (buses.Contains(null))
        {
            ports.AddRange(configuredPorts); // unknown number: do not mistake its settings for a leftover
        }

        return ports.Select(PairIndex).Concat(buses).OfType<int>().ToHashSet();
    }

    private static int? PairIndex(string port) =>
        PortKeyRegex().Match(port) is { Success: true } match ? int.Parse(match.Groups[2].Value) : null;

    private static Dictionary<string, Dictionary<string, string>> ReadSettings()
    {
        var settings = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
        using var root = Registry.LocalMachine.OpenSubKey(ParametersKey);
        foreach (var name in root?.GetSubKeyNames() ?? Array.Empty<string>())
        {
            using var key = root!.OpenSubKey(name);
            if (key is not null)
            {
                settings[name] = ReadValues(key);
            }
        }

        return settings;
    }

    /// <summary>Describes the pairs that exist in Windows using the stored port settings. Settings alone do not make
    /// a pair: com0com 2.2.2.0 keeps them after a pair is removed. It also stores none for an end that keeps its
    /// default (hidden) name.</summary>
    /// <param name="settings">Stored settings per port, keyed CNCA1, CNCB1...</param>
    /// <param name="existing">Numbers of the pairs that have a device in Windows.</param>
    internal static IReadOnlyList<VirtualPairInfo> BuildPairs(
        IReadOnlyDictionary<string, Dictionary<string, string>> settings, IEnumerable<int> existing)
    {
        Dictionary<string, string> Settings(string port) =>
            settings.GetValueOrDefault(port) ?? new(StringComparer.OrdinalIgnoreCase);

        return existing
            .Distinct()
            .OrderBy(index => index)
            .Select(index => new VirtualPairInfo
            {
                Index = index,
                ParamsA = Settings($"CNCA{index}"),
                ParamsB = Settings($"CNCB{index}"),
            })
            .ToList();
    }

    private static Dictionary<string, string> ReadValues(RegistryKey key)
    {
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in key.GetValueNames())
        {
            values[name] = Convert.ToString(key.GetValue(name)) ?? "";
        }
        return values;
    }

    private static bool IsElevated()
    {
        using var identity = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}

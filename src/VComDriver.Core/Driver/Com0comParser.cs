using System.Text.RegularExpressions;

namespace VComDriver.Core.Driver;

/// <summary>Parses the output of <c>setupc list</c>, e.g. "       CNCA0 PortName=COM10,EmuBR=yes".</summary>
public static partial class Com0comParser
{
    [GeneratedRegex(@"^\s*CNC(?<side>[AB])(?<idx>\d+)\s+(?<params>.*)$", RegexOptions.IgnoreCase)]
    private static partial Regex LineRegex();

    public static IReadOnlyList<VirtualPairInfo> ParseList(string output)
    {
        var a = new SortedDictionary<int, Dictionary<string, string>>();
        var b = new SortedDictionary<int, Dictionary<string, string>>();

        foreach (var raw in output.Split('\n'))
        {
            var match = LineRegex().Match(raw.TrimEnd('\r'));
            if (!match.Success)
            {
                continue;
            }

            var index = int.Parse(match.Groups["idx"].Value);
            var target = char.ToUpperInvariant(match.Groups["side"].Value[0]) == 'A' ? a : b;
            target[index] = ParseParams(match.Groups["params"].Value);
        }

        return a.Keys.Union(b.Keys).OrderBy(i => i).Select(i => new VirtualPairInfo
        {
            Index = i,
            ParamsA = a.GetValueOrDefault(i) ?? new(StringComparer.OrdinalIgnoreCase),
            ParamsB = b.GetValueOrDefault(i) ?? new(StringComparer.OrdinalIgnoreCase),
        }).ToList();
    }

    public static Dictionary<string, string> ParseParams(string text)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var part in text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var eq = part.IndexOf('=');
            if (eq > 0)
            {
                result[part[..eq].Trim()] = part[(eq + 1)..].Trim();
            }
        }
        return result;
    }
}

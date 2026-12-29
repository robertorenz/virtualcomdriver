using VComDriver.Core.Driver;

namespace VComDriver.Core.Tests;

public class Com0comParserTests
{
    [Fact]
    public void BlockedDriver_IsReportedWithTheRightFix()
    {
        Assert.Contains("2.2.2.0", Com0comDriver.DescribeBlock(new[] { 52, 52 }, "3.0.0.0"));
        Assert.DoesNotContain("install the older", Com0comDriver.DescribeBlock(new[] { 52 }, "2.2.2.0"));
        Assert.Null(Com0comDriver.DescribeBlock(new[] { 0, 52 }, "2.2.2.0")); // one running device: it loads
        Assert.Null(Com0comDriver.DescribeBlock(Array.Empty<int>(), null));
    }

    [Fact]
    public void ParsesPairsWithVisibleAndHiddenEnds()
    {
        const string output = """
                   CNCA0 PortName=COM10,EmuBR=yes
                   CNCB0 PortName=COM11
                   CNCA3 PortName=COM20
                   CNCB3 PortName=-
            """;

        var pairs = Com0comParser.ParseList(output);

        Assert.Equal(2, pairs.Count);
        Assert.Equal(0, pairs[0].Index);
        Assert.Equal("COM10", pairs[0].PortNameA);
        Assert.Equal("COM11", pairs[0].PortNameB);
        Assert.Equal("yes", pairs[0].ParamsA["EmuBR"]);

        Assert.Equal(3, pairs[1].Index);
        Assert.Equal("COM20", pairs[1].OpenNameA);
        Assert.Null(pairs[1].PortNameB);
        Assert.Equal("CNCB3", pairs[1].OpenNameB);
    }

    [Fact]
    public void UsesRealPortNameForPortsClassNaming()
    {
        var pairs = Com0comParser.ParseList("CNCA1 PortName=COM#,RealPortName=COM7\r\nCNCB1 PortName=-\r\n");

        Assert.Equal("COM7", Assert.Single(pairs).PortNameA);
    }

    [Fact]
    public void IgnoresUnrelatedLines()
    {
        var pairs = Com0comParser.ParseList("Usage: setupc ...\nRestarted CNCA0\n");

        Assert.Empty(pairs);
    }

    [Fact]
    public void RegistryPairs_HiddenEndWithoutStoredSettingsIsStillListed()
    {
        // As com0com 2.2.2.0 leaves it: only the visible end of pair 1 has settings, pair 0 has none at all.
        var settings = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase)
        {
            ["CNCA1"] = new(StringComparer.OrdinalIgnoreCase) { ["PortName"] = "COM1" },
        };

        var pairs = Com0comDriver.BuildPairs(settings, new[] { 0, 1 });

        Assert.Equal(new[] { 0, 1 }, pairs.Select(p => p.Index));
        Assert.Null(pairs[0].PortNameA);
        Assert.Equal("COM1", pairs[1].PortNameA);
        Assert.Null(pairs[1].PortNameB);
        Assert.Equal("CNCB1", pairs[1].OpenNameB);
    }

    [Fact]
    public void RegistryPairs_SettingsOfRemovedPairsAreIgnored()
    {
        var settings = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase)
        {
            ["CNCA1"] = new(StringComparer.OrdinalIgnoreCase) { ["PortName"] = "COM1" },
            ["CNCA3"] = new(StringComparer.OrdinalIgnoreCase) { ["PortName"] = "COM7" },
        };

        var pair = Assert.Single(Com0comDriver.BuildPairs(settings, new[] { 3 }));

        Assert.Equal("COM7", pair.PortNameA);
    }

    [Fact]
    public void RemovingAPair_AlsoDeletesItsStoredSettings()
    {
        var script = string.Join("\n", Com0comDriver.RemoveCommands(@"C:\com0com\setupc.exe", new[] { 2 }));

        Assert.Contains("\"C:\\com0com\\setupc.exe\" --silent remove 2", script);
        Assert.Contains(@"delete ""HKLM\SYSTEM\CurrentControlSet\Services\com0com\Parameters\CNCA2"" /f", script);
        Assert.Contains(@"\Parameters\CNCB2"" /f", script);
    }
}

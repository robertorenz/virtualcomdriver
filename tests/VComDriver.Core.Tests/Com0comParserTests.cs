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
}

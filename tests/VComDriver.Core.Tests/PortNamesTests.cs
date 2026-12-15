using VComDriver.Core.Util;

namespace VComDriver.Core.Tests;

public class PortNamesTests
{
    [Theory]
    [InlineData("com10", "COM10")]
    [InlineData(" COM3 ", "COM3")]
    [InlineData("12", "COM12")]
    [InlineData("COM255", "COM255")]
    public void NormalizesValidNames(string input, string expected)
    {
        Assert.True(PortNames.TryNormalize(input, out var name));
        Assert.Equal(expected, name);
    }

    [Theory]
    [InlineData("")]
    [InlineData("COM0")]
    [InlineData("COM256")]
    [InlineData("LPT1")]
    [InlineData("CNCB0")]
    [InlineData(null)]
    public void RejectsInvalidNames(string? input)
    {
        Assert.False(PortNames.TryNormalize(input, out _));
    }

    [Fact]
    public void SuggestsLowestFreeNames()
    {
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "COM10", "COM12" };

        Assert.Equal(new[] { "COM11", "COM13", "COM14" }, PortNames.SuggestFree(used, 3));
    }

    [Fact]
    public void ParsesCommaAndSpaceSeparatedLists()
    {
        Assert.Equal(new[] { "COM20", "COM21", "com22" }, PortNames.ParseList("COM20, COM21;com22"));
    }
}

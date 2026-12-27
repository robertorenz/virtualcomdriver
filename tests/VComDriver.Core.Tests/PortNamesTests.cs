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
    public void ReadsReservedNamesFromComDatabase()
    {
        // COM2-COM6 and COM10, as found on a PC where setupc warned about COM10.
        var reserved = PortNames.ParseDatabase(new byte[] { 0b0011_1110, 0b0000_0010, 0, 0 });

        Assert.Equal(new[] { "COM2", "COM3", "COM4", "COM5", "COM6", "COM10" }, reserved);
        Assert.Empty(PortNames.ParseDatabase(null));
        Assert.Equal("COM11", PortNames.SuggestFree(reserved.ToHashSet(), 1).Single());
    }

    [Theory]
    [InlineData(0, PortAvailability.Available)]
    [InlineData(5, PortAvailability.Busy)]
    [InlineData(2, PortAvailability.NotWorking)]
    [InlineData(31, PortAvailability.NotWorking)]
    public void MapsOpenResultToAvailability(int error, PortAvailability expected) =>
        Assert.Equal(expected, PortProbe.Describe(error).State);

    [Fact]
    public void ParsesCommaAndSpaceSeparatedLists()
    {
        Assert.Equal(new[] { "COM20", "COM21", "com22" }, PortNames.ParseList("COM20, COM21;com22"));
    }
}

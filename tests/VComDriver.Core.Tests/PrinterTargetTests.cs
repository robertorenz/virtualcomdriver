using VComDriver.Core.Model;
using VComDriver.Core.Printing;

namespace VComDriver.Core.Tests;

public class PrinterTargetTests
{
    [Fact]
    public void AppendsFeedAndPartialCut()
    {
        var result = EscPos.AppendFeedAndCut(new byte[] { (byte)'A', 0x0A }, 4);

        Assert.Equal(new byte[] { (byte)'A', 0x0A, 0x1B, (byte)'d', 4, 0x1D, (byte)'V', 1 }, result);
    }

    [Fact]
    public void TestReceiptInitialisesAndEndsWithCut()
    {
        var receipt = EscPos.TestReceipt("Test");

        Assert.Equal(new byte[] { 0x1B, (byte)'@' }, receipt[..2]);
        Assert.Equal(new byte[] { 0x1D, (byte)'V', 1 }, receipt[^3..]);
    }

    [Theory]
    [InlineData(PrintTarget.UsbPort, "COM2 → USB001 (USB direct)")]
    [InlineData(PrintTarget.SerialPort, "COM2 → COM5")]
    [InlineData(PrintTarget.WindowsPrinter, "COM2 → Receipt")]
    public void DescribesPrinterTargets(PrintTarget target, string expected)
    {
        var route = new RouteDefinition
        {
            Kind = RouteKind.Printer,
            VirtualPorts = new() { "COM2" },
            Printer = new PrinterOptions { Target = target, UsbPort = "USB001", SerialPort = "COM5", PrinterName = "Receipt" },
        };

        Assert.Equal(expected, route.Describe());
    }

    [Fact]
    public void PortDeviceLookup_UnknownPort_ReturnsNull() =>
        Assert.Null(VComDriver.Core.Util.PortDevices.FindDeviceName("COM254"));

    [Fact]
    public void UsbEnumerationRunsWithoutErrors()
    {
        var ports = UsbPrinterPorts.Enumerate();

        Assert.All(ports, p => Assert.StartsWith("USB", p.PortName));
    }
}

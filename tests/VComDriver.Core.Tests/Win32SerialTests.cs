using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using VComDriver.Core.Engine;
using VComDriver.Core.Model;
using Xunit;

namespace VComDriver.Core.Tests;

public class Win32SerialTests
{
    [Fact]
    public void HiddenEndName_IsAcceptedAndReportedAsMissing()
    {
        // SerialPort used to reject "CNCB1" outright; now it reaches CreateFile and fails only because it doesn't exist here.
        var ex = Assert.Throws<IOException>(() => Win32Serial.Open("CNCB97", new SerialSettings()));
        Assert.Contains("does not exist", ex.Message);
    }

    [Fact]
    public void TryOpen_ReturnsTheWin32Result()
    {
        Assert.Equal(0, Win32Serial.TryOpen("NUL"));
        Assert.Equal(2, Win32Serial.TryOpen("CNCB97"));
    }

    [Fact]
    public void NonSerialDevice_IsRejectedClearly()
    {
        var ex = Assert.Throws<IOException>(() => Win32Serial.Open("NUL", new SerialSettings()));
        Assert.Contains("not a serial port", ex.Message);
    }

    [Fact]
    public async Task AsyncStream_WorksOnOverlappedCharacterDevice()
    {
        // Same FileStream setup Win32Serial uses, on \\.\NUL (also a character device).
        var handle = CreateFileW(@"\\.\NUL", 0xC0000000, 0, IntPtr.Zero, 3, 0x40000000, IntPtr.Zero);
        Assert.False(handle.IsInvalid);
        await using var stream = new FileStream(handle, FileAccess.ReadWrite, 0, isAsync: true);
        await stream.WriteAsync(new byte[] { 1, 2, 3 });
        Assert.Equal(0, await stream.ReadAsync(new byte[16]));
    }

    [Fact]
    public void Endpoint_OpenFailure_SurfacesMessage()
    {
        using var endpoint = new PortEndpoint("CNCB97", "COM2", new SerialSettings());
        var ex = Assert.Throws<IOException>(endpoint.Open);
        Assert.Contains("CNCB97", ex.Message);
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(string name, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);
}

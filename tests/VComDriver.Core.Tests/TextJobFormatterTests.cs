using System.Text;
using VComDriver.Core.Printing;

namespace VComDriver.Core.Tests;

public class TextJobFormatterTests
{
    [Fact]
    public void StripsEscPSequencesAndNormalizesLineEnds()
    {
        // ESC @ (reset), ESC E (bold), ESC ! n (mode, 1 param), text, CRLF, lone CR
        var bytes = new byte[] { 0x1B, (byte)'@', 0x1B, (byte)'E', 0x1B, (byte)'!', 0x08 }
            .Concat(Encoding.ASCII.GetBytes("INVOICE\r\nTotal\r42"))
            .ToArray();

        Assert.Equal("INVOICE\nTotal\n42", TextJobFormatter.Decode(bytes, 437));
    }

    [Fact]
    public void KeepsFormFeedAndExpandsTabs()
    {
        var text = TextJobFormatter.Decode(Encoding.ASCII.GetBytes("A\tB\fC"), 1252);

        Assert.Equal("A       B\fC", text);
    }

    [Fact]
    public void DecodesOemCodePage()
    {
        // 0xC4 is the box-drawing horizontal line in code page 437.
        Assert.Equal("──", TextJobFormatter.Decode(new byte[] { 0xC4, 0xC4 }, 437));
    }

    [Fact]
    public void PaginatesOnFormFeedWrapsAndSplitsLongPages()
    {
        var pages = TextJobFormatter.Paginate("12345678\nab\fpage2\n", maxChars: 5, linesPerPage: 2);

        Assert.Equal(3, pages.Count);
        Assert.Equal(new[] { "12345", "678" }, pages[0]);
        Assert.Equal(new[] { "ab" }, pages[1]);
        Assert.Equal(new[] { "page2" }, pages[2]);
    }

    [Fact]
    public void DropsTrailingEmptyPages()
    {
        var pages = TextJobFormatter.Paginate("only\f\f", maxChars: 80, linesPerPage: 60);

        Assert.Single(pages);
    }
}

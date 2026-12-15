using System.Text;

namespace VComDriver.Core.Printing;

/// <summary>
/// Turns bytes a legacy application sent to a "serial printer" into plain text pages.
/// Common ESC/P control sequences are removed (best effort); use Raw mode when the exact
/// printer language must reach the device.
/// </summary>
public static class TextJobFormatter
{
    private const byte Esc = 0x1B;

    /// <summary>Number of parameter bytes after ESC + command, for common ESC/P commands.</summary>
    private static readonly Dictionary<byte, int> EscParams = new()
    {
        [(byte)'!'] = 1, [(byte)'-'] = 1, [(byte)'W'] = 1, [(byte)'w'] = 1, [(byte)'x'] = 1,
        [(byte)'3'] = 1, [(byte)'A'] = 1, [(byte)'J'] = 1, [(byte)'Q'] = 1, [(byte)'l'] = 1,
        [(byte)'k'] = 1, [(byte)'p'] = 1, [(byte)'r'] = 1, [(byte)'t'] = 1, [(byte)'R'] = 1,
        [(byte)'U'] = 1, [(byte)'S'] = 1, [(byte)'N'] = 1, [(byte)'a'] = 1, [(byte)'$'] = 2,
        [(byte)'\\'] = 2,
    };

    static TextJobFormatter()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
    }

    public static string Decode(ReadOnlySpan<byte> data, int codePage)
    {
        var clean = new List<byte>(data.Length);
        for (var i = 0; i < data.Length; i++)
        {
            var b = data[i];
            if (b == Esc)
            {
                if (i + 1 >= data.Length)
                {
                    break;
                }

                var command = data[++i];
                var skip = EscParams.GetValueOrDefault(command);
                if (command == (byte)'C' && i + 1 < data.Length)
                {
                    // ESC C n (lines) or ESC C NUL n (inches)
                    skip = data[i + 1] == 0 ? 2 : 1;
                }
                i += skip;
                continue;
            }

            if ((b < 0x20 && b is not (0x09 or 0x0A or 0x0C or 0x0D)) || b == 0x7F)
            {
                continue;
            }

            clean.Add(b);
        }

        var text = GetEncoding(codePage).GetString(clean.ToArray());
        text = text.Replace("\r\n", "\n").Replace('\r', '\n');
        return ExpandTabs(text, 8);
    }

    /// <summary>Splits text into pages: form feeds force a new page, long lines wrap, empty pages are dropped.</summary>
    public static List<List<string>> Paginate(string text, int maxChars, int linesPerPage)
    {
        maxChars = Math.Max(1, maxChars);
        linesPerPage = Math.Max(1, linesPerPage);
        var pages = new List<List<string>>();

        foreach (var logicalPage in text.Split('\f'))
        {
            var lines = logicalPage.Split('\n');
            var count = lines.Length;
            if (count > 0 && lines[count - 1].Length == 0)
            {
                count--;
            }

            var page = new List<string>();
            void Add(string line)
            {
                if (page.Count == linesPerPage)
                {
                    pages.Add(page);
                    page = new List<string>();
                }
                page.Add(line);
            }

            for (var i = 0; i < count; i++)
            {
                var line = lines[i].TrimEnd();
                if (line.Length == 0)
                {
                    Add("");
                    continue;
                }

                for (var offset = 0; offset < line.Length; offset += maxChars)
                {
                    Add(line.Substring(offset, Math.Min(maxChars, line.Length - offset)));
                }
            }

            if (page.Any(l => l.Length > 0))
            {
                pages.Add(page);
            }
        }

        return pages.Where(p => p.Any(l => l.Length > 0)).ToList();
    }

    private static Encoding GetEncoding(int codePage)
    {
        try
        {
            return Encoding.GetEncoding(codePage);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException)
        {
            return Encoding.Latin1;
        }
    }

    private static string ExpandTabs(string text, int width)
    {
        if (!text.Contains('\t'))
        {
            return text;
        }

        var sb = new StringBuilder(text.Length + 16);
        var column = 0;
        foreach (var c in text)
        {
            switch (c)
            {
                case '\t':
                    var spaces = width - (column % width);
                    sb.Append(' ', spaces);
                    column += spaces;
                    break;
                case '\n':
                case '\f':
                    sb.Append(c);
                    column = 0;
                    break;
                default:
                    sb.Append(c);
                    column++;
                    break;
            }
        }
        return sb.ToString();
    }
}

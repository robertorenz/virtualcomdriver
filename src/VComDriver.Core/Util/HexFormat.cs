using System.Text;

namespace VComDriver.Core.Util;

public static class HexFormat
{
    public static string ToHex(ReadOnlySpan<byte> data, int maxBytes = int.MaxValue)
    {
        var count = Math.Min(data.Length, maxBytes);
        var sb = new StringBuilder(count * 3);
        for (var i = 0; i < count; i++)
        {
            if (i > 0)
            {
                sb.Append(' ');
            }
            sb.Append(data[i].ToString("X2"));
        }
        AppendTruncation(sb, data.Length, count);
        return sb.ToString();
    }

    public static string ToAscii(ReadOnlySpan<byte> data, int maxBytes = int.MaxValue)
    {
        var count = Math.Min(data.Length, maxBytes);
        var sb = new StringBuilder(count);
        for (var i = 0; i < count; i++)
        {
            var b = data[i];
            sb.Append(b is >= 0x20 and < 0x7F ? (char)b : '.');
        }
        AppendTruncation(sb, data.Length, count);
        return sb.ToString();
    }

    private static void AppendTruncation(StringBuilder sb, int total, int shown)
    {
        if (total > shown)
        {
            sb.Append($" … (+{total - shown} bytes)");
        }
    }
}

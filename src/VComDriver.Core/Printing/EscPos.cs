namespace VComDriver.Core.Printing;

/// <summary>Small helpers for ESC/POS receipt printers (Epson TM, Posline, Star in ESC/POS mode...).</summary>
public static class EscPos
{
    /// <summary>Appends "feed n lines" (ESC d n) and "partial cut" (GS V 1).</summary>
    public static byte[] AppendFeedAndCut(byte[] job, int feedLines)
    {
        var lines = (byte)Math.Clamp(feedLines, 0, 255);
        var tail = new byte[] { 0x1B, (byte)'d', lines, 0x1D, (byte)'V', 0x01 };
        var result = new byte[job.Length + tail.Length];
        job.CopyTo(result, 0);
        tail.CopyTo(result, job.Length);
        return result;
    }

    /// <summary>A short test receipt: initialise, text, feed and cut.</summary>
    public static byte[] TestReceipt(string title)
    {
        var text = $"{title}\n{DateTime.Now:yyyy-MM-dd HH:mm:ss}\n\nIf you can read this, the\nvirtual port reaches the printer.\n";
        var body = new List<byte> { 0x1B, (byte)'@' }; // ESC @ initialise
        body.AddRange(System.Text.Encoding.ASCII.GetBytes(text));
        return AppendFeedAndCut(body.ToArray(), 4);
    }
}

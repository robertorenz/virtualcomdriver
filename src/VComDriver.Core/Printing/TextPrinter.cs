using System.Drawing;
using System.Drawing.Printing;
using VComDriver.Core.Model;

namespace VComDriver.Core.Printing;

/// <summary>Renders plain text on any Windows printer with a fixed-pitch font.</summary>
public static class TextPrinter
{
    /// <returns>The number of pages printed.</returns>
    public static int Print(string printerName, string documentName, string text, PrinterOptions options)
    {
        using var font = new Font(options.FontName, Math.Max(4f, options.FontSize), GraphicsUnit.Point);
        using var document = new PrintDocument
        {
            DocumentName = documentName,
            PrintController = new StandardPrintController(), // no "Printing..." window
        };

        document.PrinterSettings.PrinterName = printerName;
        if (!document.PrinterSettings.IsValid)
        {
            throw new InvalidOperationException($"The printer \"{printerName}\" is not available.");
        }

        var margin = Math.Clamp(options.MarginHundredthsInch, 0, 300);
        document.DefaultPageSettings.Landscape = options.Landscape;
        document.DefaultPageSettings.Margins = new Margins(margin, margin, margin, margin);

        List<List<string>>? pages = null;
        var pageIndex = 0;

        document.PrintPage += (_, e) =>
        {
            var g = e.Graphics!;
            var bounds = e.MarginBounds;
            var lineHeight = font.GetHeight(g);

            if (pages is null)
            {
                var charWidth = g.MeasureString(new string('M', 20), font, PointF.Empty, StringFormat.GenericTypographic).Width / 20f;
                pages = TextJobFormatter.Paginate(text, (int)(bounds.Width / charWidth), (int)(bounds.Height / lineHeight));
                if (pages.Count == 0)
                {
                    e.HasMorePages = false;
                    return;
                }
            }

            var y = (float)bounds.Top;
            foreach (var line in pages[pageIndex])
            {
                g.DrawString(line, font, Brushes.Black, bounds.Left, y, StringFormat.GenericTypographic);
                y += lineHeight;
            }

            pageIndex++;
            e.HasMorePages = pageIndex < pages.Count;
        };

        document.Print();
        return pages?.Count ?? 0;
    }
}

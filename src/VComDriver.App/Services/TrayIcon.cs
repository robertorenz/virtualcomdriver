using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using System.Windows.Interop;

namespace VComDriver.App.Services;

/// <summary>Notification-area icon so routes keep running while the window is closed.</summary>
public sealed class TrayIcon : IDisposable
{
    private readonly NotifyIcon _icon;
    private bool _hintShown;

    public TrayIcon(Action open, Action exit)
    {
        var menu = new ContextMenuStrip();
        menu.Items.Add("Open Virtual COM Manager", null, (_, _) => open());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Exit", null, (_, _) => exit());

        _icon = new NotifyIcon
        {
            Text = "Virtual COM Manager",
            Icon = AppIcon.Create(32),
            ContextMenuStrip = menu,
            Visible = true,
        };
        _icon.DoubleClick += (_, _) => open();
    }

    public void ShowRunningHint()
    {
        if (_hintShown)
        {
            return;
        }
        _hintShown = true;
        _icon.ShowBalloonTip(3000, "Still running",
            "Virtual ports and routes keep working in the background. Right-click this icon to exit.", ToolTipIcon.Info);
    }

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Dispose();
    }
}

/// <summary>Draws the app icon (a blue tile with a DB-9 connector) so no binary assets are needed.</summary>
public static class AppIcon
{
    public static Icon Create(int size)
    {
        using var bitmap = new Bitmap(size, size);
        using (var g = Graphics.FromImage(bitmap))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);

            float s = size;
            using (var tile = RoundedRect(new RectangleF(0.5f, 0.5f, s - 1, s - 1), s * 0.22f))
            using (var blue = new SolidBrush(Color.FromArgb(0x25, 0x63, 0xEB)))
            {
                g.FillPath(blue, tile);
            }

            var connector = new[]
            {
                new PointF(s * 0.16f, s * 0.32f), new PointF(s * 0.84f, s * 0.32f),
                new PointF(s * 0.74f, s * 0.70f), new PointF(s * 0.26f, s * 0.70f),
            };
            g.FillPolygon(Brushes.White, connector);

            using var pin = new SolidBrush(Color.FromArgb(0x1E, 0x3A, 0x8A));
            var d = Math.Max(1.5f, s * 0.075f);
            for (var i = 0; i < 5; i++)
            {
                g.FillEllipse(pin, s * (0.27f + i * 0.115f) - d / 2, s * 0.43f - d / 2, d, d);
            }
            for (var i = 0; i < 4; i++)
            {
                g.FillEllipse(pin, s * (0.325f + i * 0.115f) - d / 2, s * 0.58f - d / 2, d, d);
            }
        }

        var handle = bitmap.GetHicon();
        try
        {
            return (Icon)Icon.FromHandle(handle).Clone();
        }
        finally
        {
            DestroyIcon(handle);
        }
    }

    public static System.Windows.Media.ImageSource CreateImageSource(int size)
    {
        using var icon = Create(size);
        var source = Imaging.CreateBitmapSourceFromHIcon(icon.Handle, System.Windows.Int32Rect.Empty,
            System.Windows.Media.Imaging.BitmapSizeOptions.FromEmptyOptions());
        source.Freeze();
        return source;
    }

    private static GraphicsPath RoundedRect(RectangleF r, float radius)
    {
        var path = new GraphicsPath();
        var d = radius * 2;
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(IntPtr handle);
}

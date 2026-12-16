using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Sticky.Services;

public static class AppIconHelper
{
    public static Icon CreateTrayIcon()
    {
        using var bmp = RenderStickyBitmap(32);
        IntPtr hIcon = bmp.GetHicon();
        try
        {
            using var temp = Icon.FromHandle(hIcon);
            return (Icon)temp.Clone();
        }
        finally
        {
            DestroyIcon(hIcon);
        }
    }

    public static ImageSource CreateWindowIcon()
    {
        using var bmp = RenderStickyBitmap(32);
        IntPtr hIcon = bmp.GetHicon();
        try
        {
            return Imaging.CreateBitmapSourceFromHIcon(
                hIcon,
                Int32Rect.Empty,
                BitmapSizeOptions.FromEmptyOptions());
        }
        finally
        {
            DestroyIcon(hIcon);
        }
    }

    private static Bitmap RenderStickyBitmap(int size)
    {
        var bmp = new Bitmap(size, size, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(System.Drawing.Color.Transparent);

        int pad = 2;
        int w = size - pad * 2;
        int h = size - pad * 2;
        int fold = Math.Max(6, size / 4);

        using var notePath = new GraphicsPath();
        notePath.AddLine(pad, pad, pad + w, pad);
        notePath.AddLine(pad + w, pad, pad + w, pad + h - fold);
        notePath.AddLine(pad + w, pad + h - fold, pad + w - fold, pad + h);
        notePath.AddLine(pad + w - fold, pad + h, pad, pad + h);
        notePath.CloseFigure();

        using var fillBrush = new SolidBrush(System.Drawing.Color.FromArgb(255, 248, 232, 140));
        using var headerBrush = new SolidBrush(System.Drawing.Color.FromArgb(255, 236, 214, 108));
        using var borderPen = new System.Drawing.Pen(System.Drawing.Color.FromArgb(255, 188, 166, 76), 1.5f);

        g.FillPath(fillBrush, notePath);
        g.FillRectangle(headerBrush, pad, pad, w, Math.Max(5, size / 5));
        g.DrawPath(borderPen, notePath);

        // Folded corner triangle
        var foldPoints = new[]
        {
            new System.Drawing.Point(pad + w - fold, pad + h),
            new System.Drawing.Point(pad + w - fold, pad + h - fold),
            new System.Drawing.Point(pad + w, pad + h - fold)
        };
        using var foldBrush = new SolidBrush(System.Drawing.Color.FromArgb(255, 224, 200, 92));
        g.FillPolygon(foldBrush, foldPoints);
        g.DrawPolygon(borderPen, foldPoints);

        // Subtle text lines
        using var linePen = new System.Drawing.Pen(System.Drawing.Color.FromArgb(180, 90, 80, 40), 1.5f);
        int lineStart = pad + 5;
        int lineEnd = pad + w - 5;
        int y1 = pad + Math.Max(9, size / 3);
        int y2 = y1 + 5;
        if (y2 < pad + h - 4)
        {
            g.DrawLine(linePen, lineStart, y1, lineEnd, y1);
            g.DrawLine(linePen, lineStart, y2, lineEnd - 4, y2);
        }

        return bmp;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(IntPtr hIcon);
}

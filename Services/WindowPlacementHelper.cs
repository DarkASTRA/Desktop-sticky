using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Forms;
using Rectangle = System.Drawing.Rectangle;
using Size = System.Windows.Size;

namespace Sticky.Services;

public static class WindowPlacementHelper
{
    private static readonly Rectangle Fallback = new(0, 0, 1280, 720);

    public static NotePlacement Fit(NotePlacement? saved, Func<double, double, Size> measure,
        IReadOnlyCollection<NotePlacement>? occupied = null)
    {
        var area = ChooseWorkArea(saved);
        var (scaleX, scaleY) = GetMonitorScale(area);
        var size = measure(
            Math.Min(480, Math.Max(1, area.Width / scaleX * 0.65)),
            Math.Min(530, Math.Max(1, area.Height / scaleY * 0.75)));
        int width = (int)Math.Ceiling(size.Width * scaleX);
        int height = (int)Math.Ceiling(size.Height * scaleY);
        int margin = (int)Math.Ceiling(16 * scaleX);
        if (saved is not null)
        {
            double clampedLeft = Math.Round(Math.Clamp(saved.Left, area.Left, Math.Max(area.Left, area.Right - width)));
            double clampedTop = Math.Round(Math.Clamp(saved.Top, area.Top, Math.Max(area.Top, area.Bottom - height)));
            var candidate = new Rect(clampedLeft, clampedTop, width, height);
            if (occupied is { Count: > 0 } && occupied.Any(note => candidate.IntersectsWith(ToRect(note))))
            {
                if (TryFindNonOverlappingNear(area, clampedLeft, clampedTop, width, height, margin, occupied, out var nudged))
                {
                    return nudged;
                }
            }

            return new NotePlacement(clampedLeft, clampedTop, width, height);
        }

        int right = Math.Max(area.Left, area.Right - margin - width);
        int top = Math.Min(area.Bottom - height, area.Top + margin);
        if (occupied is not null)
        {
            for (int x = right; x >= area.Left; x -= width + margin)
            {
                for (int y = top; y + height <= area.Bottom; y += height + margin)
                {
                    var candidate = new Rect(x, y, width, height);
                    if (!occupied.Any(note => candidate.IntersectsWith(ToRect(note))))
                    {
                        return new NotePlacement(x, y, width, height);
                    }
                }
            }

            // Cascade when there is no clear space on the primary work area.
            int offset = margin * (occupied.Count % 7);
            return new NotePlacement(Math.Max(area.Left, right - offset),
                Math.Min(area.Bottom - height, top + offset), width, height);
        }

        return new NotePlacement(right, top, width, height);
    }

    public static Rect ToApproximateDipRect(NotePlacement pixelPlacement)
    {
        var (scaleX, scaleY) = GetMonitorScale(ChooseWorkArea(pixelPlacement));
        return new Rect(pixelPlacement.Left / scaleX, pixelPlacement.Top / scaleY,
            pixelPlacement.Width / scaleX, pixelPlacement.Height / scaleY);
    }

    private static Rectangle ChooseWorkArea(NotePlacement? saved)
    {
        if (saved is null)
        {
            return Screen.PrimaryScreen?.WorkingArea ?? Fallback;
        }

        var rect = ToRect(saved);
        return Screen.AllScreens.Select(screen => screen.WorkingArea)
            .OrderByDescending(area =>
            {
                var intersection = Rect.Intersect(rect, new Rect(area.X, area.Y, area.Width, area.Height));
                return intersection.IsEmpty ? 0 : intersection.Width * intersection.Height;
            })
            .ThenBy(area => DistanceToWorkArea(rect, area))
            .FirstOrDefault(Fallback);
    }

    private static bool TryFindNonOverlappingNear(
        Rectangle area,
        double originLeft,
        double originTop,
        int width,
        int height,
        int margin,
        IReadOnlyCollection<NotePlacement> occupied,
        out NotePlacement placement)
    {
        int maxLeft = Math.Max(area.Left, area.Right - width);
        int maxTop = Math.Max(area.Top, area.Bottom - height);
        int step = Math.Max(16, margin);

        var candidates = new List<(double X, double Y, double Dist)>();
        for (int y = area.Top; y <= maxTop; y += step)
        {
            for (int x = area.Left; x <= maxLeft; x += step)
            {
                var rect = new Rect(x, y, width, height);
                if (!occupied.Any(note => rect.IntersectsWith(ToRect(note))))
                {
                    double dx = x - originLeft;
                    double dy = y - originTop;
                    candidates.Add((x, y, dx * dx + dy * dy));
                }
            }
        }

        if (candidates.Count > 0)
        {
            var best = candidates.OrderBy(c => c.Dist).First();
            placement = new NotePlacement(best.X, best.Y, width, height);
            return true;
        }

        placement = default!;
        return false;
    }

    private static Rect ToRect(NotePlacement note) => new(note.Left, note.Top, note.Width, note.Height);

    private static double DistanceToWorkArea(Rect note, Rectangle area)
    {
        double centerX = note.X + note.Width / 2;
        double centerY = note.Y + note.Height / 2;
        double dx = centerX - Math.Clamp(centerX, area.Left, area.Right);
        double dy = centerY - Math.Clamp(centerY, area.Top, area.Bottom);
        return dx * dx + dy * dy;
    }

    private static (double X, double Y) GetMonitorScale(Rectangle area)
    {
        var rect = new RectPixels { Left = area.Left, Top = area.Top, Right = area.Right, Bottom = area.Bottom };
        IntPtr monitor = MonitorFromRect(ref rect, 2);
        if (monitor != IntPtr.Zero && GetDpiForMonitor(monitor, 0, out uint x, out uint y) == 0 && x > 0 && y > 0)
        {
            return (x / 96.0, y / 96.0);
        }

        double scale = Math.Max(96u, GetDpiForSystem()) / 96.0;
        return (scale, scale);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RectPixels
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromRect(ref RectPixels rect, uint flags);

    [DllImport("shcore.dll")]
    private static extern int GetDpiForMonitor(IntPtr monitor, int type, out uint x, out uint y);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForSystem();
}

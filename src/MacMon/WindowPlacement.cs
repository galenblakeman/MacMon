using Avalonia;
using System.Text.Json.Serialization;

namespace MacMon;

public sealed record SavedWindowPosition(int X, int Y)
{
    [JsonIgnore] public bool Valid => X is >= -1_000_000 and <= 1_000_000 && Y is >= -1_000_000 and <= 1_000_000;
    [JsonIgnore] public PixelPoint Point => new(X, Y);
}
public sealed record DisplayArea(PixelRect WorkArea, double Scale, bool Primary);
public sealed record RecoveredPlacement(PixelPoint Position, Size ClientSize);

/// <summary>Physical saved anchors, per-display DIP sizing, and reachable title bars after display changes.</summary>
public static class WindowPlacement
{
    public static RecoveredPlacement? Recover(SavedWindowPosition? saved, Size requested,
        IReadOnlyList<DisplayArea> displays, bool compact, double detailHeight = 0)
    {
        var available = displays.Where(ValidDisplay).Take(64).ToArray();
        if (available.Length == 0) return null;
        var (width, height, minimumHeight) = RequestedSize(requested, compact, detailHeight);
        var target = TargetDisplay(saved, available, width, height);
        var work = target.WorkArea;
        width = Math.Min(width, Math.Max(compact ? 720 : 800, work.Width / target.Scale - 40));
        height = Math.Min(height, Math.Max(minimumHeight, work.Height / target.Scale - 60));
        var pixelsWide = (int)Math.Ceiling(width * target.Scale);
        var pixelsHigh = (int)Math.Ceiling((height + 30) * target.Scale);
        var x = saved is { Valid: true } ? saved.X : work.X + Math.Max(0, work.Width - pixelsWide) / 2;
        var y = saved is { Valid: true } ? saved.Y : work.Y + Math.Max(0, work.Height - pixelsHigh) / 2;
        // On a work area smaller than the app minimum, keep the top-left title-bar controls reachable.
        return new(new(Math.Clamp(x, work.X, Math.Max(work.X, work.Right - pixelsWide)),
            Math.Clamp(y, work.Y, Math.Max(work.Y, work.Bottom - pixelsHigh))), new(width, height));
    }
    private static long Overlap(DisplayArea display, PixelPoint point, double width, double height)
    {
        var work = display.WorkArea;
        var right = point.X + (int)Math.Ceiling(width * display.Scale);
        var bottom = point.Y + (int)Math.Ceiling((height + 30) * display.Scale);
        return (long)Math.Max(0, Math.Min(right, work.Right) - Math.Max(point.X, work.X)) *
            Math.Max(0, Math.Min(bottom, work.Bottom) - Math.Max(point.Y, work.Y));
    }

    private static bool ValidDisplay(DisplayArea display) =>
        double.IsFinite(display.Scale) && display.Scale is >= .25 and <= 8 &&
        display.WorkArea.Width is > 0 and <= 100_000 && display.WorkArea.Height is > 0 and <= 100_000 &&
        display.WorkArea.X is >= -1_000_000 and <= 1_000_000 && display.WorkArea.Y is >= -1_000_000 and <= 1_000_000;

    private static (double Width, double Height, double MinimumHeight) RequestedSize(Size requested, bool compact, double detailHeight)
    {
        var width = double.IsFinite(requested.Width) ? Math.Clamp(requested.Width, compact ? 720 : 800, 2400) : 1000;
        var extra = double.IsFinite(detailHeight) ? Math.Clamp(detailHeight, 0, GaugeDetailsStrip.ExpandedHeight) : 0;
        var minimumHeight = (compact ? WindowViewState.CompactHeight : 760) + extra;
        var height = compact ? minimumHeight : double.IsFinite(requested.Height) ? Math.Clamp(requested.Height, minimumHeight, 1800) : 900;
        return (width, height, minimumHeight);
    }

    private static DisplayArea TargetDisplay(SavedWindowPosition? saved, DisplayArea[] available, double width, double height)
    {
        var target = saved is { Valid: true } ? available.FirstOrDefault(display => display.WorkArea.Contains(saved.Point)) : null;
        // Retain a partly visible window's screen, but never project a disconnected screen's scale onto the replacement.
        if (target is null && saved is { Valid: true })
            target = available.Select(display => (Display: display, Area: Overlap(display, saved.Point, width, height)))
                .Where(value => value.Area > 0).OrderByDescending(value => value.Area).Select(value => value.Display).FirstOrDefault();
        return target ?? available.FirstOrDefault(display => display.Primary) ?? available[0];
    }
}

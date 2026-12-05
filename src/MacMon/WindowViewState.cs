using Avalonia;

namespace MacMon;

/// <summary>Compact dimensions never replace the saved full-window dimensions.</summary>
public sealed class WindowViewState
{
    public const double CompactHeight = 186 + GaugeDetailsStrip.DividerHeight;
    public const double CompactMinimumWidth = 720;
    public static double FullMinimumHeight(bool chartCollapsed, bool activityCollapsed, double details = 0) =>
        (chartCollapsed ? activityCollapsed ? 280 : 520 : activityCollapsed ? 500 : 760) + details;
    public bool CompactMode { get; private set; }
    public Size FullSize { get; private set; }
    public SavedWindowPosition? FullPosition { get; private set; }
    public SavedWindowPosition? CompactPosition { get; private set; }
    public SavedWindowPosition? CurrentPosition => CompactMode ? CompactPosition : FullPosition;
    public double CompactWidth { get; private set; }
    public WindowViewState(MacPreferences preferences)
    {
        var normalized = preferences.Normalized(preferences.BootId);
        CompactMode = normalized.CompactMode;
        FullSize = new(normalized.Width, normalized.Height);
        CompactWidth = normalized.CompactWidth;
        FullPosition = normalized.FullPosition; CompactPosition = normalized.CompactPosition;
    }
    public void SetMode(bool compact) => CompactMode = compact;
    public void ObserveSize(Size size, bool normal)
    {
        if (!normal || !double.IsFinite(size.Width) || !double.IsFinite(size.Height)) return;
        if (CompactMode) CompactWidth = Math.Clamp(size.Width, CompactMinimumWidth, 2400);
        else FullSize = new(Math.Clamp(size.Width, 800, 2400), Math.Clamp(size.Height, 280, 1800));
    }
    public void ObservePosition(PixelPoint position, bool normal)
    {
        var saved = new SavedWindowPosition(position.X, position.Y);
        if (!normal || !saved.Valid) return;
        if (CompactMode) CompactPosition = saved; else FullPosition = saved;
    }
    public MacPreferences ApplyTo(MacPreferences current) => current with
    { FullPosition = FullPosition, CompactPosition = CompactPosition, CompactMode = CompactMode, CompactWidth = CompactWidth, Width = FullSize.Width, Height = FullSize.Height };
}

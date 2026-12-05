namespace MacMon;

/// <summary>Display choices belong to a chart, independently of retained sampling history.</summary>
public sealed record ChartConfiguration
{
    public ResourceChartMode Mode { get; init; }
    public int VisibleMetrics { get; init; } = 63;
    public int HistoryRange { get; init; } = 2;
    public int FocusMetric { get; init; }
    public bool ControlsCollapsed { get; init; } = true;
    public ChartConfiguration Normalized() => this with
    {
        VisibleMetrics = (VisibleMetrics & 63) | (Mode == ResourceChartMode.Focus ? 1 << Math.Clamp(FocusMetric, 0, 5) : 0),
        HistoryRange = Math.Clamp(HistoryRange, 0, 3),
        FocusMetric = Mode == ResourceChartMode.Focus ? Math.Clamp(FocusMetric, 0, 5) : 0
    };
}

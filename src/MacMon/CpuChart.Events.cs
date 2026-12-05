using Avalonia;
using Avalonia.Media;
using MonCore.Monitoring;

namespace MacMon;

public sealed partial class CpuChart
{
    internal IReadOnlyList<IncidentEventMapping> HistoryEvents { get; set; } = [];
    internal IncidentEvent? SelectedHistoryEvent { get; set; }
    internal IReadOnlySet<IncidentEvent> HighlightedHistoryEvents { get; set; } = new HashSet<IncidentEvent>();
    internal bool IsHistoryEventHighlighted(IncidentEvent item) => item == SelectedHistoryEvent || HighlightedHistoryEvents.Contains(item);
    internal event Action<IncidentEventMapping>? HistoryEventSelected;
    internal bool ShowHistoryProbeTimeouts { get; set; }
    internal IEnumerable<MonitorSample> HistoryProbeTimeouts => ShowHistoryProbeTimeouts
        ? _visible.Where(sample => !sample.IsGap && sample.Resources.NetworkProbe?.Outcome == NetworkProbeOutcome.Timeout) : [];
    private void DrawHistoryProbeTimeouts(DrawingContext context, Rect plot)
    {
        // Bound marks to visible pixel columns without discarding the original observations for navigation.
        foreach (var column in HistoryProbeTimeouts.Select(sample => (int)Math.Floor(X(sample.MonotonicTimestamp, plot))).Distinct())
            if (column >= plot.X && column <= plot.Right)
                context.DrawRectangle(NetworkBrush, null, new Rect(column, plot.Y + 29, 2, 5));
    }
    private double HistoryEventX(IncidentEventMapping item, Rect plot) => plot.Right -
        (ProcessRanking.Moment(_samples[^1]) - item.Moment) / RangeSeconds * plot.Width;
    private IEnumerable<IncidentEventMapping> VisibleHistoryEvents(Rect plot) => _samples.Count == 0 || HistoryEvents.Count == 0 ? [] :
        HistoryEvents.Where(item => HistoryEventX(item, plot) >= plot.X && HistoryEventX(item, plot) <= plot.Right);
    private void DrawHistoryEvents(DrawingContext context, Rect plot)
    {
        if (HistoryEvents.Count == 0 || _samples.Count == 0) return;
        foreach (var item in VisibleHistoryEvents(plot))
        {
            var x = HistoryEventX(item, plot); var y = plot.Y + 18;
            var fill = item.Event.Level == IncidentEventLevel.Error ? StorageBrush : item.Event.Level == IncidentEventLevel.Warning ? SecondDiskBrush : NetworkBrush;
            var highlighted = IsHistoryEventHighlighted(item.Event);
            var pen = new Pen(highlighted ? MarkerBrush : PlotBrush, highlighted ? 2 : 1);
            if (item.Event.Level == IncidentEventLevel.Information) context.DrawRectangle(fill, pen, new(x - 4, y - 4, 8, 8));
            else
            {
                var geometry = new StreamGeometry();
                using (var shape = geometry.Open())
                {
                    shape.BeginFigure(new(x, y - 5), true); shape.LineTo(new(x + 5, y + 3));
                    if (item.Event.Level == IncidentEventLevel.Error) shape.LineTo(new(x, y + 6));
                    shape.LineTo(new(x - 5, y + 3)); shape.EndFigure(true);
                }
                context.DrawGeometry(fill, pen, geometry);
            }
        }
    }
}

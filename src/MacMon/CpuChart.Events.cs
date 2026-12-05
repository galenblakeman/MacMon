using Avalonia;
using Avalonia.Media;
using MonCore.Monitoring;

namespace MacMon;

public sealed partial class CpuChart
{
    internal IReadOnlyList<IncidentEventMapping> HistoryEvents { get; set; } = [];
    internal IncidentEvent? SelectedHistoryEvent { get; set; }
    internal event Action<IncidentEventMapping>? HistoryEventSelected;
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
            var pen = new Pen(item.Event == SelectedHistoryEvent ? MarkerBrush : PlotBrush, item.Event == SelectedHistoryEvent ? 2 : 1);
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

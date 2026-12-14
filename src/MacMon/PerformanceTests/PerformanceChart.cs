using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace MacMon.PerformanceTests;

public sealed class PerformanceChart : Control
{
    internal IReadOnlyList<PerformanceUpdate> Updates { get; set; } = [];
    internal string Unit { get; set; } = "";
    internal bool PassAxis { get; set; }
    public PerformanceChart()
    {
        ResourcesChanged += (_, _) => InvalidateVisual();
        PointerMoved += (_, e) =>
        {
            if (Updates.Count == 0) return;
            var x = e.GetPosition(this).X;
            var maximum = Updates.Max(u => PassAxis ? u.Pass : u.Seconds);
            var minimum = PassAxis ? 1 : 0;
            maximum = Math.Max(minimum + 1, maximum);
            var at = minimum + Math.Clamp((x - 62) / Math.Max(1, Bounds.Width - 80), 0, 1) * (maximum - minimum);
            var selected = Updates.Where(u => u.Readings.Any(r => r.Unit == Unit)).MinBy(u => Math.Abs((PassAxis ? u.Pass : u.Seconds) - at));
            if (selected is not null) ToolTip.SetTip(this, UiText.Get(selected.Phase) + " · " +
                (PassAxis ? UiText.Format("Pass {0}", selected.Pass) : $"{selected.Seconds:F2} s") + "\n" +
                string.Join("\n", selected.Readings.Where(r => r.Unit == Unit).Select(r => $"{UiText.Get(r.Name)}: {r.Value:G4} {r.Unit}")));
        };
    }
    internal IBrush SeriesBrush(string name)
    {
        var key = name.StartsWith("CPU", StringComparison.Ordinal) ? "CpuText" : name.StartsWith("GPU", StringComparison.Ordinal) ? "GpuText" :
            name is "Read" or "Download" ? "MemoryText" : name is "Write" or "Upload" ? "StorageText" : "NetworkText";
        return this.TryFindResource(key, out var value) && value is IBrush brush ? brush : Brushes.Gray;
    }
    public override void Render(DrawingContext context)
    {
        base.Render(context);
        var foreground = this.TryFindResource("MacTextBrush", out var resource) && resource is IBrush brush ? brush : Brushes.Gray;
        var grid = this.TryFindResource("MacGridBrush", out var line) && line is IBrush gridBrush ? gridBrush : Brushes.Gray;
        var width = Bounds.Width; var height = Bounds.Height;
        if (width < 100 || height < 80) return;
        var points = Updates.SelectMany(u => u.Readings.Where(r => r.Unit == Unit && double.IsFinite(r.Value))
            .Select(r => (Seconds: PassAxis ? u.Pass : u.Seconds, Reading: r))).ToArray();
        if (points.Length == 0)
        {
            Draw(UiText.Get("Start a test to see measurements."), new(4, height / 2)); return;
        }
        var minX = PassAxis ? 1 : 0;
        var maxX = Math.Max(minX + 1, points.Max(p => p.Seconds));
        var maxY = Unit == "%" ? 100 : Math.Max(.001, points.Max(p => p.Reading.Value) * 1.05);
        var area = new Rect(62, 20, Math.Max(1, width - 80), height - 62);
        for (var i = 0; i <= 4; i++)
        {
            var y = area.Bottom - area.Height * i / 4;
            context.DrawLine(new Pen(grid, 1), new(area.Left, y), new(area.Right, y));
            Draw((maxY * i / 4).ToString("G3"), new(0, y - 7));
        }
        Draw(Unit, new(area.Left, 0));
        Draw(PassAxis ? UiText.Format("Pass {0}", 1) : "0 s", new(area.Left, area.Bottom + 7));
        Draw(PassAxis ? UiText.Format("Pass {0}", (int)maxX) : $"{maxX:F1} s", new(Math.Max(area.Left, area.Right - 65), area.Bottom + 7));
        var index = 0;
        foreach (var series in points.GroupBy(p => p.Reading.Name))
        {
            var ink = SeriesBrush(series.Key);
            var geometry = new StreamGeometry();
            using (var path = geometry.Open())
            {
                var first = true;
                foreach (var point in series)
                {
                    var position = new Point(area.Left + (point.Seconds - minX) / (maxX - minX) * area.Width, area.Bottom - point.Reading.Value / maxY * area.Height);
                    if (first) { path.BeginFigure(position, false); first = false; } else path.LineTo(position);
                }
            }
            context.DrawGeometry(null, new Pen(ink, 2, index % 2 == 0 ? null : DashStyle.Dash), geometry);
            foreach (var point in series)
                context.DrawEllipse(ink, null, new Point(area.Left + (point.Seconds - minX) / (maxX - minX) * area.Width,
                    area.Bottom - point.Reading.Value / maxY * area.Height), 2, 2);
            index++;
        }
        void Draw(string text, Point origin) => context.DrawText(new FormattedText(text, System.Globalization.CultureInfo.CurrentCulture,
            FlowDirection.LeftToRight, new Typeface("Default"), 12, foreground), origin);
    }
}

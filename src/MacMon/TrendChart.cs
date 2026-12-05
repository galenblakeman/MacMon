using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using MonCore.Monitoring;

namespace MacMon;

/// <summary>Minute averages with peak whiskers; never bridges absent, partial or changed-source minutes.</summary>
public sealed class TrendChart : Control
{
    private ResourceTrendBucket[] _buckets = [];
    private ResourceTrendMetric _metric;
    private DateTimeOffset _start, _end;
    private double _scale = 1;
    private bool _fahrenheit;
    internal ResourceTrendBucket? Selection { get; private set; }
    internal event Action<ResourceTrendBucket?>? SelectionChanged;
    internal void Select(int index)
    {
        Selection = index >= 0 && index < _buckets.Length ? _buckets[index] : null;
        InvalidateVisual(); SelectionChanged?.Invoke(Selection);
    }
    internal void Move(int offset) => Select(_buckets.Length == 0 ? -1 :
        Selection is null ? (offset < 0 ? _buckets.Length - 1 : 0) :
        Math.Clamp(Array.IndexOf(_buckets, Selection) + offset, 0, _buckets.Length - 1));
    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed || Bounds.Width <= 0 || _end <= _start) return;
        Focus();
        var at = _start.AddTicks((long)((_end - _start).Ticks * Math.Clamp(e.GetPosition(this).X / Bounds.Width, 0, 1)));
        var index = Array.FindIndex(_buckets, bucket => at >= bucket.StartUtc && at < bucket.StartUtc.AddMinutes(1));
        // Sparse minutes can occupy less than one pixel on a seven-day chart.
        // Accept a small target around their marker without snapping across wide gaps.
        if (index < 0 && _buckets.Length > 0)
        {
            var nearest = Enumerable.Range(0, _buckets.Length).MinBy(i => Math.Abs((_buckets[i].StartUtc - at).Ticks));
            if (Math.Abs((_buckets[nearest].StartUtc - at).TotalSeconds) / (_end - _start).TotalSeconds * Bounds.Width <= 6)
                index = nearest;
        }
        Select(index);
        e.Handled = true;
    }
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        switch (e.Key)
        {
            case Key.Left: Move(-1); break;
            case Key.Right: Move(1); break;
            case Key.Home: Select(_buckets.Length == 0 ? -1 : 0); break;
            case Key.End: Select(_buckets.Length - 1); break;
            default: return;
        }
        e.Handled = true;
    }
    internal void Set(ResourceTrendBucket[] buckets, ResourceTrendMetric metric, DateTimeOffset start, DateTimeOffset end, double scale, bool fahrenheit = false)
    {
        var selected = Selection?.StartUtc;
        _buckets = buckets; _metric = metric; _start = start; _end = end; _scale = scale; _fahrenheit = fahrenheit;
        var index = Array.FindIndex(buckets, bucket => bucket.StartUtc == selected);
        Select(index >= 0 ? index : buckets.Length - 1);
    }
    private IBrush Brush(string key, IBrush fallback) => this.TryFindResource(key, out var resource) && resource is IBrush brush ? brush : fallback;
    public override void Render(DrawingContext context)
    {
        base.Render(context);
        var rect = new Rect(0, 0, Bounds.Width, Bounds.Height);
        context.FillRectangle(Brush("MacPlotBrush", Brushes.Transparent), rect);
        if (Bounds.Width <= 0 || Bounds.Height <= 0 || _end <= _start) return;
        var max = Math.Max(1, _buckets.Select(b => b.Values.TryGetValue(_metric, out var v) && v.Average is not null ? v.Maximum * _scale : 0).DefaultIfEmpty().Max());
        var pen = new Pen(Brush("CpuStroke", Brushes.DodgerBlue), 1.5);
        var whisker = new Pen(Brush("MacMutedBrush", Brushes.Gray), 1);
        Point? previous = null; ResourceTrendValue? last = null; DateTimeOffset? stamp = null;
        foreach (var bucket in _buckets)
        {
            if (!bucket.Values.TryGetValue(_metric, out var value) || value.Average is not { } average)
            { previous = null; last = null; continue; }
            var x = (bucket.StartUtc - _start).TotalSeconds / (_end - _start).TotalSeconds * Bounds.Width;
            double Y(double v) => (1 - Math.Clamp(v * _scale / max, 0, 1)) * Math.Max(0, Bounds.Height - 18);
            var point = new Point(x, Y(average));
            context.DrawLine(whisker, new(x, Y(value.Minimum)), new(x, Y(value.Maximum)));
            if (previous is { } p && last is not null && stamp is { } time && (bucket.StartUtc - time).TotalSeconds == 60 &&
                !value.IsBreak && !last.IsBreak && value.ObservedSeconds >= 59.5 && last.ObservedSeconds >= 59.5 && value.DeviceId == last.DeviceId)
                context.DrawLine(pen, p, point);
            else context.DrawEllipse(pen.Brush, null, point, 2, 2);
            previous = point; last = value; stamp = bucket.StartUtc;
        }
        if (Selection is { } selected)
        {
            var x = (selected.StartUtc - _start).TotalSeconds / (_end - _start).TotalSeconds * Bounds.Width;
            var selectionPen = new Pen(Brush("MacAccentBrush", Brushes.DodgerBlue), 2);
            context.DrawLine(selectionPen, new(x, 0), new(x, Math.Max(0, Bounds.Height - 18)));
            if (selected.Values.GetValueOrDefault(_metric)?.Average is { } average)
                context.DrawEllipse(selectionPen.Brush, null, new(x,
                    (1 - Math.Clamp(average * _scale / max, 0, 1)) * Math.Max(0, Bounds.Height - 18)), 4, 4);
        }
        var text = new FormattedText(_fahrenheit ? $"32 – {max * 9 / 5 + 32:F1} °F" : $"0 – {max:F1}", System.Globalization.CultureInfo.CurrentCulture,
            FlowDirection.LeftToRight, new Typeface("default"), 11, Brush("MacMutedBrush", Brushes.Gray));
        context.DrawText(text, new(4, Math.Max(0, Bounds.Height - 16)));
    }
}

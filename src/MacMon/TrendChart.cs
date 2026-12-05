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
    internal ResourceTrendMetric[] SeriesMetrics => _metric == ResourceTrendMetric.Receive
        ? [ResourceTrendMetric.Receive, ResourceTrendMetric.Send] : [_metric];
    internal double PlotMaximum
    {
        get
        {
            var metrics = SeriesMetrics;
            return Math.Max(1, _buckets.SelectMany(bucket => metrics.Select(metric => bucket.Values.GetValueOrDefault(metric)))
                .Where(value => value?.Average is not null).Select(value => value!.Maximum * _scale).DefaultIfEmpty().Max());
        }
    }
    internal int[] TimeoutColumns(double width) => _metric is not (ResourceTrendMetric.Receive or ResourceTrendMetric.Send) || width < 1 || _end <= _start ? [] :
        _buckets.Where(bucket => bucket.StartUtc >= _start && bucket.StartUtc < _end && bucket.NetworkProbes?.Any(probe => probe.Timeouts > 0) == true)
        .Select(bucket => Math.Clamp((int)Math.Floor((bucket.StartUtc - _start).TotalSeconds / (_end - _start).TotalSeconds * width), 0, (int)Math.Ceiling(width) - 1)).Distinct().ToArray();
    internal static bool CanConnect(ResourceTrendBucket before, ResourceTrendValue previous, ResourceTrendBucket bucket, ResourceTrendValue value) =>
        (bucket.StartUtc - before.StartUtc).TotalSeconds == 60 && !value.IsBreak && !previous.IsBreak &&
        value.ObservedSeconds >= 59.5 && previous.ObservedSeconds >= 59.5 && value.DeviceId == previous.DeviceId;
    private double X(DateTimeOffset time) => (time - _start).TotalSeconds / (_end - _start).TotalSeconds * Bounds.Width;
    private double Y(double value, double maximum) => (1 - Math.Clamp(value * _scale / maximum, 0, 1)) * Math.Max(0, Bounds.Height - 18);
    private IBrush SeriesBrush(ResourceTrendMetric metric) => metric == ResourceTrendMetric.Send
        ? Brush("NetworkStroke", Brushes.MediumPurple) : Brush("CpuStroke", Brushes.DodgerBlue);
    private void DrawRanges(DrawingContext context, ResourceTrendMetric metric, double maximum)
    {
        var columns = new Dictionary<int, (double Minimum, double Maximum)>();
        foreach (var bucket in _buckets)
        {
            if (bucket.Values.GetValueOrDefault(metric) is not { Average: not null } value) continue;
            var column = (int)Math.Floor(X(bucket.StartUtc));
            if (columns.TryGetValue(column, out var before))
                columns[column] = (Math.Min(before.Minimum, value.Minimum), Math.Max(before.Maximum, value.Maximum));
            else columns.Add(column, (value.Minimum, value.Maximum));
        }
        using (context.PushOpacity(.15))
            foreach (var (column, range) in columns)
                context.DrawLine(new Pen(SeriesBrush(metric), 1), new(column, Y(range.Minimum, maximum)), new(column, Y(range.Maximum, maximum)));
    }
    private void DrawSeries(DrawingContext context, ResourceTrendMetric metric, double maximum)
    {
        var pen = new Pen(SeriesBrush(metric), 1.5, metric == ResourceTrendMetric.Send ? DashStyle.Dash : null);
        var geometry = new StreamGeometry();
        using (var path = geometry.Open())
        {
            ResourceTrendValue? last = null; ResourceTrendBucket? priorBucket = null; var open = false;
            foreach (var bucket in _buckets)
            {
                if (bucket.Values.GetValueOrDefault(metric) is not { Average: { } average } value)
                {
                    if (open) path.EndFigure(false);
                    open = false; last = null; continue;
                }
                var point = new Point(X(bucket.StartUtc), Y(average, maximum));
                if (last is not null && priorBucket is not null && CanConnect(priorBucket, last, bucket, value))
                    path.LineTo(point);
                else
                {
                    if (open) path.EndFigure(false);
                    path.BeginFigure(point, false); open = true;
                    context.DrawEllipse(pen.Brush, null, point, 2, 2);
                }
                last = value; priorBucket = bucket;
            }
            if (open) path.EndFigure(false);
        }
        context.DrawGeometry(null, pen, geometry);
    }
    public override void Render(DrawingContext context)
    {
        base.Render(context);
        var rect = new Rect(0, 0, Bounds.Width, Bounds.Height);
        context.FillRectangle(Brush("MacPlotBrush", Brushes.Transparent), rect);
        if (Bounds.Width <= 0 || Bounds.Height <= 0 || _end <= _start) return;
        var max = PlotMaximum;
        foreach (var metric in SeriesMetrics) DrawRanges(context, metric, max);
        foreach (var metric in SeriesMetrics) DrawSeries(context, metric, max);
        if (_metric is ResourceTrendMetric.Receive or ResourceTrendMetric.Send)
            foreach (var column in TimeoutColumns(Bounds.Width))
                context.DrawRectangle(Brush("NetworkStroke", Brushes.MediumPurple), null, new Rect(column, 0, 2, 5));
        if (Selection is { } selected)
        {
            var x = X(selected.StartUtc);
            var selectionPen = new Pen(Brush("MacAccentBrush", Brushes.DodgerBlue), 1, DashStyle.Dash);
            context.DrawLine(selectionPen, new(x, 0), new(x, Math.Max(0, Bounds.Height - 18)));
            foreach (var metric in SeriesMetrics)
                if (selected.Values.GetValueOrDefault(metric)?.Average is { } average)
                    context.DrawEllipse(SeriesBrush(metric), null, new(x, Y(average, max)), 4, 4);
        }
        var text = new FormattedText(_fahrenheit ? $"32 – {max * 9 / 5 + 32:F1} °F" : $"0 – {max:F1}", System.Globalization.CultureInfo.CurrentCulture,
            FlowDirection.LeftToRight, new Typeface("default"), 11, Brush("MacMutedBrush", Brushes.Gray));
        context.DrawText(text, new(4, Math.Max(0, Bounds.Height - 16)));
    }
}

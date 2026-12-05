using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Input;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using MonCore.Monitoring;

namespace MacMon;

public sealed partial class CpuChart : Control
{
    public static readonly StyledProperty<IBrush> PlotBrushProperty = AvaloniaProperty.Register<CpuChart, IBrush>(nameof(PlotBrush), Brushes.Transparent);
    public IBrush PlotBrush { get => GetValue(PlotBrushProperty); set => SetValue(PlotBrushProperty, value); }
    public static readonly StyledProperty<IBrush> CpuBrushProperty =
        AvaloniaProperty.Register<CpuChart, IBrush>(nameof(CpuBrush), new SolidColorBrush(Color.Parse("#6DE3CB")));
    public IBrush CpuBrush { get => GetValue(CpuBrushProperty); set => SetValue(CpuBrushProperty, value); }
    public static readonly StyledProperty<IBrush> MemoryBrushProperty =
        AvaloniaProperty.Register<CpuChart, IBrush>(nameof(MemoryBrush), new SolidColorBrush(Color.Parse("#BD9AFF")));
    public IBrush MemoryBrush { get => GetValue(MemoryBrushProperty); set => SetValue(MemoryBrushProperty, value); }
    public static readonly StyledProperty<IBrush> NetworkBrushProperty =
        AvaloniaProperty.Register<CpuChart, IBrush>(nameof(NetworkBrush), new SolidColorBrush(Color.Parse("#73BFFF")));
    public IBrush NetworkBrush { get => GetValue(NetworkBrushProperty); set => SetValue(NetworkBrushProperty, value); }
    public static readonly StyledProperty<IBrush> StorageBrushProperty =
        AvaloniaProperty.Register<CpuChart, IBrush>(nameof(StorageBrush), new SolidColorBrush(Color.Parse("#F6C85F")));
    public IBrush StorageBrush { get => GetValue(StorageBrushProperty); set => SetValue(StorageBrushProperty, value); }
    public static readonly StyledProperty<IBrush> SecondDiskBrushProperty =
        AvaloniaProperty.Register<CpuChart, IBrush>(nameof(SecondDiskBrush), Brushes.Violet);
    public IBrush SecondDiskBrush { get => GetValue(SecondDiskBrushProperty); set => SetValue(SecondDiskBrushProperty, value); }
    public static readonly StyledProperty<IBrush> GpuBrushProperty =
        AvaloniaProperty.Register<CpuChart, IBrush>(nameof(GpuBrush), Brushes.Orange);
    public IBrush GpuBrush { get => GetValue(GpuBrushProperty); set => SetValue(GpuBrushProperty, value); }
    public static readonly StyledProperty<IBrush> GridBrushProperty =
        AvaloniaProperty.Register<CpuChart, IBrush>(nameof(GridBrush), new SolidColorBrush(Color.Parse("#35404B")));
    public IBrush GridBrush { get => GetValue(GridBrushProperty); set => SetValue(GridBrushProperty, value); }
    public static readonly StyledProperty<IBrush> MarkerBrushProperty =
        AvaloniaProperty.Register<CpuChart, IBrush>(nameof(MarkerBrush), new SolidColorBrush(Color.Parse("#FFFFFF")));
    public IBrush MarkerBrush { get => GetValue(MarkerBrushProperty); set => SetValue(MarkerBrushProperty, value); }
    public static readonly StyledProperty<IBrush> AxisBrushProperty = AvaloniaProperty.Register<CpuChart, IBrush>(nameof(AxisBrush), Brushes.Gray);
    public IBrush AxisBrush { get => GetValue(AxisBrushProperty); set => SetValue(AxisBrushProperty, value); }
    public static readonly StyledProperty<IBrush> SelectionFillProperty = AvaloniaProperty.Register<CpuChart, IBrush>(nameof(SelectionFill), Brushes.Black);
    public IBrush SelectionFill { get => GetValue(SelectionFillProperty); set => SetValue(SelectionFillProperty, value); }
    public static readonly StyledProperty<bool> UseSeriesPatternsProperty = AvaloniaProperty.Register<CpuChart, bool>(nameof(UseSeriesPatterns));
    public bool UseSeriesPatterns { get => GetValue(UseSeriesPatternsProperty); set => SetValue(UseSeriesPatternsProperty, value); }
    public static IDashStyle? SeriesPattern(int metric, bool patterns, bool overlay) => patterns
        ? metric switch { 1 => DashStyle.Dash, 2 => DashStyle.DashDot, 3 => DashStyle.Dot,
            4 => DashStyle.DashDotDot, 5 => LongDash, _ => null }
        : overlay && metric == 5 ? DashStyle.Dash : null;
    private static readonly DashStyle LongDash = new(new double[] { 6, 2 }, 0);
    static CpuChart() => AffectsRender<CpuChart>(UseSeriesPatternsProperty, CpuBrushProperty, MemoryBrushProperty, NetworkBrushProperty, StorageBrushProperty, PlotBrushProperty, GridBrushProperty, MarkerBrushProperty, AxisBrushProperty, SelectionFillProperty, GpuBrushProperty, SecondDiskBrushProperty);
    private IReadOnlyList<MonitorSample> _samples = [];
    private readonly Dictionary<(string, IBrush), FormattedText> _labels = [];
    private IReadOnlyList<MonitorSample> _visible = [];
    private double[] _maxima = [100, 100, 1024, 1024, 100, 1024];
    public IReadOnlyList<MacCaptureRecord> Captures { get; set; } = [];
    public event Action<MacCaptureRecord>? CaptureSelected;
    public int VisibleMetrics { get; set; } = 31;
    public ResourceChartMode Mode { get; set; }
    public int FocusMetric { get; set; }
    public int RangeSeconds { get; set; } = 120;
    public long? SelectedTimestamp { get; set; }
    public event Action<MonitorSample>? SampleSelected;
    public event Action<MonitorSample?>? SampleHovered;
    public event Action? LiveRequested;
    public MonitorSample? HoveredSample { get; private set; }
    private Point? _hoverPoint;
    public int ProcessorCount => (SelectedTimestamp is { } selected
        ? _samples.FirstOrDefault(sample => sample.MonotonicTimestamp == selected)?.LogicalProcessorPercents?.Count : null)
        ?? _samples.LastOrDefault()?.LogicalProcessorPercents?.Count ?? 0;
    public CpuChart()
    {
        Focusable = true;
        AutomationProperties.SetName(this,UiText.Get("Resource history"));
        this.Bind(AutomationProperties.HelpTextProperty, UiText.Bind("Left and Right inspect samples; Home selects the oldest sample; End and Escape return to Live; Option+Left/Right select automatic captures. Hover previews readings; click captures a moment."));
        ToolTip.SetShowDelay(this, 100);
        ToolTip.SetPlacement(this, PlacementMode.Pointer);
    }
    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        _hoverPoint = e.GetPosition(this);
        RefreshHover();
    }
    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        ClearHover();
    }
    public void ClearHover() { _hoverPoint = null; RefreshHover(); }
    private void RefreshHover()
    {
        var panel = _hoverPoint is { } point ? Panels.FirstOrDefault(p => ResourceCharts.Plot(p).Contains(point)) : null;
        var plot = panel is null ? default : ResourceCharts.Plot(panel);
        var sample = _hoverPoint is { } position && plot.Width > 0
            ? HistoryInspection.Nearest(_samples, RangeSeconds, (position.X - plot.X) / plot.Width) : null;
        HoveredSample = sample;
        ToolTip.SetTip(this,SelectedTimestamp is not null || sample is null ? null : ResourceCharts.Describe(sample) + TemperatureDescription(sample) + UiText.Get("\nHistory scales: ") +
            string.Join(" · ", ResourceCharts.Metrics(Mode == ResourceChartMode.Temperatures ? VisibleMetrics & 57 : VisibleMetrics).Select(i => $"{UiText.Get(ResourceCharts.Names[i])} {(Mode == ResourceChartMode.Temperatures ? AxisLabel(i, Minimum) + "–" + AxisLabel(i, Maximum(i)) : ResourceCharts.Scale(i, Maximum(i)))}")));
        var logicalSample = SelectedTimestamp is { } selected
            ? _samples.FirstOrDefault(value => value.MonotonicTimestamp == selected) : sample;
        var logicalTip = panel?.ProcessorIndex is not null && sample is not null;
        if (logicalTip && panel?.ProcessorIndex is { } processor)
            ToolTip.SetTip(this, UiText.Format("CPU {0}: {1} · {2} · 0–100%", processor,
                logicalSample is not null && ResourceCharts.ProcessorValue(logicalSample, processor) is { } value ? $"{value:F1}%" : "—",
                logicalSample?.Timestamp.ToString("HH:mm:ss zzz") ?? "—"));
        if (SelectedTimestamp is not null && !logicalTip || sample is null) ToolTip.SetIsOpen(this, false);
        SampleHovered?.Invoke(sample);
        InvalidateVisual();
    }
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        Navigate(e);
    }
    public void Navigate(KeyEventArgs e)
    {
        if (e.Handled) return;
        if (e.KeyModifiers == KeyModifiers.Alt && e.Key is Key.Left or Key.Right)
        {
            if (CaptureNavigation.Next(Captures, _samples, SelectedTimestamp, e.Key == Key.Right) is { } capture)
                CaptureSelected?.Invoke(capture);
            e.Handled = true; return;
        }
        if (e.KeyModifiers != KeyModifiers.None) return;
        if (e.Key is Key.Escape or Key.End) { ClearHover(); LiveRequested?.Invoke(); ToolTip.SetIsOpen(this, false); e.Handled = true; return; }
        var offset = e.Key switch { Key.Left => -1, Key.Right => 1, Key.Home => int.MinValue, _ => 0 };
        if (offset == 0 || Panels.Length == 0) return;
        ClearHover();
        if (HistoryInspection.Navigate(_samples, RangeSeconds, SelectedTimestamp, offset) is { } sample)
        {
            SampleSelected?.Invoke(sample);
            RefreshHover();
            if (Mode == ResourceChartMode.LogicalProcessors) UpdateProcessorAccessibility(sample);
            else AutomationProperties.SetName(this,UiText.Interpolate($"Resource history. Captured {ResourceCharts.Describe(sample)}") + TemperatureDescription(sample));
        }
        e.Handled = true;
    }
    protected override AutomationPeer OnCreateAutomationPeer() => new ControlAutomationPeer(this);
    protected override void OnLostFocus(FocusChangedEventArgs e)
    { base.OnLostFocus(e); ToolTip.SetIsOpen(this, false); }
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    { ToolTip.SetIsOpen(this, false); base.OnDetachedFromVisualTree(e); }
    public double Maximum(int metric) => Mode == ResourceChartMode.Temperatures ? _temperatureScale.Maximum : _maxima[metric];
    private double Minimum => Mode == ResourceChartMode.Temperatures ? _temperatureScale.Minimum : 0;
    private double Fraction(double value, int metric) => Math.Clamp((value - Minimum) / Math.Max(1, Maximum(metric) - Minimum), 0, 1);
    private double? Value(MonitorSample sample, int metric) => Mode == ResourceChartMode.Temperatures
        ? SensorPresentation.Value(sample, metric) : ResourceCharts.Value(sample, metric);
    private string AxisLabel(int metric, double value) => Mode == ResourceChartMode.Temperatures
        ? SensorPresentation.TemperatureAxis(value, Fahrenheit) : ResourceCharts.AxisLabel(metric, value);
    private string[] AxisLabels(int metric, int divisions = 4) => Mode == ResourceChartMode.Temperatures
        ? Enumerable.Range(0, divisions + 1).Select(i => AxisLabel(metric, Maximum(metric) - (Maximum(metric) - Minimum) * i / divisions)).ToArray()
        : ResourceCharts.AxisLabels(metric, Maximum(metric), divisions);
    private IBrush Brush(int metric) => metric switch { 0 => CpuBrush, 1 => MemoryBrush, 2 => NetworkBrush, 4 => GpuBrush, 5 => SecondDiskBrush, _ => StorageBrush };
    private ChartPanel[] CorePanels => Mode == ResourceChartMode.LogicalProcessors
        ? ResourceCharts.ProcessorPanels(new Size(Bounds.Width, Math.Max(0, Bounds.Height - 22)), ProcessorCount)
        : ResourceCharts.Panels(new Size(Bounds.Width, Math.Max(0, Bounds.Height - 22)), Mode == ResourceChartMode.Temperatures ? VisibleMetrics & 57 : VisibleMetrics, Mode == ResourceChartMode.Temperatures ? ResourceChartMode.Overlay : Mode, FocusMetric, LabelColumnWidth());
    public ChartPanel[] Panels => CorePanels.Select(p => HasTemperatureOverlay && !p.SideLabel ? p with { Bounds = new Rect(p.Bounds.X, p.Bounds.Y, Math.Max(0, p.Bounds.Width - 70), p.Bounds.Height) } : p).ToArray();
    private const double LabelSize = 12;
    private double LabelColumnWidth()
    {
        var metrics = ResourceCharts.Metrics(Mode == ResourceChartMode.Temperatures ? VisibleMetrics & 57 : VisibleMetrics);
        if (metrics.Length == 0) return 0;
        var labels = Mode is ResourceChartMode.Overlay or ResourceChartMode.Temperatures
            ? AxisLabels(metrics[0]).AsEnumerable()
            : metrics.Select(i => UiText.Get(ResourceCharts.Names[i])).Concat(metrics.SelectMany(i => AxisLabels(i)));
        return Math.Ceiling(labels.Select(text => Text(text, MarkerBrush).Width).DefaultIfEmpty(29).Max() + 10);
    }
    private double X(long time, Rect plot) => plot.X + plot.Width * (1 -
        (_samples[^1].MonotonicTimestamp - time) / (double)Stopwatch.Frequency / RangeSeconds);
    private static int CaptureMetricIndex(MacCaptureRecord capture) => AutomaticIncidentRecorder.TimelineMetric(capture.Metric) switch
    { CaptureMetric.Memory => 1, CaptureMetric.Network => 2, CaptureMetric.Gpu => 4, CaptureMetric.PrimaryDisk => 3, CaptureMetric.SecondaryDisk => 5, _ => 0 };
    private bool MarkerVisible(MacCaptureRecord capture, ChartPanel panel) => _samples.Count > 0 &&
        capture.Peak.MonotonicTimestamp > 0 && panel.Metrics.Contains(CaptureMetricIndex(capture)) &&
        (_samples[^1].MonotonicTimestamp - capture.Peak.MonotonicTimestamp) / (double)Stopwatch.Frequency is var age && age >= 0 && age <= RangeSeconds;

    protected override void OnPointerPressed(Avalonia.Input.PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed || _samples.Count == 0) return;
        Focus();
        var point = e.GetPosition(this);
        foreach (var panel in Panels.Where(panel => ResourceCharts.Plot(panel).Contains(point)))
        {
            var plot = ResourceCharts.Plot(panel);
            var marker = Captures.FirstOrDefault(c => MarkerVisible(c, panel) && Math.Abs(X(c.Peak.MonotonicTimestamp, plot) - point.X) < 7 && point.Y - plot.Y < 14);
            if (marker is not null) { CaptureSelected?.Invoke(marker); e.Handled = true; return; }
            if (HistoryInspection.Nearest(_samples, RangeSeconds, (point.X - plot.X) / plot.Width) is { } sample)
            {
                SampleSelected?.Invoke(sample); RefreshHover(); e.Handled = true;
            }
        }
    }

    public void Update(IReadOnlyList<MonitorSample> samples)
    {
        _samples = samples;
        _visible = HistoryInspection.VisibleSamples(samples, RangeSeconds);
        if (Mode == ResourceChartMode.Temperatures || HasTemperatureOverlay)
            _temperatureScale.Update(_visible, RangeSeconds, Mode == ResourceChartMode.Temperatures ? VisibleMetrics & 57 : 1 << FocusMetric);
        _maxima = Enumerable.Range(0, ResourceCharts.Names.Length).Select(i => ResourceCharts.Maximum(_visible, RangeSeconds, i)).ToArray();
        var captured = _visible.FirstOrDefault(s => s.MonotonicTimestamp == SelectedTimestamp);
        AutomationProperties.SetName(this,SelectedTimestamp is null ? UiText.Get("Resource history. Live") : captured is null
            ? UiText.Get("Resource history. Captured sample is outside the visible range") : UiText.Interpolate($"Resource history. Captured {ResourceCharts.Describe(captured)}") + TemperatureDescription(captured));
        if (Mode == ResourceChartMode.LogicalProcessors)
            UpdateProcessorAccessibility(SelectedTimestamp is null ? samples.LastOrDefault() : captured);
        RefreshHover();
    }
    private void UpdateProcessorAccessibility(MonitorSample? current)
    {
        var readings = string.Join(" · ", Enumerable.Range(0, ProcessorCount).Select(core =>
            UiText.Format("CPU {0}: {1}", core, current is not null && ResourceCharts.ProcessorValue(current, core) is { } value ? $"{value:F1}%" : "—")));
        AutomationProperties.SetName(this, UiText.Get("Logical processors") + ". 0–100%. " + readings);
    }
    private FormattedText Text(string text, IBrush brush)
    {
        if (_labels.TryGetValue((text, brush), out var formatted)) return formatted;
        if (_labels.Count >= 64) _labels.Clear();
        formatted = new(text, System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            new Typeface("Inter, Arial"), LabelSize, brush);
        _labels[(text, brush)] = formatted;
        return formatted;
    }
    private void Label(DrawingContext context, string text, Point point, IBrush brush, bool right = false)
    {
        var formatted = Text(text, brush);
        context.DrawText(formatted, right ? point - new Vector(formatted.Width, 0) : point);
    }

    public static string[] TimeLabels(DateTimeOffset end, int seconds, bool live = false) => Enumerable.Range(0, 5)
        .Select(i => live
            ? i == 0 && seconds >= 120 ? UiText.Format("{0} min ago", seconds / 60d)
                : UiText.Format(seconds * (1 - i / 4d) < 120 ? "{0}s" : "{0}m",
                    seconds * (1 - i / 4d) < 120 ? seconds * (1 - i / 4d) : seconds * (1 - i / 4d) / 60)
            : end.AddSeconds(-seconds * (1 - i / 4d)).ToString(seconds <= 600 ? "HH:mm:ss" : "HH:mm")).ToArray();

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        if (Bounds.Width <= 0 || Bounds.Height <= 0) return;
        context.DrawRectangle(PlotBrush, null, new Rect(Bounds.Size));
        if (Panels.Length == 0) { Label(context, UiText.Get(Mode == ResourceChartMode.LogicalProcessors ? "Logical processor readings unavailable" : "Select a metric to display history"), new(8, 8), MarkerBrush); return; }
        foreach (var panel in Panels)
        {
            var plot = ResourceCharts.Plot(panel);
            if (plot.Height <= 0 || plot.Width <= 0) continue;
            var metric = panel.Metrics[0];
            if (panel.SideLabel)
                context.DrawLine(new Pen(GridBrush, .6), new(plot.X, panel.Bounds.Top), new(plot.Right, panel.Bounds.Top));
            else
            {
                for (var i = 0; i <= 4; i++) context.DrawLine(new Pen(GridBrush, .7),
                    new(plot.X, plot.Y + plot.Height * i / 4), new(plot.Right, plot.Y + plot.Height * i / 4));
                for (var i = 0; i <= 4; i++) context.DrawLine(new Pen(GridBrush, .5),
                    new(plot.X + plot.Width * i / 4, plot.Y), new(plot.X + plot.Width * i / 4, plot.Bottom));
            }
            using (context.PushClip(plot))
            {
                if (Mode == ResourceChartMode.Heatmap)
                    foreach (var series in panel.Metrics) DrawHeatmap(context, plot, series);
                else
                {
                    // Draw every wash before any trace so crossing lines keep their own color.
                    if (!panel.SideLabel)
                        foreach (var series in panel.Metrics) DrawSeries(context, plot, series, true, panel.ProcessorIndex);
                    foreach (var series in panel.Metrics) DrawSeries(context, plot, series, processor: panel.ProcessorIndex);
                }
                foreach (var capture in Captures.Where(c => MarkerVisible(c, panel)))
                {
                    var x = X(capture.Peak.MonotonicTimestamp, plot);
                    var geometry = new StreamGeometry();
                    using (var path = geometry.Open())
                    { path.BeginFigure(new(x, plot.Y + 9), true); path.LineTo(new(x - 5, plot.Y)); path.LineTo(new(x + 5, plot.Y)); path.EndFigure(true); }
                    var selectedMarker = SelectedTimestamp == capture.Peak.MonotonicTimestamp;
                    context.DrawGeometry(Brush(CaptureMetricIndex(capture)), new Pen(selectedMarker ? MarkerBrush : PlotBrush, selectedMarker ? 2 : 1), geometry);
                }
                if ((SelectedTimestamp ?? HoveredSample?.MonotonicTimestamp) is { } selected)
                {
                    var x = X(selected, plot);
                    if (x >= plot.X && x <= plot.Right)
                    {
                        context.DrawLine(new Pen(AxisBrush, 1, SelectedTimestamp is not null ? DashStyle.Dash : null), new(x, plot.Y), new(x, plot.Bottom));
                        if (SelectedTimestamp is not null && Mode != ResourceChartMode.Heatmap &&
                            _visible.FirstOrDefault(sample => sample.MonotonicTimestamp == selected) is { } sample)
                            foreach (var series in panel.Metrics)
                                if ((panel.ProcessorIndex is { } core ? ResourceCharts.ProcessorValue(sample, core) : Value(sample, series)) is { } value)
                                {
                                    var y = plot.Bottom - plot.Height * Fraction(value, series);
                                    context.DrawEllipse(SelectionFill, new Pen(Brush(series), 2), new(x, y), 3.5, 3.5);
                                }
                    }
                }
            }
            if (panel.ProcessorIndex is { } processor)
            {
                using var clip = context.PushClip(panel.Bounds);
                Label(context, UiText.Format("CPU {0}", processor), panel.Bounds.TopLeft + new Vector(5, 1), CpuBrush);
                var selected = SelectedTimestamp is { } selectedTime ? _samples.FirstOrDefault(sample => sample.MonotonicTimestamp == selectedTime) : _samples.LastOrDefault();
                var reading = selected is null ? null : ResourceCharts.ProcessorValue(selected, processor);
                if (panel.Bounds.Width >= 100 && panel.Bounds.Height >= 35)
                    Label(context, reading is { } number ? $"{number:F1}%" : "—", new(panel.Bounds.Right - 5, panel.Bounds.Top + 1), MarkerBrush, true);
            }
            else if (panel.SideLabel)
            {
                var compact = Mode == ResourceChartMode.Focus || panel.Bounds.Height < 32;
                var center = panel.Bounds.Y + panel.Bounds.Height / 2;
                Label(context, UiText.Get(ResourceCharts.Names[metric]), new(plot.X - 8, center - (compact ? 7 : 12)), Brush(metric), true);
                if (!compact) Label(context, AxisLabel(metric, Maximum(metric)), new(plot.X - 8, center + 2), AxisBrush, true);
            }
            else
            {
                var labels = AxisLabels(metric, plot.Height >= 100 ? 4 : plot.Height >= 50 ? 2 : 1);
                for (var tick = 0; tick < labels.Length; tick++)
                {
                    var y = plot.Y + plot.Height * tick / (labels.Length - 1);
                    Label(context, labels[tick], new(plot.X - 8, Math.Max(panel.Bounds.Y, y - 7)), AxisBrush, true);
                }
                if (panel.Metrics.Length == 1) Label(context, UiText.Get(ResourceCharts.Names[metric]), plot.TopLeft + new Vector(5, 4), Brush(metric));
                else
                {
                    if (Mode == ResourceChartMode.Temperatures)
                    {
                        var legendX = plot.X + 6;
                        foreach (var series in panel.Metrics)
                        {
                            var name = UiText.Get(ResourceCharts.Names[series]);
                            context.DrawLine(new Pen(Brush(series), 1.7), new(legendX, plot.Y + 11), new(legendX + 16, plot.Y + 11));
                            Label(context, name, new(legendX + 20, plot.Y + 3), Brush(series));
                            legendX += 36 + Text(name, Brush(series)).Width;
                        }
                    }
                    var rates = Mode == ResourceChartMode.Temperatures ? Enumerable.Empty<int>() : panel.Metrics.Where(i => i != metric && !ResourceCharts.IsPercent(i));
                    var legend = string.Join(" · ", rates.Select(i => $"{UiText.Get(ResourceCharts.Names[i])}: {ResourceCharts.AxisLabel(i, Maximum(i))}"));
                    if (legend.Length > 0) Label(context, legend, new(plot.Right - 4, plot.Top + 2), AxisBrush, true);
                }
            }
        }
        if (Mode == ResourceChartMode.Temperatures && !_visible.Any(s => ResourceCharts.Metrics(VisibleMetrics & 57).Any(m => SensorPresentation.Value(s, m) is not null)))
            Label(context, UiText.Get("No supported temperature readings in this time range"), new(80, 26), MarkerBrush);
        if (HasTemperatureOverlay && Panels.FirstOrDefault(p => !p.SideLabel) is { } focusPanel)
            DrawTemperatureOverlay(context, ResourceCharts.Plot(focusPanel));
        if (_samples.Count > 0)
        {
            var plot = Mode == ResourceChartMode.LogicalProcessors ? new Rect(4, 0, Math.Max(0, Bounds.Width - 8), 1) : ResourceCharts.Plot(Panels.Last());
            var labels = TimeLabels(_samples[^1].Timestamp, RangeSeconds, SelectedTimestamp is null);
            var step = plot.Width < 240 ? 4 : plot.Width < 400 ? 2 : 1;
            for (var i = 0; i < labels.Length; i += step)
            {
                var text = new FormattedText(labels[i], System.Globalization.CultureInfo.CurrentCulture,
                    FlowDirection.LeftToRight, new Typeface("Inter, Arial"), LabelSize, AxisBrush);
                var x = plot.X + plot.Width * i / 4 - text.Width / 2;
                context.DrawText(text, new(Math.Clamp(x, 0, Math.Max(0, Bounds.Width - text.Width)), Bounds.Height - 17));
            }
        }
    }

    private void DrawSeries(DrawingContext context, Rect plot, int metric, bool fillOnly = false, int? processor = null)
    {
        var brush = Brush(metric);
        var area = new StreamGeometry();
        var trace = new StreamGeometry();
        var isolated = new List<Point>();
        using (var fillPath = area.Open())
        using (var linePath = trace.Open())
        {
            var segment = new List<Point>();
            void Flush()
            {
                if (segment.Count == 1) isolated.Add(segment[0]);
                else if (segment.Count > 1)
                {
                    fillPath.BeginFigure(new(segment[0].X, plot.Bottom), true);
                    linePath.BeginFigure(segment[0], false);
                    foreach (var point in segment) fillPath.LineTo(point);
                    foreach (var point in segment.Skip(1)) linePath.LineTo(point);
                    fillPath.LineTo(new(segment[^1].X, plot.Bottom));
                    fillPath.EndFigure(true); linePath.EndFigure(false);
                }
                segment.Clear();
            }
            MonitorSample? prior = null;
            foreach (var sample in _visible)
            {
                if ((processor is { } core ? ResourceCharts.ProcessorValue(sample, core) : Value(sample, metric)) is not { } value) { Flush(); prior = null; continue; }
                if (prior is not null &&
                    ((processor is not null && sample.LogicalProcessorPercents?.Count != prior.LogicalProcessorPercents?.Count) ||
                    (sample.MonotonicTimestamp - prior.MonotonicTimestamp) / (double)Stopwatch.Frequency > 2.5 ||
                    metric == 2 && sample.Resources.NetworkId != prior.Resources.NetworkId ||
                    metric == 4 && sample.Resources.GpuId != prior.Resources.GpuId ||
                    metric == 3 && sample.Resources.DiskName != prior.Resources.DiskName ||
                    metric == 5 && sample.Resources.SecondaryDiskName != prior.Resources.SecondaryDiskName ||
                    Mode == ResourceChartMode.Temperatures && SensorPresentation.Identity(sample, metric) != SensorPresentation.Identity(prior, metric))) Flush();
                segment.Add(new Point(X(sample.MonotonicTimestamp, plot), plot.Bottom - plot.Height * Fraction(value, metric)));
                prior = sample;
            }
            Flush();
        }
        if (fillOnly)
        {
            using (context.PushOpacity(.08)) context.DrawGeometry(brush, null, area);
            return;
        }
        context.DrawGeometry(null, new Pen(brush, 1.7, Mode == ResourceChartMode.Temperatures ? null : SeriesPattern(metric, UseSeriesPatterns, Mode == ResourceChartMode.Overlay)), trace);
        foreach (var point in isolated) context.DrawEllipse(brush, null, point, 1.5, 1.5);
    }
    private void DrawHeatmap(DrawingContext context, Rect plot, int metric)
    {
        var samples = _visible;
        for (var i = 0; i < samples.Count; i++)
        {
            var sample = samples[i];
            if (Value(sample, metric) is not { } value) continue;
            var x = X(sample.MonotonicTimestamp, plot);
            // Do not paint across a missing interval, source change or wake gap.
            var end = i + 1 < samples.Count ? Math.Min(samples[i + 1].MonotonicTimestamp, sample.MonotonicTimestamp + Stopwatch.Frequency) : sample.MonotonicTimestamp + Stopwatch.Frequency;
            using (context.PushOpacity(.08 + .075 * Math.Ceiling(12 * Fraction(value, metric))))
                context.DrawRectangle(Brush(metric), null, new Rect(x, plot.Y, Math.Max(1, X(end, plot) - x), plot.Height));
        }
    }
}

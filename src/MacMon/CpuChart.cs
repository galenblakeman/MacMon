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
    public event Action? LiveRequested;
    public int ProcessorCount => (SelectedTimestamp is { } selected
        ? _samples.FirstOrDefault(sample => sample.MonotonicTimestamp == selected)?.LogicalProcessorPercents?.Count : null)
        ?? _samples.LastOrDefault()?.LogicalProcessorPercents?.Count ?? 0;
    public CpuChart()
    {
        Focusable = true;
        AutomationProperties.SetName(this,UiText.Get("Resource history"));
        this.Bind(AutomationProperties.HelpTextProperty, UiText.Bind("Left and Right inspect samples; Home selects the oldest sample; End and Escape return to Live; Option+Left/Right select automatic captures. Click captures a moment."));
    }
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        Navigate(e);
    }
    public void Navigate(KeyEventArgs e)
    {
        if (e.Handled) return;
        if (HandleNavigationCommand(e)) return;
        var offset = e.Key switch { Key.Left => -1, Key.Right => 1, Key.Home => int.MinValue, _ => 0 };
        if (offset == 0 || Panels.Length == 0) return;
        if (HistoryInspection.Navigate(_samples, RangeSeconds, SelectedTimestamp, offset) is { } sample)
        {
            SampleSelected?.Invoke(sample);
            InvalidateVisual();
            if (Mode == ResourceChartMode.LogicalProcessors) UpdateProcessorAccessibility(sample);
            else AutomationProperties.SetName(this,UiText.Interpolate($"Resource history. Captured {ResourceCharts.Describe(sample)}") + TemperatureDescription(sample));
        }
        e.Handled = true;
    }
    protected override AutomationPeer OnCreateAutomationPeer() => new ControlAutomationPeer(this);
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
    public ChartPanel[] Panels => CorePanels.Select(p => HasTemperatureOverlay && !p.SideLabel ? p with { Bounds = new Rect(p.Bounds.X, p.Bounds.Y, Math.Max(0, p.Bounds.Width - (FocusTemperatureAxisWidth() - 2)), p.Bounds.Height) } : p).ToArray();
    private const double LabelSize = 12;
    private double LabelColumnWidth()
    {
        var metrics = ResourceCharts.Metrics(Mode == ResourceChartMode.Temperatures ? VisibleMetrics & 57 : VisibleMetrics);
        if (metrics.Length == 0) return 0;
        if (Mode == ResourceChartMode.Overlay) return 39;
        if (Mode == ResourceChartMode.Temperatures) return 65;
        var focus = ResourceCharts.Focus(VisibleMetrics, FocusMetric);
        var labels = metrics.Select(i => UiText.Get(ResourceCharts.Names[i]));
        labels = labels.Concat(Mode == ResourceChartMode.Focus
            ? AxisLabels(focus)
            : metrics.Select(i => ResourceCharts.Scale(i, Maximum(i))));
        if (Mode == ResourceChartMode.Focus && focus is 3 or 5)
            labels = labels.Concat(new[] { "I/O", UiText.Get("Latency"), "0–" + ResourceCharts.RateLabel(_diskIoMaximum), $"0–{_diskLatencyMaximum:0.#} ms" });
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
            if (SelectPlotMarker(plot, panel, point)) { e.Handled = true; return; }
            if (HistoryInspection.Nearest(_samples, RangeSeconds, (point.X - plot.X) / plot.Width) is { } sample)
            {
                SampleSelected?.Invoke(sample); InvalidateVisual(); e.Handled = true;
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
        UpdateFocusScales();
        var captured = _visible.FirstOrDefault(s => s.MonotonicTimestamp == SelectedTimestamp);
        AutomationProperties.SetName(this,SelectedTimestamp is null ? UiText.Get("Resource history. Live") : captured is null
            ? UiText.Get("Resource history. Captured sample is outside the visible range") : UiText.Interpolate($"Resource history. Captured {ResourceCharts.Describe(captured)}") + TemperatureDescription(captured));
        if (Mode == ResourceChartMode.LogicalProcessors)
            UpdateProcessorAccessibility(SelectedTimestamp is null ? samples.LastOrDefault() : captured);
        InvalidateVisual();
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
        foreach (var panel in Panels) DrawPanel(context, panel);
        DrawTemperatureAvailability(context);
        if (HasTemperatureOverlay && Panels.FirstOrDefault(p => !p.SideLabel) is { } focusPanel)
            DrawTemperatureOverlay(context, ResourceCharts.Plot(focusPanel));
        DrawTimeAxis(context);
    }

    private void DrawPanel(DrawingContext context, ChartPanel panel)
    {
        var plot = ResourceCharts.Plot(panel);
        if (plot.Height <= 0 || plot.Width <= 0) return;
        DrawPanelGrid(context, panel, plot);
        using (context.PushClip(plot))
        {
            DrawPanelData(context, panel, plot);
            DrawCaptureMarkers(context, panel, plot);
            DrawHistoryEvents(context, plot);
            if (panel.Metrics.Contains(2)) DrawHistoryProbeTimeouts(context, plot);
            DrawPanelSelection(context, panel, plot);
        }
        if (!DrawPanelLabels(context, panel, plot)) return;
        if (Mode == ResourceChartMode.Focus) DrawFocusLegend(context, panel, plot);
    }

    private void DrawPanelGrid(DrawingContext context, ChartPanel panel, Rect plot)
    {
        if (panel.SideLabel)
            context.DrawLine(new Pen(GridBrush, .6), new(plot.X, panel.Bounds.Top), new(plot.Right, panel.Bounds.Top));
        else
        {
            for (var i = 0; i <= 4; i++) context.DrawLine(new Pen(GridBrush, .7),
                new(plot.X, plot.Y + plot.Height * i / 4), new(plot.Right, plot.Y + plot.Height * i / 4));
            for (var i = 0; i <= 4; i++) context.DrawLine(new Pen(GridBrush, .5),
                new(plot.X + plot.Width * i / 4, plot.Y), new(plot.X + plot.Width * i / 4, plot.Bottom));
        }
    }

    private void DrawPanelData(DrawingContext context, ChartPanel panel, Rect plot)
    {
        if (panel.Detail != ChartDetail.None)
            DrawDiskDetail(context, panel, plot);
        else if (Mode == ResourceChartMode.Heatmap)
            foreach (var series in panel.Metrics) DrawHeatmap(context, plot, series);
        else
        {
            if (Mode == ResourceChartMode.Focus && !panel.SideLabel)
                DrawFocusDetails(context, panel, plot);
            // Draw every wash before any trace so crossing lines keep their own color.
            if (!panel.SideLabel && (Mode != ResourceChartMode.Overlay || panel.Metrics.Length <= 2))
                foreach (var series in panel.Metrics) DrawSeries(context, plot, series, true, panel.ProcessorIndex,
                    fillOpacity: Mode == ResourceChartMode.Focus && series == 2 ? .14 : .08);
            foreach (var series in panel.Metrics) DrawSeries(context, plot, series, processor: panel.ProcessorIndex);
        }
    }

    private void DrawCaptureMarkers(DrawingContext context, ChartPanel panel, Rect plot)
    {
        foreach (var capture in Captures.Where(c => MarkerVisible(c, panel)))
        {
            var x = X(capture.Peak.MonotonicTimestamp, plot);
            var geometry = new StreamGeometry();
            using (var path = geometry.Open())
            { path.BeginFigure(new(x, plot.Y + 9), true); path.LineTo(new(x - 5, plot.Y)); path.LineTo(new(x + 5, plot.Y)); path.EndFigure(true); }
            var selectedMarker = SelectedTimestamp == capture.Peak.MonotonicTimestamp;
            context.DrawGeometry(Brush(CaptureMetricIndex(capture)), new Pen(selectedMarker ? MarkerBrush : PlotBrush, selectedMarker ? 2 : 1), geometry);
        }
    }

    private void DrawPanelSelection(DrawingContext context, ChartPanel panel, Rect plot)
    {
        // A paused chart keeps its selection after its retained history expires.
        // Without a final sample there is no time axis on which to place it.
        if (_samples.Count == 0) return;
        if (SelectedTimestamp is { } selected)
        {
            var x = X(selected, plot);
            if (x >= plot.X && x <= plot.Right)
            {
                context.DrawLine(new Pen(AxisBrush, 1, DashStyle.Dash), new(x, plot.Y), new(x, plot.Bottom));
                if (Mode != ResourceChartMode.Heatmap && panel.Detail == ChartDetail.None &&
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

    private bool DrawPanelLabels(DrawingContext context, ChartPanel panel, Rect plot)
    {
        if (panel.ProcessorIndex is { } processor) DrawProcessorLabels(context, panel, processor);
        else if (panel.SideLabel)
        {
            // Very short context lanes remain traces; do not paint overlapping text between lanes.
            if (panel.Bounds.Height < 14) return false;
            DrawSideLabels(context, panel, plot);
        }
        else
        {
            DrawValueAxis(context, panel, plot);
            DrawMetricLegend(context, panel, plot);
        }
        return true;
    }

    private void DrawProcessorLabels(DrawingContext context, ChartPanel panel, int processor)
    {
        using var clip = context.PushClip(panel.Bounds);
        Label(context, UiText.Format("CPU {0}", processor), panel.Bounds.TopLeft + new Vector(5, 1), CpuBrush);
        var selected = SelectedTimestamp is { } selectedTime ? _samples.FirstOrDefault(sample => sample.MonotonicTimestamp == selectedTime) : _samples.LastOrDefault();
        var reading = selected is null ? null : ResourceCharts.ProcessorValue(selected, processor);
        if (panel.Bounds.Width >= 100 && panel.Bounds.Height >= 35)
            Label(context, reading is { } number ? $"{number:F1}%" : "—", new(panel.Bounds.Right - 5, panel.Bounds.Top + 1), MarkerBrush, true);
    }

    private void DrawSideLabels(DrawingContext context, ChartPanel panel, Rect plot)
    {
        var metric = panel.Metrics[0];
        var compact = Mode == ResourceChartMode.Focus && panel.Detail == ChartDetail.None || panel.Bounds.Height < (panel.Detail == ChartDetail.None ? 32 : 28);
        var center = panel.Bounds.Y + panel.Bounds.Height / 2;
        var name = panel.Detail switch { ChartDetail.DiskIo => "I/O", ChartDetail.DiskLatency => "Latency", _ => ResourceCharts.Names[metric] };
        Label(context, UiText.Get(name), new(plot.X - 8, center - (compact ? 7 : 12)), Brush(metric), true);
        if (!compact) Label(context, DetailScale(panel), new(plot.X - 8, center + 2), AxisBrush, true);
        else if (panel.Detail != ChartDetail.None)
            Label(context, DetailScale(panel), new(plot.Right - 4, panel.Bounds.Top + 1), AxisBrush, true);
    }

    private void DrawValueAxis(DrawingContext context, ChartPanel panel, Rect plot)
    {
        var metric = panel.Metrics[0];
        if (Mode == ResourceChartMode.Temperatures)
        {
            foreach (var value in ResourceCharts.TemperatureTicks(Minimum, Maximum(metric), plot.Height))
            {
                var y = plot.Bottom - plot.Height * Fraction(value, metric);
                Label(context, AxisLabel(metric, value), new(plot.X - 6, y - 7), AxisBrush, true);
            }
        }
        else
        {
            var overlay = Mode == ResourceChartMode.Overlay;
            var labels = overlay ? ResourceCharts.AxisLabels(0, 100) : AxisLabels(metric);
            for (var tick = 0; tick < labels.Length; tick++)
            {
                var y = plot.Y + plot.Height * tick / (labels.Length - 1);
                Label(context, labels[tick], new(overlay ? 0 : plot.X - 8, Math.Max(panel.Bounds.Y, y - 7)), AxisBrush, !overlay);
            }
        }
    }

    private void DrawMetricLegend(DrawingContext context, ChartPanel panel, Rect plot)
    {
        var metric = panel.Metrics[0];
        if (panel.Metrics.Length == 1 && !(Mode == ResourceChartMode.Overlay && metric == 2))
        {
            if (Mode != ResourceChartMode.Focus || metric is not (0 or 2 or 3 or 5))
                Label(context, UiText.Get(ResourceCharts.Names[metric]), plot.TopLeft + new Vector(5, 4), Brush(metric));
        }
        else
        {
            if (Mode == ResourceChartMode.Temperatures) DrawTemperatureLegend(context, panel, plot);

            var rates = Mode == ResourceChartMode.Temperatures ? Enumerable.Empty<int>() : panel.Metrics.Where(i => !ResourceCharts.IsPercent(i));
            var legend = string.Join(" · ", rates.Select(i => $"{UiText.Get(ResourceCharts.Names[i])}: {ResourceCharts.AxisLabel(i, Maximum(i))}"));
            if (legend.Length > 0) Label(context, legend, new(plot.Right - 4, plot.Top + 2), NetworkBrush, true);
        }
    }

    private void DrawTemperatureLegend(DrawingContext context, ChartPanel panel, Rect plot)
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

    private void DrawTemperatureAvailability(DrawingContext context)
    {
        if (Mode == ResourceChartMode.Temperatures && !_visible.Any(s => ResourceCharts.Metrics(VisibleMetrics & 57).Any(m => SensorPresentation.Value(s, m) is not null)))
            Label(context, UiText.Get("No supported temperature readings in this time range"), new(80, 26), MarkerBrush);
    }

    private void DrawTimeAxis(DrawingContext context)
    {
        if (_samples.Count == 0) return;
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

    private void DrawSeries(DrawingContext context, Rect plot, int metric, bool fillOnly = false, int? processor = null,
        Func<MonitorSample, double?>? reading = null, double? maximum = null, IDashStyle? dash = null, double fillOpacity = .08)
    {
        var brush = Brush(metric);
        var segments = BuildSeriesSegments(plot, metric, processor, reading, maximum);
        if (fillOnly)
        {
            var geometry = new StreamGeometry();
            using (var path = geometry.Open())
                foreach (var segment in segments)
                {
                    var points = segment.Points;
                    if (points.Count < 2) continue;
                    path.BeginFigure(new(points[0].X, plot.Bottom), true);
                    foreach (var point in points) path.LineTo(point);
                    path.LineTo(new(points[^1].X, plot.Bottom));
                    path.EndFigure(true);
                }
            using (context.PushOpacity(fillOpacity)) context.DrawGeometry(brush, null, geometry);
            return;
        }
        var pen = new Pen(brush, 1.7, dash ?? (Mode is ResourceChartMode.Temperatures or ResourceChartMode.Focus ? null : SeriesPattern(metric, UseSeriesPatterns, Mode == ResourceChartMode.Overlay)));
        ChartPolyline.DrawStroke(context, segments.Select(segment => (IReadOnlyList<Point>)segment.Points).ToArray(),
            pen, plot, allowSlices: Mode == ResourceChartMode.Overlay);
        foreach (var segment in segments)
            if (segment.Isolated) context.DrawEllipse(brush, null, segment.Points[0], 1.5, 1.5);
        DrawCustomSeriesSelection(context, plot, metric, reading, maximum, brush);
    }

    private readonly record struct SeriesSegment(List<Point> Points, bool Isolated);
    private List<SeriesSegment> BuildSeriesSegments(Rect plot, int metric, int? processor,
        Func<MonitorSample, double?>? reading, double? maximum, bool simplify = true)
    {
        var result = new List<SeriesSegment>();
        var segment = new List<Point>();
        void Flush()
        {
            if (segment.Count == 0) return;
            var isolated = segment.Count == 1;
            if (simplify) ChartPolyline.Simplify(segment);
            result.Add(new(segment, isolated));
            segment = [];
        }
        MonitorSample? prior = null;
        foreach (var sample in _visible)
        {
            if (SeriesValue(sample, metric, processor, reading) is not { } value || !double.IsFinite(value) || value < 0)
            { Flush(); prior = null; continue; }
            if (prior is not null && BreakSeries(prior, sample, metric, processor))
                Flush();
            var fraction = SeriesFraction(value, metric, maximum);
            segment.Add(new Point(X(sample.MonotonicTimestamp, plot), plot.Bottom - plot.Height * fraction));
            prior = sample;
        }
        Flush();
        return result;
    }

    private double? SeriesValue(MonitorSample sample, int metric, int? processor, Func<MonitorSample, double?>? reading) =>
        reading is not null ? reading(sample) : processor is { } core ? ResourceCharts.ProcessorValue(sample, core) : Value(sample, metric);

    // Explicit diagnostic tail only: retain original, unsimplified coordinates
    // for replaying the measured Overlay workload without another long run.
    internal Point[][] DiagnosticPolylines()
    {
        var result = new List<Point[]>();
        foreach (var panel in Panels.Where(panel => panel.Detail == ChartDetail.None))
        foreach (var metric in panel.Metrics)
        {
            var plot = ResourceCharts.Plot(panel);
            result.AddRange(BuildSeriesSegments(plot, metric, panel.ProcessorIndex, null, null, simplify: false)
                .Select(segment => segment.Points.ToArray()));
        }
        return result.ToArray();
    }

    private bool BreakSeries(MonitorSample prior, MonitorSample sample, int metric, int? processor) =>
        ProcessorLayoutChanged(prior, sample, processor) ||
        (sample.MonotonicTimestamp - prior.MonotonicTimestamp) / (double)Stopwatch.Frequency > 2.5 ||
        SeriesSourceChanged(prior, sample, metric) ||
        Mode == ResourceChartMode.Temperatures && SensorPresentation.Identity(sample, metric) != SensorPresentation.Identity(prior, metric);

    private static bool ProcessorLayoutChanged(MonitorSample prior, MonitorSample sample, int? processor) =>
        processor is not null && sample.LogicalProcessorPercents?.Count != prior.LogicalProcessorPercents?.Count;

    private static bool SeriesSourceChanged(MonitorSample prior, MonitorSample sample, int metric) => metric switch
    {
        2 => sample.Resources.NetworkId != prior.Resources.NetworkId,
        4 => sample.Resources.GpuId != prior.Resources.GpuId,
        3 => sample.Resources.DiskName != prior.Resources.DiskName,
        5 => sample.Resources.SecondaryDiskName != prior.Resources.SecondaryDiskName,
        _ => false
    };

    private double SeriesFraction(double value, int metric, double? maximum) => maximum is { } scale
        ? Math.Clamp(value / Math.Max(double.Epsilon, scale), 0, 1) : Fraction(value, metric);

    private void DrawCustomSeriesSelection(DrawingContext context, Rect plot, int metric,
        Func<MonitorSample, double?>? reading, double? maximum, IBrush brush)
    {
        if (reading is not null && SelectedTimestamp is { } selected &&
            _visible.FirstOrDefault(s => s.MonotonicTimestamp == selected) is { } chosen &&
            reading(chosen) is { } current && double.IsFinite(current) && current >= 0)
        {
            var fraction = SeriesFraction(current, metric, maximum);
            context.DrawEllipse(SelectionFill, new Pen(brush, 2), new(X(selected, plot), plot.Bottom - plot.Height * fraction), 3.5, 3.5);
        }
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
    private bool HandleNavigationCommand(KeyEventArgs e)
    {
        if (e.KeyModifiers == KeyModifiers.Alt && e.Key is Key.Left or Key.Right)
        {
            if (CaptureNavigation.Next(Captures, _samples, SelectedTimestamp, e.Key == Key.Right) is { } capture)
                CaptureSelected?.Invoke(capture);
            e.Handled = true; return true;
        }
        if (e.KeyModifiers != KeyModifiers.None) return true;
        if (e.Key is Key.Escape or Key.End) { LiveRequested?.Invoke(); InvalidateVisual(); e.Handled = true; return true; }
        return false;
    }

    private bool SelectPlotMarker(Rect plot, ChartPanel panel, Point point)
    {
        var historyEvent = VisibleHistoryEvents(plot).FirstOrDefault(item => Math.Abs(HistoryEventX(item, plot) - point.X) < 7 && Math.Abs(point.Y - plot.Y - 18) < 8);
        if (historyEvent is not null) { HistoryEventSelected?.Invoke(historyEvent); return true; }
        var timeout = HistoryProbeTimeouts.Where(sample => Math.Abs(X(sample.MonotonicTimestamp, plot) - point.X) < 7 && Math.Abs(point.Y - plot.Y - 31) < 6)
            .MinBy(sample => Math.Abs(X(sample.MonotonicTimestamp, plot) - point.X));
        if (timeout is not null) { SampleSelected?.Invoke(timeout); InvalidateVisual(); return true; }
        var marker = Captures.FirstOrDefault(c => MarkerVisible(c, panel) && Math.Abs(X(c.Peak.MonotonicTimestamp, plot) - point.X) < 7 && point.Y - plot.Y < 14);
        if (marker is not null) { CaptureSelected?.Invoke(marker); return true; }
        return false;
    }
}

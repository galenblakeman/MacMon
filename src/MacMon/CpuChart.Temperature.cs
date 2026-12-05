using System.Diagnostics;
using Avalonia;
using Avalonia.Media;
using Avalonia.Controls;
using MonCore.Monitoring;

namespace MacMon;

/// <summary>Temperature geometry remains Celsius in both display units.</summary>
public sealed class TemperatureScale
{
    public double Minimum { get; private set; }
    public double Maximum { get; private set; } = 100;
    private long _last;
    private string _selection = "";
    public void Update(IReadOnlyList<MonitorSample> samples, int range, int mask)
    {
        var metrics = ResourceCharts.Metrics(mask);
        var values = samples.SelectMany(s => metrics.Select(m => SensorPresentation.Value(s, m)))
            .Where(v => v is not null).Select(v => v!.Value).ToArray();
        var min = values.Length == 0 ? 0 : Math.Max(0, Math.Floor((values.Min() - 3) / 10) * 10);
        var max = values.Length == 0 ? 100 : Math.Ceiling((values.Max() + 3) / 10) * 10;
        var selection = $"{range}/{mask}/" + string.Join('/', metrics.Select(m => samples.LastOrDefault(s => SensorPresentation.Value(s, m) is not null) is { } last ? SensorPresentation.Identity(last, m) : ""));
        var stamp = samples.LastOrDefault()?.MonotonicTimestamp ?? 0;
        if (_selection != selection || _last == 0 || stamp < _last) { Minimum = min; Maximum = max; _last = stamp; }
        else
        {
            Minimum = Math.Min(Minimum, min); Maximum = Math.Max(Maximum, max);
            if ((stamp - _last) / (double)Stopwatch.Frequency >= 5)
            { Minimum = Math.Min(min, Minimum + 10); Maximum = Math.Max(max, Maximum - 10); _last = stamp; }
        }
        _selection = selection;
    }
}

public sealed partial class CpuChart
{
    public bool SensorsEnabled { get; set; }
    public bool Fahrenheit { get; set; }
    private readonly TemperatureScale _temperatureScale = new();
    private bool HasTemperatureOverlay => SensorsEnabled && Mode == ResourceChartMode.Focus && FocusMetric is 0 or 3 or 4 or 5;
    private string TemperatureDescription(MonitorSample sample) => !SensorsEnabled && Mode != ResourceChartMode.Temperatures ? "" : "\n" +
        string.Join(" · ", new[] { 0, 4, 3, 5 }.Select(m => UiText.Get(ResourceCharts.Names[m]) + " " + SensorPresentation.Temperature(SensorPresentation.Value(sample, m), Fahrenheit))) +
        (sample.Resources.CpuTemperature is { } cpu ? "\n" + UiText.Get(cpu.SensorName) + " · " + cpu.Source : "") +
        (ThermalMetrics.Gpu(sample.Resources) is { } gpu ? "\n" + UiText.Get(gpu.Name) + " · " + gpu.Source : "");
    private IEnumerable<string> FocusTemperatureLabels() => Enumerable.Range(0, 3).Select(tick =>
        SensorPresentation.TemperatureAxis(_temperatureScale.Maximum -
            (_temperatureScale.Maximum - _temperatureScale.Minimum) * tick / 2, Fahrenheit));
    // WinMon leaves 8px before the labels and 5px after the widest one.
    private double FocusTemperatureAxisWidth() =>
        Math.Ceiling(FocusTemperatureLabels().Max(label => Text(label, AxisBrush).Width) + 13);
    private void DrawTemperatureOverlay(DrawingContext context, Rect plot)
    {
        var brush = this.TryFindResource("TemperatureStroke", out var resource) && resource is IBrush found ? found : Brushes.Orchid;
        var pen = new Pen(brush, 1);
        var min = _temperatureScale.Minimum;
        var max = _temperatureScale.Maximum;
        Point? previous = null;
        MonitorSample? prior = null;
        using (context.PushClip(plot))
        {
            foreach (var sample in _visible)
            {
                if (SensorPresentation.Value(sample, FocusMetric) is not { } value) { previous = null; prior = null; continue; }
                var point = new Point(X(sample.MonotonicTimestamp, plot), plot.Bottom - plot.Height * Math.Clamp((value - min) / Math.Max(1, max - min), 0, 1));
                if (previous is { } p && prior is not null && SensorPresentation.Identity(prior, FocusMetric) == SensorPresentation.Identity(sample, FocusMetric) &&
                    (sample.MonotonicTimestamp - prior.MonotonicTimestamp) / (double)Stopwatch.Frequency <= 2.5)
                    context.DrawLine(pen, p, point);
                else context.DrawEllipse(brush, null, point, 1.5, 1.5);
                if (SelectedTimestamp == sample.MonotonicTimestamp) context.DrawEllipse(SelectionFill, new Pen(brush, 2), point, 3.5, 3.5);
                previous = point; prior = sample;
            }
        }
        var tick = 0;
        foreach (var label in FocusTemperatureLabels())
        {
            Label(context, label, new(plot.Right + 8, plot.Top + plot.Height * tick / 2 - 7), AxisBrush);
            tick++;
        }
        var legendRight = plot.Right - 6;
        var legendWidth = Text(UiText.Get("Temperature"), brush).Width;
        context.DrawLine(pen, new(legendRight - legendWidth - 22, plot.Top + 11), new(legendRight - legendWidth - 6, plot.Top + 11));
        Label(context, UiText.Get("Temperature"), new(legendRight, plot.Top + 4), brush, true);
    }
}

using Avalonia;
using Avalonia.Media;
using MonCore.Monitoring;

namespace MacMon;

/// <summary>Focus readings use native counter meanings; Windows commit and dedicated VRAM are not inferred on macOS.</summary>
public static class FocusChartData
{
    public static double? Kernel(MonitorSample sample) => !sample.IsGap && sample.TotalCpuPercent is >= 0 and <= 100 &&
        sample.Resources.CpuKernelPercent is >= 0 and <= 100 and var kernel && kernel <= sample.TotalCpuPercent ? kernel : null;
    public static double? Send(MonitorSample sample) => sample.IsGap ? null : Valid(sample.Resources.SendBytesPerSecond);
    public static double? Disk(MonitorSample sample, int metric, bool write)
    {
        if (sample.IsGap || metric is not (3 or 5)) return null;
        var r = sample.Resources;
        if (ResourceCharts.LegacyDisk(r) && metric == 5) return null;
        var secondary = metric == 5 || ResourceCharts.LegacyDisk(r);
        return Valid(secondary ? write ? r.SecondaryDiskWriteBytesPerSecond : r.SecondaryDiskReadBytesPerSecond
            : write ? r.DiskWriteBytesPerSecond : r.DiskReadBytesPerSecond);
    }
    public static double? Latency(MonitorSample sample, int metric) => sample.IsGap || metric is not (3 or 5) ||
        ResourceCharts.LegacyDisk(sample.Resources) ? null :
        Valid((metric == 5 ? sample.Resources.SecondaryDiskResponseSeconds : sample.Resources.DiskResponseSeconds) * 1000);
    private static double? Valid(double? value) => value is >= 0 && double.IsFinite(value.Value) ? value : null;
    public static double NiceMaximum(double value, double minimum)
    {
        var peak = Math.Max(minimum, double.IsFinite(value) ? value : minimum);
        var magnitude = Math.Pow(10, Math.Floor(Math.Log10(peak)));
        var n = peak / magnitude;
        var rounded = magnitude * (n <= 1 ? 1 : n <= 2 ? 2 : n <= 5 ? 5 : 10);
        return double.IsFinite(rounded) ? rounded : peak;
    }
    public static double NetworkMaximum(IEnumerable<MonitorSample> samples)
    {
        var peak = 0d;
        foreach (var sample in samples)
            peak = Math.Max(peak, Math.Max(ResourceCharts.Value(sample, 2) ?? 0, Send(sample) ?? 0));
        return ResourceGaugeHistory.NetworkMaximum(peak);
    }
}

public sealed partial class CpuChart
{
    private double _diskIoMaximum = 1, _diskLatencyMaximum = 1;
    private void UpdateFocusScales()
    {
        if (Mode != ResourceChartMode.Focus) return;
        if (FocusMetric == 2) _maxima[2] = FocusChartData.NetworkMaximum(_visible);
        if (FocusMetric is not (3 or 5)) return;
        var rate = 0d; var latency = 0d;
        foreach (var sample in _visible)
        {
            rate = Math.Max(rate, Math.Max(FocusChartData.Disk(sample, FocusMetric, false) ?? 0,
                FocusChartData.Disk(sample, FocusMetric, true) ?? 0));
            latency = Math.Max(latency, FocusChartData.Latency(sample, FocusMetric) ?? 0);
        }
        _diskIoMaximum = FocusChartData.NiceMaximum(rate, 100000);
        _diskLatencyMaximum = FocusChartData.NiceMaximum(latency, 1);
    }
    private string DetailScale(ChartPanel panel) => panel.Detail switch
    {
        ChartDetail.DiskIo => "0–" + ResourceGaugeHistory.Rate(_diskIoMaximum),
        ChartDetail.DiskLatency => $"0–{_diskLatencyMaximum:0.#} ms",
        _ => ResourceCharts.Scale(panel.Metrics[0], Maximum(panel.Metrics[0]))
    };
    private void DrawFocusDetails(DrawingContext context, ChartPanel panel, Rect plot)
    {
        var metric = panel.Metrics[0];
        if (metric == 0)
        {
            DrawSeries(context, plot, metric, true, reading: FocusChartData.Kernel, fillOpacity: .22);
            DrawSeries(context, plot, metric, reading: FocusChartData.Kernel, dash: DashStyle.Dot);
        }
        else if (metric == 2)
            DrawSeries(context, plot, metric, reading: FocusChartData.Send, dash: DashStyle.Dash);
    }
    private void DrawDiskDetail(DrawingContext context, ChartPanel panel, Rect plot)
    {
        var metric = panel.Metrics[0];
        if (panel.Detail == ChartDetail.DiskIo)
        {
            DrawSeries(context, plot, metric, reading: s => FocusChartData.Disk(s, metric, false), maximum: _diskIoMaximum);
            DrawSeries(context, plot, metric, reading: s => FocusChartData.Disk(s, metric, true), maximum: _diskIoMaximum, dash: DashStyle.Dash);
        }
        else
            DrawSeries(context, plot, metric, reading: s => FocusChartData.Latency(s, metric), maximum: _diskLatencyMaximum);
    }
    private void DrawFocusLegend(DrawingContext context, ChartPanel panel, Rect plot)
    {
        if (panel.SideLabel) return;
        var metric = panel.Metrics[0];
        var labels = metric is 3 or 5 ? new[] { "Read", "Write" } :
            metric == 0 ? new[] { "CPU", "System" } : metric == 2 ? new[] { "Receive/s", "Send/s" } : [];
        if (labels.Length == 0 || plot.Width < 180 || plot.Height < 32) return;
        var x = plot.Left + 6;
        for (var i = 0; i < labels.Length; i++)
        {
            var label = UiText.Get(labels[i]);
            var width = Text(label, Brush(metric)).Width;
            context.DrawLine(new Pen(Brush(metric), 1.7, i == 1 ? metric == 0 ? DashStyle.Dot : DashStyle.Dash : null),
                new(x, plot.Top + 11), new(x + 16, plot.Top + 11));
            Label(context, label, new(x + 22, plot.Top + 4), Brush(metric));
            x += width + 34;
        }
    }
}

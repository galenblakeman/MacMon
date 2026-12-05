using Avalonia;
using MonCore.Monitoring;

namespace MacMon;

public enum ResourceChartMode { Overlay, SmallMultiples, Heatmap, Focus, LogicalProcessors, Temperatures }
public enum ChartDetail { None, DiskIo, DiskLatency }
public sealed record ChartPanel(Rect Bounds, int[] Metrics, bool SideLabel = false, double LabelWidth = 0, int? ProcessorIndex = null,
    ChartDetail Detail = ChartDetail.None);

/// <summary>Shared chart semantics: disk activity uses the gauge's fixed percentage scale; network uses throughput.</summary>
public static class ResourceCharts
{
    public static readonly string[] Names = ["CPU", "Memory", "Network", "Disk", "GPU", "Disk 2"];
    public static bool IsPercent(int metric) => ResourceGaugeHistory.IsPercent(metric);
    public static int[] Metrics(int mask) => new[] { 0, 1, 3, 5, 2, 4 }.Where(i => (mask & (1 << i)) != 0).ToArray();
    public static int Focus(int mask, int focus) => Metrics(mask).Contains(focus) ? focus : Metrics(mask).FirstOrDefault();
    public static double? Value(MonitorSample sample, int metric)
    {
        if (sample.IsGap && metric != 1) return null;
        var r = sample.Resources;
        double? value = metric switch
        {
            0 => sample.TotalCpuPercent, 1 => r.MemoryPercent,
            2 => r.ReceiveBytesPerSecond,
            3 => r.DiskActivePercent, 5 => r.SecondaryDiskActivePercent,
            4 => r.GpuPercent, _ => null
        };
        return value is { } n && double.IsFinite(n) && n >= 0 ? Math.Min(n, IsPercent(metric) ? 100 : double.MaxValue) : null;
    }
    // Before physical-disk selection, MacMon stored aggregate activity in secondary
    // fields and the data-volume path in DiskName. Preserve those saved histories.
    public static bool LegacyDisk(ResourceSample r) => (r.DiskName.Length == 0 || r.DiskName.StartsWith('/')) &&
        r.DiskReadBytesPerSecond is null && r.DiskWriteBytesPerSecond is null;
    public static double? DiskRate(ResourceSample r, bool second) => LegacyDisk(r)
        ? second ? null : r.SecondaryDiskReadBytesPerSecond + r.SecondaryDiskWriteBytesPerSecond
        : second ? r.SecondaryDiskReadBytesPerSecond + r.SecondaryDiskWriteBytesPerSecond : r.DiskReadBytesPerSecond + r.DiskWriteBytesPerSecond;
    public static double Maximum(IReadOnlyList<MonitorSample> samples, int rangeSeconds, int metric)
    {
        if (IsPercent(metric)) return 100;
        var peak = HistoryInspection.VisibleSamples(samples, rangeSeconds).Select(s => Value(s, metric) ?? 0).DefaultIfEmpty().Max();
        if (metric != 2) return ResourceGaugeHistory.RateMaximum(peak);
        return NetworkMaximum(peak);
    }
    public static string Reading(MonitorSample sample, int metric) => Value(sample, metric) is not { } value ? "—" :
        IsPercent(metric) ? $"{value:F1}%" : metric == 2 ? ResourceGaugeHistory.NetworkRate(value) : ResourceGaugeHistory.Rate(value);
    public static string Describe(MonitorSample sample) => $"{sample.Timestamp:HH:mm:ss zzz} · " +
        string.Join(" · ", Enumerable.Range(0, Names.Length).Select(i => $"{UiText.Get(Names[i])} {Reading(sample, i)}")) + (sample.IsGap ? UiText.Get(" · interval gap") : "");
    public static string Scale(int metric, double maximum) => IsPercent(metric) ? "0–100%" : $"0–{(metric == 2 ? RateLabel(maximum) : ResourceGaugeHistory.Rate(maximum))}";
    public static string AxisLabel(int metric, double value)
    {
        if (IsPercent(metric)) return $"{value:0}%";
        if (metric != 2) return ResourceGaugeHistory.Rate(value);
        return RateLabel(value);
    }
    // WinMon RateText precision and minimum unit, with inputs kept in bytes per second.
    public static string RateLabel(double bytesPerSecond)
    {
        var (value, unit) = bytesPerSecond switch
        {
            >= 1e9 => (bytesPerSecond / 1e9, "GB/s"),
            >= 1e6 => (bytesPerSecond / 1e6, "MB/s"),
            _ => (bytesPerSecond / 1e3, "KB/s")
        };
        return $"{(value < 10 ? $"{value:0.##}" : value < 100 ? $"{value:0.#}" : $"{value:0}")} {unit}";
    }
    public static double NetworkMaximum(double peak) => FocusChartData.NiceMaximum(peak, 100_000);

    public static double[] TemperatureTicks(double minimum, double maximum, double height, int step = 10)
    {
        var span = maximum - minimum;
        if (span <= 0 || height < 18) return [maximum];
        var minimumStep = 18 * span / height;
        var tickStep = Math.Max(span > 120 ? 50 : span > 60 ? 20 : step,
            Math.Ceiling(minimumStep / step) * step);
        var ticks = new List<double> { maximum, minimum };
        for (var value = minimum + tickStep; value <= maximum - minimumStep; value += tickStep)
            ticks.Add(value);
        return ticks.ToArray();
    }
    public static string[] AxisLabels(int metric, double maximum, int divisions = 4) =>
        Enumerable.Range(0, divisions + 1).Select(i => AxisLabel(metric, maximum * (1 - i / (double)divisions))).ToArray();

    public static ChartPanel[] Panels(Size size, int mask, ResourceChartMode mode, int focus, double? labelWidth = null)
    {
        var metrics = Metrics(mask);
        if (metrics.Length == 0 || size.Width <= 0 || size.Height <= 0) return [];
        var gutter = labelWidth ?? (mode == ResourceChartMode.Overlay ? 39 : 92);
        if (mode == ResourceChartMode.Overlay) return [new(new(size), metrics, LabelWidth: gutter)];
        if (mode == ResourceChartMode.Focus)
        {
            var selected = Focus(mask, focus);
            var others = metrics.Where(i => i != selected).ToArray();
            var details = selected is 3 or 5 ? 2 : 0;
            if (others.Length == 0 && details == 0) return [new(new(size), [selected], LabelWidth: gutter)];
            var top = new ChartPanel(new(0, 0, size.Width, size.Height * .55), [selected], LabelWidth: gutter);
            // Disk detail lanes have twice the weight of context resource lanes, as in WinMon.
            var height = size.Height * .41 / (others.Length + details * 2);
            return [top,
                .. Enumerable.Range(0, details).Select(i => new ChartPanel(new(0, size.Height * .59 + i * height * 2,
                    size.Width, height * 2), [selected], true, gutter, Detail: i == 0 ? ChartDetail.DiskIo : ChartDetail.DiskLatency)),
                .. others.Select((metric, i) => new ChartPanel(new(0, size.Height * .59 + (details * 2 + i) * height,
                    size.Width, height), [metric], true, gutter))];
        }
        var laneHeight = size.Height / metrics.Length;
        return metrics.Select((metric, i) => new ChartPanel(new(0, i * laneHeight, size.Width, laneHeight), [metric], true, gutter)).ToArray();
    }
    public static ChartPanel[] ProcessorPanels(Size size, int count)
    {
        if (count is <= 0 or > 256 || size.Width <= 0 || size.Height <= 0) return [];
        var columns = Math.Min(count, Math.Max(1, (int)Math.Ceiling(Math.Sqrt(count * size.Width / Math.Max(1, size.Height) / 2))));
        var rows = (count + columns - 1) / columns;
        var width = size.Width / columns;
        var height = size.Height / rows;
        return Enumerable.Range(0, count).Select(index => new ChartPanel(new(index % columns * width,
            index / columns * height, width, height), [0], LabelWidth: 0, ProcessorIndex: index)).ToArray();
    }
    public static double? ProcessorValue(MonitorSample sample, int index) => sample.IsGap ||
        sample.LogicalProcessorPercents is not { } values || index < 0 || index >= values.Count ||
        values[index] is not { } value || !double.IsFinite(value) || value is < 0 or > 100 ? null : value;
    public static Rect Plot(ChartPanel panel)
    {
        if (panel.ProcessorIndex is not null)
            return new(panel.Bounds.X + 4, panel.Bounds.Y + Math.Min(23, panel.Bounds.Height * .45),
                Math.Max(0, panel.Bounds.Width - 8), Math.Max(0, panel.Bounds.Height - Math.Min(23, panel.Bounds.Height * .45) - 4));
        var inset = panel.SideLabel ? 3 : 8;
        return new(panel.Bounds.X + panel.LabelWidth, panel.Bounds.Y + inset,
            Math.Max(0, panel.Bounds.Width - panel.LabelWidth - 2), Math.Max(0, panel.Bounds.Height - inset * 2));
    }
}

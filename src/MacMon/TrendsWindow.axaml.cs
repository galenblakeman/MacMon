using Avalonia.Input.Platform;
using Avalonia.Controls;
using MonCore.Monitoring;

namespace MacMon;

public sealed partial class TrendsWindow : Window
{
    private readonly ResourceTrendArchiveState? _state;
    private readonly string? _notice;
    private readonly bool _fahrenheit;
    internal static readonly ResourceTrendMetric[] Metrics = [ResourceTrendMetric.Cpu, ResourceTrendMetric.MemoryBytes,
        ResourceTrendMetric.MemoryPercent, ResourceTrendMetric.PrimaryDiskActive, ResourceTrendMetric.PrimaryDiskRead,
        ResourceTrendMetric.PrimaryDiskWrite, ResourceTrendMetric.SecondaryDiskActive, ResourceTrendMetric.SecondaryDiskRead,
        ResourceTrendMetric.SecondaryDiskWrite, ResourceTrendMetric.Receive, ResourceTrendMetric.Send, ResourceTrendMetric.Gpu, ResourceTrendMetric.CpuTemperature, ResourceTrendMetric.GpuTemperature, ResourceTrendMetric.PrimaryDiskTemperature, ResourceTrendMetric.SecondaryDiskTemperature];
    private static readonly string[] Labels = ["CPU", "Memory", "Memory %", "Disk activity", "Disk read", "Disk write",
        "Disk 2 activity", "Disk 2 read", "Disk 2 write", "Receive", "Send", "GPU", "CPU temperature", "GPU temperature", "Disk temperature", "Disk 2 temperature"];
    public TrendsWindow() : this(null) { }
    internal TrendsWindow(ResourceTrendArchiveState? state, string? notice = null, bool fahrenheit = false)
    {
        InitializeComponent(); _state = state; _notice = notice; _fahrenheit = fahrenheit;
        TrendMetric.ItemsSource = Labels.Select(UiText.Get).ToArray(); TrendMetric.SelectedIndex = 0;
        TrendRange.ItemsSource = new[] { UiText.Get("24 hours"), UiText.Get("7 days") }; TrendRange.SelectedIndex = 0;
        TrendMetric.SelectionChanged += (_, _) => Refresh(); TrendRange.SelectionChanged += (_, _) => Refresh();
        CopyTrends.Click += async (_, _) => { if (Clipboard is { } clipboard) await clipboard.SetTextAsync(TrendCoverage.Text + "\n" + TrendDetails.Text); };
        Refresh();
    }
    private void Refresh()
    {
        var metric = Metrics[Math.Clamp(TrendMetric.SelectedIndex, 0, Metrics.Length - 1)];
        var end = _state?.EndUtc ?? DateTimeOffset.UtcNow;
        var start = end.AddDays(TrendRange.SelectedIndex == 1 ? -7 : -1);
        var buckets = (_state?.Buckets ?? []).Where(b => b.StartUtc >= start && b.StartUtc <= end).ToArray();
        var values = buckets.Where(b => b.Values.TryGetValue(metric, out var v) && v.Average is not null)
            .Select(b => b.Values[metric]).ToArray();
        var thermal = ResourceTrendArchive.IsTemperature(metric);
        var units = thermal ? (_fahrenheit ? "°F" : "°C") : metric == ResourceTrendMetric.MemoryBytes ? "MiB" : metric is ResourceTrendMetric.PrimaryDiskRead or ResourceTrendMetric.PrimaryDiskWrite
            or ResourceTrendMetric.SecondaryDiskRead or ResourceTrendMetric.SecondaryDiskWrite or ResourceTrendMetric.Receive or ResourceTrendMetric.Send ? "MiB/s" : "%";
        var scale = units.StartsWith("MiB", StringComparison.Ordinal) ? 1d / 1048576 : 1;
        if (metric == ResourceTrendMetric.MemoryBytes)
        {
            var memory = TableUnits.MemoryScale(values.Select(v => v.Maximum).DefaultIfEmpty().Max());
            units = memory.Unit;
            scale = 1 / memory.Divisor;
        }
        TrendCoverage.Text = _notice ?? UiText.Format("{0:g} – {1:g} · {2:N0} seconds observed · {3}",
            start.ToLocalTime(), end.ToLocalTime(), values.Sum(v => v.ObservedSeconds), units);
        Plot.Set(buckets, metric, start, end, scale, thermal && _fahrenheit);
        double Display(double value) => thermal && _fahrenheit ? value * 9 / 5 + 32 : value * scale;
        TrendDetails.Text = UiText.Get(thermal ? "Minute / Maximum / Peak / Observed / Source / Gap" : "Minute / Average / Peak / Observed / Source / Gap") + "\n" + string.Join("\n", buckets.Reverse().Where(b => b.Values.ContainsKey(metric)).Select(b =>
        {
            var v = b.Values[metric];
            return $"{b.StartUtc.ToLocalTime():g}\t{(v.Average is { } avg ? Display(avg).ToString("F2") : "—")}\t{Display(v.Maximum):F2} {units}\t{v.ObservedSeconds:F1}s\t{v.DeviceLabel}\t{UiText.Get(v.Break switch { ResourceTrendBreak.ResourceChanged => "Source changed", ResourceTrendBreak.ClockChanged => "Clock changed", ResourceTrendBreak.CollectionRestart => "Collection restarted", _ => "—" })}";
        }));
        if (metric is ResourceTrendMetric.Receive or ResourceTrendMetric.Send)
            TrendDetails.Text += "\n\n" + string.Join("\n", buckets.Where(b => b.NetworkProbes is { Length: > 0 }).Reverse().Select(NetworkInvestigation.Minute));
        CopyTrends.IsEnabled = values.Length > 0 || metric is ResourceTrendMetric.Receive or ResourceTrendMetric.Send && buckets.Any(b => b.NetworkProbes is { Length: > 0 });
    }
}

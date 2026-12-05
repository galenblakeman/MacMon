using Avalonia.Input.Platform;
using Avalonia.Controls;
using Avalonia.Input;
using MonCore.Monitoring;

namespace MacMon;

public sealed partial class TrendsView : UserControl
{
    private ResourceTrendArchiveState? _state;
    private string? _notice;
    private bool _fahrenheit;
    internal static readonly ResourceTrendMetric[] Metrics = [ResourceTrendMetric.Cpu, ResourceTrendMetric.MemoryBytes,
        ResourceTrendMetric.MemoryPercent, ResourceTrendMetric.PrimaryDiskActive, ResourceTrendMetric.PrimaryDiskRead,
        ResourceTrendMetric.PrimaryDiskWrite, ResourceTrendMetric.SecondaryDiskActive, ResourceTrendMetric.SecondaryDiskRead,
        ResourceTrendMetric.SecondaryDiskWrite, ResourceTrendMetric.Receive, ResourceTrendMetric.Send, ResourceTrendMetric.Gpu, ResourceTrendMetric.CpuTemperature, ResourceTrendMetric.GpuTemperature, ResourceTrendMetric.PrimaryDiskTemperature, ResourceTrendMetric.SecondaryDiskTemperature];
    private static readonly string[] Labels = ["CPU", "Memory", "Memory %", "Disk activity", "Disk read", "Disk write",
        "Disk 2 activity", "Disk 2 read", "Disk 2 write", "Receive", "Send", "GPU", "CPU temperature", "GPU temperature", "Disk temperature", "Disk 2 temperature"];
    internal ResourceTrendBucket? Selection => Plot.Selection;
    internal ResourceTrendMetric SelectedMetric => Metrics[Math.Clamp(TrendMetric.SelectedIndex, 0, Metrics.Length - 1)];
    internal event Action? SelectionChanged;
    internal event Action? DetailRequested;
    private ResourceTrendBucket[] _buckets = [];
    private string _units = "%";
    private double _scale = 1;
    internal void ConfigureDetail(bool available)
    { OpenTrendDetail.IsVisible = true; OpenTrendDetail.IsEnabled = available; }
    internal void DetailNotice(string? text) => TrendDetailNotice.Text = text;
    private string Display(double value) => (ResourceTrendArchive.IsTemperature(SelectedMetric) && _fahrenheit
        ? value * 9 / 5 + 32 : value * _scale).ToString("F2") + " " + _units;
    private void SelectMinute()
    {
        var index = Array.IndexOf(_buckets, Selection);
        TrendPrevious.IsEnabled = index > 0; TrendNext.IsEnabled = index >= 0 && index < _buckets.Length - 1;
        TrendDetailNotice.Text = "";
        TrendSelection.Text = Selection is { } bucket
            ? UiText.Format("Selected minute: {0:G} – {1:T}", bucket.StartUtc.ToLocalTime(), bucket.StartUtc.AddMinutes(1).ToLocalTime()) + $" ({bucket.StartUtc.ToLocalTime():zzz})" +
                (bucket.Values.GetValueOrDefault(SelectedMetric) is { Average: { } average } value
                    ? "\n" + UiText.Format(ResourceTrendArchive.IsTemperature(SelectedMetric) ? "Maximum: {0} · Peak: {1} · Observed: {2:F1}s" : "Average: {0} · Peak: {1} · Observed: {2:F1}s", Display(average), Display(value.Maximum), value.ObservedSeconds) +
                        (value.PeakUtcTicks is { } ticks ? " · " + new DateTimeOffset(ticks, TimeSpan.Zero).ToLocalTime().ToString("T") : "") +
                        (value.DeviceLabel.Length > 0 ? " · " + value.DeviceLabel : "")
                    : "\n" + UiText.Get("Unavailable"))
            : UiText.Get("No retained observations");
        SelectionChanged?.Invoke();
    }
    public TrendsView()
    {
        InitializeComponent();
        Plot.SelectionChanged += _ => SelectMinute();
        TrendPrevious.Click += (_, _) => Plot.Move(-1); TrendNext.Click += (_, _) => Plot.Move(1);
        OpenTrendDetail.Click += (_, _) => DetailRequested?.Invoke();
        Plot.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter || !OpenTrendDetail.IsVisible || !OpenTrendDetail.IsEnabled) return;
            e.Handled = true; DetailRequested?.Invoke();
        };
        TrendMetric.ItemsSource = Labels.Select(UiText.Get).ToArray(); TrendMetric.SelectedIndex = 0;
        TrendRange.ItemsSource = new[] { UiText.Get("24 hours"), UiText.Get("7 days") }; TrendRange.SelectedIndex = 0;
        TrendMetric.SelectionChanged += (_, _) => Refresh(); TrendRange.SelectionChanged += (_, _) => Refresh();
        CopyTrends.Click += async (_, _) => { if (TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard) await clipboard.SetTextAsync(TrendCoverage.Text + "\n" + TrendSelection.Text + "\n" + TrendDetails.Text); };
        Refresh();
    }
    internal void Update(ResourceTrendArchiveState? state, string? notice, bool fahrenheit)
    {
        _state = state; _notice = notice; _fahrenheit = fahrenheit;
        Refresh();
    }
    private void Refresh()
    {
        var metric = Metrics[Math.Clamp(TrendMetric.SelectedIndex, 0, Metrics.Length - 1)];
        var end = _state?.EndUtc ?? DateTimeOffset.UtcNow;
        var start = end.AddDays(TrendRange.SelectedIndex == 1 ? -7 : -1);
        var buckets = (_state?.Buckets ?? []).Where(b => b.StartUtc >= start && b.StartUtc <= end).OrderBy(b => b.StartUtc).ToArray();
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
        _buckets = buckets; _units = units; _scale = scale;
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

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
        if (Selection is { } bucket)
        {
            TrendSelection.Text = UiText.Format("Selected minute: {0:G} – {1:T}", bucket.StartUtc.ToLocalTime(), bucket.StartUtc.AddMinutes(1).ToLocalTime()) +
                $" ({bucket.StartUtc.ToLocalTime():zzz})" +
                (_state is { } state && state.EndUtc > bucket.StartUtc && state.EndUtc < bucket.StartUtc.AddMinutes(1) ? " · " + UiText.Get("Minute in progress") : "");
            TrendSelection.Text += SelectedMetric == ResourceTrendMetric.Receive
                ? "\n" + UiText.Get("Receive") + ": " + MinuteReading(bucket, ResourceTrendMetric.Receive) +
                  "\n" + UiText.Get("Send") + ": " + MinuteReading(bucket, ResourceTrendMetric.Send)
                : "\n" + MinuteReading(bucket, SelectedMetric);
            var supplement = RelatedReadings(bucket);
            if (supplement.Length > 0) TrendSelection.Text += "\n" + supplement;
        }
        else TrendSelection.Text = UiText.Get("No retained observations");
        PresentMinuteProbes();
        SelectionChanged?.Invoke();
    }
    private static string BreakLabel(ResourceTrendBreak reason) => reason switch
    {
        ResourceTrendBreak.ResourceChanged => UiText.Get("Source changed"),
        ResourceTrendBreak.ClockChanged => UiText.Get("Clock changed"),
        ResourceTrendBreak.CollectionRestart => UiText.Get("Collection restarted"),
        _ => ""
    };
    private string MinuteReading(ResourceTrendBucket bucket, ResourceTrendMetric metric)
    {
        var value = bucket.Values.GetValueOrDefault(metric);
        var text = value is { Average: { } average }
            ? UiText.Format(ResourceTrendArchive.IsTemperature(metric) ? "Maximum: {0} · Peak: {1} · Observed: {2:F1}s" : "Average: {0} · Peak: {1} · Observed: {2:F1}s",
                Display(average), Display(value.Maximum), value.ObservedSeconds) +
                (value.PeakUtcTicks is { } ticks ? " · " + new DateTimeOffset(ticks, TimeSpan.Zero).ToLocalTime().ToString("T") : "")
            : UiText.Get("Unavailable");
        if (value is not null)
        {
            if (value.DeviceLabel.Length > 0) text += " · " + value.DeviceLabel;
            if (value.Break != ResourceTrendBreak.None) text += " · " + BreakLabel(value.Break);
        }
        return text;
    }
    private string RelatedReadings(ResourceTrendBucket bucket)
    {
        string Related(ResourceTrendMetric metric, string label, bool percent = false)
        {
            var value = bucket.Values.GetValueOrDefault(metric);
            var selected = bucket.Values.GetValueOrDefault(SelectedMetric);
            var sameSource = selected is null || value is null || selected.DeviceId.Length == 0 || value.DeviceId.Length == 0 || selected.DeviceId == value.DeviceId;
            var reading = sameSource && value?.Average is { } average
                ? percent ? average.ToString("F1") + "%" : TableUnits.IoRate(average)
                : UiText.Get("Unavailable");
            return UiText.Get(label) + ": " + reading + (value is { Break: not ResourceTrendBreak.None } ? " · " + BreakLabel(value.Break) : "");
        }
        return SelectedMetric switch
        {
            ResourceTrendMetric.MemoryBytes => Related(ResourceTrendMetric.MemoryPercent, "Memory %", true),
            ResourceTrendMetric.PrimaryDiskActive => Related(ResourceTrendMetric.PrimaryDiskRead, "Disk read") + " · " + Related(ResourceTrendMetric.PrimaryDiskWrite, "Disk write"),
            ResourceTrendMetric.SecondaryDiskActive => Related(ResourceTrendMetric.SecondaryDiskRead, "Disk 2 read") + " · " + Related(ResourceTrendMetric.SecondaryDiskWrite, "Disk 2 write"),
            _ => ""
        };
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
        CopyTrends.Click += async (_, _) => { if (TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard) await clipboard.SetTextAsync(TrendCoverage.Text + "\n" + TrendSelection.Text + "\n" + TrendProbeSummary.Text + "\n" + TrendDetails.Text); };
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
        var (units, scale) = TrendUnits(metric, values, _fahrenheit);
        SetCoverage(buckets, values, metric, start, end, units);
        TrendLegend.Text = TrendLegendText(metric);
        _buckets = buckets; _units = units; _scale = scale;
        Plot.Set(buckets, metric, start, end, scale, ResourceTrendArchive.IsTemperature(metric) && _fahrenheit);
        var series = metric == ResourceTrendMetric.Receive ? new[] { ResourceTrendMetric.Receive, ResourceTrendMetric.Send } : new[] { metric };
        TrendDetails.Text = TrendDetailsText(buckets, metric, series, units, scale, _fahrenheit);
        CopyTrends.IsEnabled = CanCopyTrends(buckets, metric, series);
    }

    private static (string Units, double Scale) TrendUnits(ResourceTrendMetric metric, ResourceTrendValue[] values, bool fahrenheit)
    {
        if (metric == ResourceTrendMetric.MemoryBytes)
        {
            var memory = TableUnits.MemoryScale(values.Select(v => v.Maximum).DefaultIfEmpty().Max());
            return (memory.Unit, 1 / memory.Divisor);
        }
        var units = ResourceTrendArchive.IsTemperature(metric) ? (fahrenheit ? "°F" : "°C") : IsDataRate(metric) ? "MiB/s" : "%";
        return (units, units.StartsWith("MiB", StringComparison.Ordinal) ? 1d / 1048576 : 1);
    }

    private static bool IsDataRate(ResourceTrendMetric metric) => metric is ResourceTrendMetric.PrimaryDiskRead or ResourceTrendMetric.PrimaryDiskWrite
        or ResourceTrendMetric.SecondaryDiskRead or ResourceTrendMetric.SecondaryDiskWrite or ResourceTrendMetric.Receive or ResourceTrendMetric.Send;

    private void SetCoverage(ResourceTrendBucket[] buckets, ResourceTrendValue[] values, ResourceTrendMetric metric,
        DateTimeOffset start, DateTimeOffset end, string units)
    {
        TrendCoverage.Text = _notice ?? UiText.Format("{0:g} – {1:g} · {2:N0} seconds observed · {3}",
            start.ToLocalTime(), end.ToLocalTime(), values.Sum(v => v.ObservedSeconds), units);
        if (metric == ResourceTrendMetric.Receive)
        {
            var receiveSeconds = buckets.Sum(b => b.Values.GetValueOrDefault(ResourceTrendMetric.Receive) is { Average: not null } value ? value.ObservedSeconds : 0);
            var sendSeconds = buckets.Sum(b => b.Values.GetValueOrDefault(ResourceTrendMetric.Send) is { Average: not null } value ? value.ObservedSeconds : 0);
            TrendCoverage.Text = UiText.Format("{0:g} – {1:g} · {2}", start.ToLocalTime(), end.ToLocalTime(), units) + "\n" +
                UiText.Format("Receive: {0:N0}s observed · Send: {1:N0}s observed", receiveSeconds, sendSeconds) +
                (string.IsNullOrEmpty(_notice) ? "" : "\n" + _notice);
        }
    }

    private static string TrendLegendText(ResourceTrendMetric metric) => UiText.Get(metric == ResourceTrendMetric.Receive
        ? "Receive (solid) · Send (dashed) · Minute ranges and peaks · Top marks: probe timeouts"
        : metric == ResourceTrendMetric.Send ? "Send (dashed) · Minute ranges and peaks · Top marks: probe timeouts"
        : "Minute averages and peaks. Gaps and source changes are not connected; missing time is excluded. This is a frozen archive snapshot.");

    private static string TrendDetailsText(ResourceTrendBucket[] buckets, ResourceTrendMetric metric, ResourceTrendMetric[] series,
        string units, double scale, bool fahrenheit)
    {
        var thermal = ResourceTrendArchive.IsTemperature(metric);
        var text = UiText.Get(thermal ? "Minute / Maximum / Peak / Observed / Source / Gap" : "Minute / Average / Peak / Observed / Source / Gap") + "\n" +
            string.Join("\n", buckets.Reverse().SelectMany(bucket => series.Where(bucket.Values.ContainsKey)
                .Select(direction => TrendDetailLine(bucket, direction, metric == ResourceTrendMetric.Receive, units, scale, thermal && fahrenheit))));
        if (metric is ResourceTrendMetric.Receive or ResourceTrendMetric.Send)
            text += "\n\n" + string.Join("\n", buckets.Where(bucket => bucket.NetworkProbes is { Length: > 0 }).Reverse().Select(NetworkInvestigation.Minute));
        return text;
    }

    private static string TrendDetailLine(ResourceTrendBucket bucket, ResourceTrendMetric direction, bool includeDirection,
        string units, double scale, bool fahrenheit)
    {
        var value = bucket.Values[direction];
        double DisplayValue(double reading) => fahrenheit ? reading * 9 / 5 + 32 : reading * scale;
        var label = includeDirection ? UiText.Get(direction == ResourceTrendMetric.Receive ? "Receive" : "Send") + "\t" : "";
        return label + $"{bucket.StartUtc.ToLocalTime():g}\t{(value.Average is { } average ? DisplayValue(average).ToString("F2") : "—")}\t{DisplayValue(value.Maximum):F2} {units}\t{value.ObservedSeconds:F1}s\t{value.DeviceLabel}\t{UiText.Get(value.Break switch { ResourceTrendBreak.ResourceChanged => "Source changed", ResourceTrendBreak.ClockChanged => "Clock changed", ResourceTrendBreak.CollectionRestart => "Collection restarted", _ => "—" })}";
    }

    private static bool CanCopyTrends(ResourceTrendBucket[] buckets, ResourceTrendMetric metric, ResourceTrendMetric[] series) =>
        buckets.Any(bucket => series.Any(bucket.Values.ContainsKey)) ||
        metric is ResourceTrendMetric.Receive or ResourceTrendMetric.Send && buckets.Any(bucket => bucket.NetworkProbes is { Length: > 0 });
    private void PresentMinuteProbes()
    {
        TrendProbeDetails.IsVisible = SelectedMetric is ResourceTrendMetric.Receive or ResourceTrendMetric.Send && Selection is not null;
        TrendProbeSummary.Text = TrendProbeDetails.IsVisible && Selection is { } probeBucket
            ? probeBucket.NetworkProbes is { Length: > 0 } ? NetworkInvestigation.Minute(probeBucket) : UiText.Get("No probes recorded for this minute.") : "";
        if (TrendProbeDetails.IsVisible && Selection?.NetworkProbes?.Any(probe => probe.Timeouts > 0) == true)
            TrendProbeSummary.Text += "\n" + UiText.Get("Timed out; ICMP may be filtered");
    }
}

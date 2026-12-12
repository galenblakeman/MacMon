using System.Diagnostics;
using MonCore.Monitoring;

namespace MacMon;

public sealed record GaugeReading(double? Value, double? Peak, double Maximum, string Text, string Scale)
{
    public int WindowSeconds { get; init; } = 120;
    public string? NativePeak { get; init; }
    public DateTimeOffset? PeakTimestamp { get; init; }
    public double? PeakAgeSeconds { get; init; }
    public string PeakText => NativePeak ?? (Peak is { } value ? Maximum == 100 ? $"{value:F1}%" : ResourceGaugeHistory.NetworkRate(value) : "—");
    public static GaugeReading Empty { get; } = new(null, null, 100, "—", "Unavailable");
}

/// <summary>Only fresh samples enter this window; independent of persisted or inspected history.</summary>
public sealed class ResourceGaugeHistory
{
    private sealed record Observation(long Time, DateTimeOffset Timestamp, double?[] Values, string?[] Native);
    private readonly Queue<Observation> _samples = new();
    private int _windowSeconds = 120;
    public int WindowSeconds
    {
        get => _windowSeconds;
        set { _windowSeconds = value is 60 or 120 or 300 or 600 ? value : 120; Refresh(); }
    }
    private Observation? _latest;
    private string? _networkId;
    private string? _storageId;
    private string? _gpuId;
    private string? _secondDiskId;
    private long _last;
    public GaugeReading[] Readings { get; private set; } = Enumerable.Repeat(GaugeReading.Empty, ResourceCharts.Names.Length).ToArray();
    public void Observe(MonitorSample sample)
    {
        var r = sample.Resources;
        var now = sample.MonotonicTimestamp;
        if (now <= _last || (now - _last) / (double)Stopwatch.Frequency > 2.5) _samples.Clear();
        _last = now;
        var values = new[] { Valid(sample.TotalCpuPercent, 100), Valid(r.MemoryPercent, 100),
            Valid(r.ReceiveBytesPerSecond), Valid(sample.IsGap ? null : r.DiskActivePercent, 100), Valid(r.GpuPercent, 100), Valid(sample.IsGap ? null : r.SecondaryDiskActivePercent, 100) };
        // A baseline or source change starts a new activity interval, without retaining another device's peak.
        var primaryId = ResourceCharts.LegacyDisk(r) ? r.SecondaryDiskName : r.DiskName;
        ResetChangedSources(r, primaryId, values);
        string? Native(int metric) => metric switch
        {
            1 => r.UsedMemoryBytes is { } used ? TableUnits.Memory(used) : null,
            2 => values[2] is { } received ? NetworkRate(received) : null,
            3 or 5 => ResourceCharts.DiskRate(r, metric == 5) is { } rate ? Rate(rate) : null,
            4 => r.GpuMemoryUsedBytes is { } bytes ? TableUnits.Memory(bytes) : null,
            _ => null
        };
        _latest = new(now, sample.Timestamp, values, Enumerable.Range(0, values.Length).Select(Native).ToArray());
        _samples.Enqueue(_latest);
        while (_samples.Count > 1024 || _samples.TryPeek(out var first) && (now - first.Time) / (double)Stopwatch.Frequency > 600)
            _samples.Dequeue();
        Refresh();
    }
    private void Refresh()
    {
        if (_latest is not { } current) return;
        var values = current.Values;
        var peaks = new Observation?[values.Length];
        foreach (var entry in _samples)
        {
            if ((current.Time - entry.Time) / (double)Stopwatch.Frequency > WindowSeconds) continue;
            for (var index = 0; index < values.Length; index++)
                if (values[index] is not null && entry.Values[index] is { } candidate &&
                    (peaks[index] is not { } prior || candidate > prior.Values[index] ||
                        candidate == prior.Values[index] && entry.Time >= prior.Time))
                    peaks[index] = entry;
        }
        Readings = Enumerable.Range(0, ResourceCharts.Names.Length).Select(index =>
        {
            if (values[index] is not { } value) return GaugeReading.Empty with { WindowSeconds = WindowSeconds };
            var peakSample = peaks[index]!;
            var peak = peakSample.Values[index]!.Value;
            var maximum = IsPercent(index) ? 100 : index == 2 ? NetworkMaximum(peak) : RateMaximum(peak);
            return new GaugeReading(value, peak, maximum, IsPercent(index) ? $"{value:F1}%" : index == 2 ? NetworkRate(value) : Rate(value),
                IsPercent(index) ? "0–100%" : $"0–{(index == 2 ? NetworkRate(maximum) : Rate(maximum))}")
            {
                WindowSeconds = WindowSeconds, NativePeak = peakSample.Native[index], PeakTimestamp = peakSample.Timestamp,
                PeakAgeSeconds = (current.Time - peakSample.Time) / (double)Stopwatch.Frequency
            };
        }).ToArray();
    }
    public static bool IsPercent(int metric) => metric is 0 or 1 or 3 or 4 or 5;
    private static double? Valid(double? value, double maximum = double.MaxValue) =>
        value is { } number && double.IsFinite(number) && number >= 0 ? Math.Min(number, maximum) : null;
    private static double? Total(double? left, double? right) => Valid(left) is { } a && Valid(right) is { } b ? Valid(a + b) : null;
    public static double RateMaximum(double peak)
    {
        var scale = 1024d;
        while (scale < peak && scale < double.MaxValue / 2) scale *= 2;
        return Math.Max(peak, scale);
    }
    public static double NetworkMaximum(double bytesPerSecond)
    {
        var bits = Math.Max(bytesPerSecond * 8, 1_000_000);
        if (!double.IsFinite(bits)) return bytesPerSecond;
        var magnitude = Math.Pow(10, Math.Floor(Math.Log10(bits)));
        var step = bits / magnitude;
        return (step <= 1 ? 1 : step <= 2 ? 2 : step <= 5 ? 5 : 10) * magnitude / 8;
    }
    public static string NetworkScaleLabel(double maximum) => NetworkRate(maximum).Replace(" ", "");
    public static string Rate(double? value) => TableUnits.IoRate(value);
    public static string NetworkRate(double? value) => TableUnits.IoRate(value);
    public static string LinkSpeed(long bits) => bits >= 1_000_000_000 ? $"{bits / 1e9:F1} Gbps" : $"{bits / 1e6:F1} Mbps";
    private void ResetChangedSources(ResourceSample r, string primaryId, double?[] values)
    {
        foreach (var old in _samples)
        {
            if (_gpuId != r.GpuId || values[4] is null) old.Values[4] = null;
            if (_networkId != r.NetworkId || values[2] is null) old.Values[2] = null;
            if (_secondDiskId != r.SecondaryDiskName || values[5] is null) old.Values[5] = null;
            if (_storageId != primaryId || values[3] is null) old.Values[3] = null;
        }
        _gpuId = r.GpuId;
        _networkId = r.NetworkId; _storageId = primaryId; _secondDiskId = r.SecondaryDiskName;
    }
}

using System.Text.Json;
using MonCore.Monitoring;

namespace MacMon;

/// <summary>Connect minute trends to actual observations, never reconstructing process history.</summary>
internal static class HistoryTrendNavigation
{
    internal static CaptureMetric DetailMetric(ResourceTrendMetric metric) => metric switch
    {
        ResourceTrendMetric.MemoryBytes or ResourceTrendMetric.MemoryPercent => CaptureMetric.Memory,
        ResourceTrendMetric.PrimaryDiskActive or ResourceTrendMetric.PrimaryDiskRead or ResourceTrendMetric.PrimaryDiskWrite => CaptureMetric.PrimaryDisk,
        ResourceTrendMetric.SecondaryDiskActive or ResourceTrendMetric.SecondaryDiskRead or ResourceTrendMetric.SecondaryDiskWrite => CaptureMetric.SecondaryDisk,
        ResourceTrendMetric.Receive or ResourceTrendMetric.Send => CaptureMetric.Network,
        _ => Enum.TryParse<CaptureMetric>(metric.ToString(), out var result) ? result : CaptureMetric.Cpu
    };

    internal static double? Value(MonitorSample sample, ResourceTrendMetric metric) => sample.IsGap ? null : metric switch
    {
        ResourceTrendMetric.Cpu => sample.TotalCpuPercent,
        ResourceTrendMetric.MemoryBytes => sample.Resources.UsedMemoryBytes,
        ResourceTrendMetric.MemoryPercent => sample.Resources.MemoryPercent,
        ResourceTrendMetric.PrimaryDiskActive => sample.Resources.DiskActivePercent,
        ResourceTrendMetric.PrimaryDiskRead => sample.Resources.DiskReadBytesPerSecond,
        ResourceTrendMetric.PrimaryDiskWrite => sample.Resources.DiskWriteBytesPerSecond,
        ResourceTrendMetric.SecondaryDiskActive => sample.Resources.SecondaryDiskActivePercent,
        ResourceTrendMetric.SecondaryDiskRead => sample.Resources.SecondaryDiskReadBytesPerSecond,
        ResourceTrendMetric.SecondaryDiskWrite => sample.Resources.SecondaryDiskWriteBytesPerSecond,
        ResourceTrendMetric.Receive => sample.Resources.ReceiveBytesPerSecond,
        ResourceTrendMetric.Send => sample.Resources.SendBytesPerSecond,
        ResourceTrendMetric.Gpu => sample.Resources.GpuPercent,
        _ => ThermalMetrics.Value(DetailMetric(metric), sample.Resources)
    };

    private static string Device(MonitorSample sample, ResourceTrendMetric metric) => metric switch
    {
        ResourceTrendMetric.PrimaryDiskActive or ResourceTrendMetric.PrimaryDiskRead or ResourceTrendMetric.PrimaryDiskWrite => sample.Resources.DiskName,
        ResourceTrendMetric.SecondaryDiskActive or ResourceTrendMetric.SecondaryDiskRead or ResourceTrendMetric.SecondaryDiskWrite => sample.Resources.SecondaryDiskName,
        ResourceTrendMetric.Receive or ResourceTrendMetric.Send => sample.Resources.NetworkId,
        ResourceTrendMetric.Gpu => sample.Resources.GpuId,
        _ => ThermalMetrics.IsTemperature(DetailMetric(metric)) ? ThermalMetrics.Identity(DetailMetric(metric), sample.Resources) : ""
    };

    internal static ResourceTrendValue? KnownPeak(ResourceTrendBucket bucket, ResourceTrendMetric metric) =>
        bucket.Values.GetValueOrDefault(metric) is { Average: not null, PeakUtcTicks: not null } value ? value : null;

    internal static bool MatchesPeak(MonitorSample sample, ResourceTrendMetric metric, ResourceTrendValue peak) =>
        !sample.IsGap && sample.Timestamp.UtcTicks == peak.PeakUtcTicks && Value(sample, metric) == peak.Maximum &&
        (peak.DeviceId.Length == 0 || Device(sample, metric) == peak.DeviceId);

    internal static int DetailedIndex(IReadOnlyList<MonitorSample> samples, ResourceTrendBucket bucket, ResourceTrendMetric metric)
    {
        if (KnownPeak(bucket, metric) is { } peak)
            return Enumerable.Range(0, samples.Count).FirstOrDefault(index => MatchesPeak(samples[index], metric, peak), -1);
        // Older archives have no peak timestamp. Only use a real reading inside this minute.
        if (bucket.Values.GetValueOrDefault(metric) is not { Average: not null } value) return -1;
        return Enumerable.Range(0, samples.Count).Where(index => samples[index].Timestamp >= bucket.StartUtc &&
            samples[index].Timestamp < bucket.StartUtc.AddMinutes(1) && Value(samples[index], metric) is not null &&
            (value.DeviceId.Length == 0 || Device(samples[index], metric) == value.DeviceId))
            .OrderBy(index => Math.Abs((samples[index].Timestamp - bucket.StartUtc.AddSeconds(30)).Ticks)).FirstOrDefault(-1);
    }

    internal static IncidentRecording? FindIncident(IEnumerable<string> paths, ResourceTrendMetric metric,
        ResourceTrendValue peak, CancellationToken token, Func<string, IncidentRecording> load)
    {
        foreach (var path in paths.Take(200))
        {
            token.ThrowIfCancellationRequested();
            try
            {
                var recording = load(path);
                token.ThrowIfCancellationRequested();
                var index = Array.FindIndex(recording.Observations, observation => MatchesPeak(observation.Sample, metric, peak));
                if (index >= 0) return recording with { Metric = DetailMetric(metric), SelectedIndex = index };
            }
            catch (Exception ex) when (IsReadError(ex)) { /* A missing or invalid bundle cannot supply this peak. */ }
        }
        return null;
    }

    internal static bool IsReadError(Exception ex) => ex is IOException or UnauthorizedAccessException or
        InvalidDataException or JsonException or ArgumentException or NotSupportedException or OverflowException;
}

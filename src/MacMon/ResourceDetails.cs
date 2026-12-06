using MonCore.MacOS;
using MonCore.Monitoring;

namespace MacMon;

public enum ResourceMetric { Cpu, Memory, Network, Storage, Gpu, SecondDisk }
public sealed record ResourceDetailRow(string Label, string Value)
{
    public string? Help { get; init; }
    public bool FullWidth { get; init; }
    public bool IsPeak { get; init; }
}
public sealed record ResourceDetailSnapshot(string Title, string Status, string Definition, IReadOnlyList<ResourceDetailRow> Rows)
{
    public string DefinitionHelp { get; init; } = Definition;
    public string Heading { get; init; } = Title;
    public string Live { get; init; } = Status;
}

/// <summary>Supported live Mac measurements only. A null sample suppresses stale/restored values and metadata.</summary>
public static class ResourceDetails
{
    public static ResourceDetailSnapshot Create(ResourceMetric metric, MonitorSample? sample, MacMemorySnapshot? memory,
        GaugeReading reading, int logicalCores, MacVolumeSnapshot? volume = null, MacSensorSnapshot? sensors = null, bool fahrenheit = false, IReadOnlyList<MonitorSample>? history = null, MacGpuPowerSnapshot? gpuPower = null, MacDiskSensorSnapshot? diskSensors = null)
    {
        if (sample is null) { volume = null; memory = null; reading = GaugeReading.Empty; }
        var rows = new List<ResourceDetailRow> { new("Current", reading.Value is null ? "—" : reading.Text) };
        var definition = AddMetricDetails(rows, metric, sample, memory, logicalCores, volume, gpuPower);
        if (sensors is not null && sample is not null)
            SensorPresentation.AddDetails(rows, metric, sample, sensors, fahrenheit, history ?? [], diskSensors);
        AddPeaks(rows, metric, reading);
        return new(Title(metric), sample is null ? "Waiting for live readings…" : UiText.Interpolate($"Live · updated {sample.Timestamp:HH:mm:ss zzz}"), Introduction(metric), rows)
        {
            DefinitionHelp = definition,
            Heading = Heading(metric),
            Live = sample is null ? UiText.Get("Waiting for live readings…") : UiText.Get("Live")
        };
    }

    private static string AddMetricDetails(List<ResourceDetailRow> rows, ResourceMetric metric, MonitorSample? sample,
        MacMemorySnapshot? memory, int logicalCores, MacVolumeSnapshot? volume, MacGpuPowerSnapshot? gpuPower) => metric switch
    {
        ResourceMetric.Cpu => AddCpuDetails(rows, sample, logicalCores),
        ResourceMetric.Memory => AddMemoryDetails(rows, sample, memory),
        ResourceMetric.Network => AddNetworkDetails(rows, sample),
        ResourceMetric.Gpu => AddGpuDetails(rows, sample, gpuPower),
        ResourceMetric.Storage or ResourceMetric.SecondDisk => AddDiskDetails(rows, metric, sample, volume),
        _ => throw new ArgumentOutOfRangeException(nameof(metric))
    };

    private static string Introduction(ResourceMetric metric)
    {
        return metric switch
        {
            ResourceMetric.Cpu => UiText.Get("Share of total processor capacity."),
            ResourceMetric.Memory => UiText.Get("Estimated physical memory in use."),
            ResourceMetric.Network => UiText.Get("Download on the selected interface, in bytes/s."),
            ResourceMetric.Gpu => UiText.Get("Device-wide utilization of the selected GPU."),
            _ => UiText.Get("Estimated I/O activity, not space used.")
        };
    }

    private static string Heading(ResourceMetric metric) => metric switch
    { ResourceMetric.Cpu => "CPU", ResourceMetric.Gpu => "GPU", ResourceMetric.Storage => "Disk", ResourceMetric.SecondDisk => "Disk 2", _ => metric.ToString() };
    private static string Title(ResourceMetric metric) => metric switch
    { ResourceMetric.Cpu => "CPU details", ResourceMetric.Gpu => "GPU details", ResourceMetric.Storage => "Disk details", ResourceMetric.SecondDisk => "Disk 2 details", _ => $"{metric} details" };

    private static void AddPeaks(List<ResourceDetailRow> rows, ResourceMetric metric, GaugeReading reading)
    {
        var peakStart = rows.Count;
        rows.Add(new(UiText.Format("Peak · last {0} minutes", reading.WindowSeconds / 60), reading.PeakText));
        rows.Add(new(UiText.Get(metric is ResourceMetric.Storage or ResourceMetric.SecondDisk ? "Peak estimated I/O activity" : "Peak utilization"), reading.Maximum == 100 ? Percent(reading.Peak) : ResourceGaugeHistory.NetworkRate(reading.Peak)));
        if (reading.PeakTimestamp is { } peakTime)
            rows.Add(new("Peak time", UiText.Format("{0} · {1:F0} seconds ago", peakTime.ToLocalTime().ToString("HH:mm:ss zzz"), reading.PeakAgeSeconds ?? 0)));
        rows.Add(new("Gauge scale", reading.Value is null ? "—" : reading.Scale));
        for (var i = peakStart; i < rows.Count; i++) rows[i] = rows[i] with { IsPeak = true };
    }

    private static string AddCpuDetails(List<ResourceDetailRow> rows, MonitorSample? sample, int logicalCores)
    {
        var r = sample?.Resources;
        var definition = UiText.Get("CPU is a share of total machine capacity over the latest measured interval. Clock speed is an active-residency-weighted requested-state estimate from optional IOReport channels, not a hardware clock measurement. Enumerated processes include processes whose readings could not be obtained.");
        rows.AddRange([
            new("User CPU", UserCpu(sample)),
            new("System CPU", Percent(r?.CpuKernelPercent)),
            new("Clock estimate", ClockEstimate(r)),
            new("Logical cores", sample is not null && logicalCores > 0 ? logicalCores.ToString("N0") : "—"),
            new("Enumerated processes", r?.ProcessCount?.ToString("N0") ?? "—"),
            new("Measured interval", MeasuredInterval(sample))]);
        return definition;
    }

    private static string AddMemoryDetails(List<ResourceDetailRow> rows, MonitorSample? sample, MacMemorySnapshot? memory)
    {
        var r = sample?.Resources;
        var definition = UiText.Get("Physical usage is a macOS estimate. Available is its complement, not guaranteed allocatable RAM. Cached pages may be reclaimable. Pressure and compressed storage are live adapter metadata.");
        rows.AddRange([
            new("Used", Bytes(r?.UsedMemoryBytes)), new("Installed", Bytes(r?.TotalMemoryBytes)),
            new("Available estimate", Bytes(r?.AvailableMemoryBytes)), new("Cached", Bytes(r?.CachedBytes)),
            new("Compressed", Bytes(memory?.CompressedBytes)),
            new("Pressure", memory?.Pressure is "Normal" or "Warning" or "Critical" ? UiText.Get(memory.Pressure) : "—")]);
        return definition;
    }

    private static string AddNetworkDetails(List<ResourceDetailRow> rows, MonitorSample? sample)
    {
        var r = sample?.Resources;
        var definition = UiText.Get("The main reading is download on the selected interface, in bytes per second. Upload is shown separately. The adaptive gauge scale is not link speed or percent utilization. A source change starts a new peak window.");
        rows.AddRange([
            new("Interface", Text(r?.NetworkName)), new("Interface ID", Text(r?.NetworkId)) { FullWidth = true },
            new("Receive", Rate(r?.ReceiveBytesPerSecond)), new("Send", Rate(r?.SendBytesPerSecond))]);
        return definition;
    }

    private static string AddGpuDetails(List<ResourceDetailRow> rows, MonitorSample? sample, MacGpuPowerSnapshot? gpuPower)
    {
        var r = sample?.Resources;
        var definition = UiText.Get("Device-wide utilization reported by the selected IOAccelerator. The first adapter by registry identity is monitored; renderer/tiler and per-process GPU utilization are not substituted. Shared memory is driver-reported and has no dedicated VRAM capacity on unified-memory hardware.");
        rows.AddRange([new("GPU", Text(r?.GpuName)), new("Registry identity", Text(r?.GpuId)) { FullWidth = true },
            new("Used Memory", Bytes(r?.GpuSharedMemoryUsedBytes)),
            new("Power", SensorPresentation.GpuPowerText(sample, gpuPower)) { Help = UiText.Get("GPU power estimated from energy over the measured interval") }]);
        return definition;
    }

    private static string AddDiskDetails(List<ResourceDetailRow> rows, ResourceMetric metric, MonitorSample? sample, MacVolumeSnapshot? volume)
    {
        var r = sample?.Resources;
        var second = metric == ResourceMetric.SecondDisk;
        if (second && r is not null && ResourceCharts.LegacyDisk(r)) r = null;
        var legacy = r is not null && ResourceCharts.LegacyDisk(r);
        var definition = UiText.Get("The main percentage estimates I/O activity from accumulated read and write operation times divided by elapsed time, capped at 100%. Concurrent operations and multiple drivers overlap, so it is not Windows active-time utilization. All-driver mode sums operation times across drivers. Throughput is shown separately. Missing timing counters, source changes, resets and wake gaps require fresh readings.");
        AddDiskActivity(rows, r, second, legacy);
        AddDiskThroughput(rows, r, second || legacy, second);
        return AddDiskCapacity(rows, r, second, legacy, volume, definition);
    }

    private static void AddDiskActivity(List<ResourceDetailRow> rows, ResourceSample? r, bool second, bool legacy)
    {
        rows.Add(new("Estimated I/O activity", Percent(second ? r?.SecondaryDiskActivePercent : r?.DiskActivePercent)));
        rows.Add(new("Activity scope", r is null ? "—" : legacy ? "All readable block-storage drivers" : Text(second ? r.SecondaryDiskName : r.DiskName)));
    }

    private static void AddDiskThroughput(List<ResourceDetailRow> rows, ResourceSample? r, bool secondaryCounters, bool second)
    {
        rows.Add(new("Read", Rate(secondaryCounters ? r?.SecondaryDiskReadBytesPerSecond : r?.DiskReadBytesPerSecond)));
        rows.Add(new("Write", Rate(secondaryCounters ? r?.SecondaryDiskWriteBytesPerSecond : r?.DiskWriteBytesPerSecond)));
        rows.Add(new("Latency", SensorPresentation.DiskLatencyText(second ? r?.SecondaryDiskResponseSeconds : r?.DiskResponseSeconds)));
    }

    private static string AddDiskCapacity(List<ResourceDetailRow> rows, ResourceSample? r, bool second, bool legacy, MacVolumeSnapshot? volume, string definition)
    {
        if (legacy)
        {
            definition += UiText.Get(" Data-volume capacity is a separate filesystem reading.");
            rows.AddRange([new("Capacity volume", Text(r?.DiskName)), new("Available capacity", Bytes(r?.DiskFreeBytes)), new("Total capacity", Bytes(r?.DiskTotalBytes))]);
        }
        else
        {
            rows.Add(new("Device capacity", Bytes(second ? r?.SecondaryDiskTotalBytes : r?.DiskTotalBytes)));
            if (!second && volume is not null)
            {
                definition += UiText.Get(" Data-volume capacity is a separate filesystem reading.");
                rows.AddRange([new("Capacity volume", Text(volume.Path)), new("Available capacity", Bytes(volume.FreeBytes)), new("Total capacity", Bytes(volume.TotalBytes))]);
            }
        }
        return definition;
    }

    private static string UserCpu(MonitorSample? sample)
    {
        var total = PercentValue(sample?.TotalCpuPercent);
        var system = PercentValue(sample?.Resources.CpuKernelPercent);
        return total is { } t && system is { } k && k <= t ? Percent(t - k) : "—";
    }
    private static string ClockEstimate(ResourceSample? r) => r?.CpuClockMhz is > 0 ? $"{r.CpuClockMhz / 1000:F1} GHz" : "—";
    private static string MeasuredInterval(MonitorSample? sample) => sample?.IntervalSeconds is > 0 and <= 5 ? $"{sample.IntervalSeconds:F1} s" : "—";

    private static string Text(string? value) => string.IsNullOrWhiteSpace(value) ? "—" : value;
    private static double? PercentValue(double? value) => value is { } number && double.IsFinite(number) && number is >= 0 and <= 100 ? number : null;
    private static string Percent(double? value) => PercentValue(value) is { } number ? $"{number:F1}%" : "—";
    private static string Rate(double? value) => value is { } number && double.IsFinite(number) && number >= 0 ? ResourceGaugeHistory.Rate(number) : "—";
    public static string Bytes(ulong? value) => TableUnits.Memory(value);
}

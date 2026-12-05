using MonCore.MacOS;
using MonCore.Monitoring;

namespace MacMon;

public static class GaugeDetailReadings
{
    public static IReadOnlyList<ResourceDetailRow> Create(MonitorSample? sample, MacMemorySnapshot? memory,
        bool secondDisk, bool sensors, bool fahrenheit, MacSensorSnapshot? sensorSnapshot = null, MacVolumeSnapshot? volume = null, MacGpuPowerSnapshot? gpuPower = null, string? cpuFanId = null, string? gpuFanId = null)
    {
        var r = sample?.Resources;
        string Percent(double? n) => n is { } v && double.IsFinite(v) && v is >= 0 and <= 100 ? $"{v:F1}%" : "—";
        string Rate(double? n) => n is { } v && double.IsFinite(v) && v >= 0 ? ResourceGaugeHistory.Rate(v) : "—";
        string Text(string? text) => string.IsNullOrWhiteSpace(text) ? "—" : text;
        var rows = new List<ResourceDetailRow>
        {
            sensors ? FanReading(sample, sensors, sensorSnapshot, cpuFanId) : new("Processes", r?.ProcessCount?.ToString("N0") ?? "—"),
            sensors ? new("User", Percent(sample is { IsGap: false, TotalCpuPercent: >= 0 and <= 100 } &&
                r?.CpuKernelPercent is >= 0 and <= 100 && r.CpuKernelPercent <= sample.TotalCpuPercent
                ? sample.TotalCpuPercent - r.CpuKernelPercent : null)) { Help = UiText.Get("User CPU") } : new("Threads", ThreadTotal(sample)),
            new("System", Percent(r?.CpuKernelPercent)),
            new("Pressure", sample is not null && memory?.Pressure is "Normal" or "Warning" or "Critical" ? UiText.Get(memory.Pressure) : "—"),
            new("Compressed", ResourceDetails.Bytes(sample is null ? null : memory?.CompressedBytes)),
            new("Cached", ResourceDetails.Bytes(r?.CachedBytes))
        };
        AddDisk(false);
        if (secondDisk) AddDisk(true);
        rows.AddRange([
            new("Session", ResourceDetails.Bytes(r?.ReceivedBytesSinceStart)) { Help = UiText.Get("Received bytes observed during this interface session") },
            new("Link", r?.LinkBitsPerSecond is > 0 and { } speed ? ResourceGaugeHistory.LinkSpeed(speed) : "—"),
            new("Interface", Text(r?.NetworkName)),
            sensors ? FanReading(sample, sensors, sensorSnapshot, gpuFanId, automatic: false) : new("Power", SensorPresentation.GpuPowerText(sample, gpuPower)),
            sensors ? new("Power", SensorPresentation.GpuPowerText(sample, gpuPower)) { Help = UiText.Get("GPU power estimated from energy over the measured interval") } : new("Shared", ResourceDetails.Bytes(r?.GpuSharedMemoryUsedBytes)),
            sensors ? new("Shared", ResourceDetails.Bytes(r?.GpuSharedMemoryUsedBytes)) : new("GPU", Text(r?.GpuName))]);
        return rows;

        void AddDisk(bool secondary)
        {
            // Legacy aggregate traffic lives in the secondary fields, not on a second device.
            var legacy = r is not null && ResourceCharts.LegacyDisk(r);
            var available = r is not null && !(secondary && legacy);
            var read = !available ? null : secondary || legacy ? r!.SecondaryDiskReadBytesPerSecond : r!.DiskReadBytesPerSecond;
            var write = !available ? null : secondary || legacy ? r!.SecondaryDiskWriteBytesPerSecond : r!.DiskWriteBytesPerSecond;
            rows.Add(new("I/O", Rate(read + write))
            {
                Help = UiText.Get("Read") + ": " + Rate(read) + "\n" + UiText.Get("Write") + ": " + Rate(write)
            });
            rows.Add(new("Latency", SensorPresentation.DiskLatencyText(!available ? null : secondary ? r!.SecondaryDiskResponseSeconds : r!.DiskResponseSeconds))
            { Help = UiText.Get("Average I/O time for completed operations in the measured interval") });
            var free = !available ? null : secondary ? r!.SecondaryDiskFreeBytes : r!.DiskFreeBytes;
            var volumeFallback = !secondary && sample is { IsGap: false } && free is null && volume is not null;
            if (volumeFallback) free = volume!.FreeBytes;
            rows.Add(new("Free", ResourceDetails.Bytes(free))
            {
                Help = UiText.Get("Free") + ": " + ResourceDetails.Bytes(free) + (volumeFallback ? " · " + volume!.Path : "")
            });
        }
    }
    internal static string ThreadTotal(MonitorSample? sample)
    {
        if (sample is null || sample.IsGap) return "—";
        var readable = sample.Processes.Where(p => p.ThreadCount is not null).ToArray();
        if (readable.Length == 0) return "—";
        return (sample.Resources.ProcessCount > readable.Length ? "≈ " : "") + readable.Sum(p => (long)p.ThreadCount!.Value).ToString("N0");
    }
    private static ResourceDetailRow FanReading(MonitorSample? sample, bool enabled, MacSensorSnapshot? snapshot, string? selected = null, bool automatic = true)
    {
        var unavailable = new ResourceDetailRow("Fan", "—")
        { Help = UiText.Get(enabled ? "Fan information unavailable" : "Hardware sensors are off") };
        if (!enabled || sample is null || sample.IsGap || snapshot is not null &&
            (!snapshot.IsFresh(System.Diagnostics.Stopwatch.GetTimestamp()) || snapshot.Status is not (MacSensorStatus.Monitoring or MacSensorStatus.Partial)))
            return unavailable;
        if (selected is not null)
        {
            var matches = sample.Resources.HardwareFans.Where(f => f.SensorId == selected && double.IsFinite(f.Rpm) && f.Rpm >= 0).Take(2).ToArray();
            return matches.Length == 1 ? new("Fan", UiText.Format("{0:N0} RPM", matches[0].Rpm)) { Help = matches[0].Name + " · " + selected } : unavailable;
        }
        if (!automatic) return unavailable;
        var fans = sample.Resources.HardwareFans.Where(fan => double.IsFinite(fan.Rpm) && fan.Rpm >= 0).ToArray();
        if (fans.Length == 0)
            return snapshot?.FanCount == 0
                ? new("Fan", UiText.Get("Fanless")) { Help = UiText.Get("No fans installed") }
                : unavailable;
        var help = UiText.Get("Highest observed fan speed") + "\n" + string.Join("\n", fans.Select(fan =>
        {
            var name = fan.Name.StartsWith("Fan ", StringComparison.Ordinal) && int.TryParse(fan.Name.AsSpan(4), out var number)
                ? UiText.Format("Fan {0}", number) : fan.Name;
            return name + ": " + UiText.Format("{0:N0} RPM", fan.Rpm);
        }));
        return new("Fan", UiText.Format("{0:N0} RPM", fans.Max(fan => fan.Rpm))) { Help = help };
    }

}

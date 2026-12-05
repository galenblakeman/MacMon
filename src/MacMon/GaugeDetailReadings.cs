using MonCore.MacOS;
using MonCore.Monitoring;

namespace MacMon;

public static class GaugeDetailReadings
{
    public static IReadOnlyList<ResourceDetailRow> Create(MonitorSample? sample, MacMemorySnapshot? memory,
        bool secondDisk, bool sensors, bool fahrenheit)
    {
        var r = sample?.Resources;
        string Percent(double? n) => n is { } v && double.IsFinite(v) && v is >= 0 and <= 100 ? $"{v:F1}%" : "—";
        string Rate(double? n) => n is { } v && double.IsFinite(v) && v >= 0 ? ResourceGaugeHistory.Rate(v) : "—";
        string Text(string? text) => string.IsNullOrWhiteSpace(text) ? "—" : text;
        var rows = new List<ResourceDetailRow>
        {
            new("Processes", r?.ProcessCount?.ToString() ?? "—"),
            new("System", Percent(r?.CpuKernelPercent)),
            new("Clock est.", r?.CpuClockMhz is > 0 and { } clock && double.IsFinite(clock) ? $"{clock / 1000:F1} GHz" : "—"),
            new("Pressure", sample is not null && memory?.Pressure is "Normal" or "Warning" or "Critical" ? UiText.Get(memory.Pressure) : "—"),
            new("Compressed", ResourceDetails.Bytes(sample is null ? null : memory?.CompressedBytes)),
            new("Cached", ResourceDetails.Bytes(r?.CachedBytes))
        };
        AddDisk(false);
        if (secondDisk) AddDisk(true);
        rows.AddRange([
            new("Receive", Rate(r?.ReceiveBytesPerSecond)), new("Send", Rate(r?.SendBytesPerSecond)),
            new("Interface", Text(r?.NetworkName)),
            new("Shared", ResourceDetails.Bytes(r?.GpuSharedMemoryUsedBytes)),
            new("Temp", sensors && sample is not null ? SensorPresentation.Temperature(SensorPresentation.Value(sample, 4), fahrenheit) : "—"),
            new("GPU", Text(r?.GpuName))]);
        return rows;

        void AddDisk(bool secondary)
        {
            // Legacy aggregate traffic lives in the secondary fields, not on a second device.
            var legacy = r is not null && ResourceCharts.LegacyDisk(r);
            var available = r is not null && !(secondary && legacy);
            rows.Add(new("Read", Rate(!available ? null : secondary || legacy ? r!.SecondaryDiskReadBytesPerSecond : r!.DiskReadBytesPerSecond)));
            rows.Add(new("Write", Rate(!available ? null : secondary || legacy ? r!.SecondaryDiskWriteBytesPerSecond : r!.DiskWriteBytesPerSecond)));
            rows.Add(new("Capacity", ResourceDetails.Bytes(!available || legacy ? null : secondary ? r!.SecondaryDiskTotalBytes : r!.DiskTotalBytes)));
        }
    }
}

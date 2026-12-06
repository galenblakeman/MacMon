using System.Globalization;
using MonCore.Headless;
using MonCore.Monitoring;

namespace MacMon.Runtime;

public sealed record MacIdentity(int Pid, string StartToken, string Domain)
{
    public static MacIdentity From(ProcessLifetimeIdentity identity) => new(identity.ProcessId,
        identity.StartToken.ToString(CultureInfo.InvariantCulture), identity.Domain.ToString());
}

public sealed record MacProcess(MacIdentity Identity, string Name, double? CpuPercent,
    ulong? ResidentBytes, double? IoBytesPerSecond, long? Threads)
{
    public static MacProcess From(ProcessUsage process) => new(MacIdentity.From(process.Identity),
        MacText.Safe(process.Name), process.ObservedCpuPercent, process.WorkingSetBytes,
        process.IoBytesPerSecond, process.ThreadCount);
}

public sealed record MacSystem(double? CpuPercent, ulong? MemoryUsedBytes, ulong? MemoryTotalBytes,
    double? GpuDevicePercent, string GpuName, string DiskName, double? DiskEstimatedActivityPercent,
    double? DiskReadBytesPerSecond, double? DiskWriteBytesPerSecond, string NetworkName,
    double? ReceiveBytesPerSecond, double? SendBytesPerSecond)
{
    public MacMonitorOptions? Selection { get; init; }
    public string SecondaryDiskName { get; init; } = "";
    public double? SecondaryDiskEstimatedActivityPercent { get; init; }
    public double? SecondaryDiskReadBytesPerSecond { get; init; }
    public double? SecondaryDiskWriteBytesPerSecond { get; init; }
    public static MacSystem From(MonitorSample sample)
    {
        var r = sample.Resources;
        return new(sample.TotalCpuPercent, r.UsedMemoryBytes, r.TotalMemoryBytes, r.GpuPercent,
            MacText.Safe(r.GpuName), MacText.Safe(r.DiskName), r.DiskActivePercent,
            r.DiskReadBytesPerSecond, r.DiskWriteBytesPerSecond, MacText.Safe(r.NetworkName),
            r.ReceiveBytesPerSecond, r.SendBytesPerSecond)
        { SecondaryDiskName = MacText.Safe(r.SecondaryDiskName), SecondaryDiskEstimatedActivityPercent = r.SecondaryDiskActivePercent,
            SecondaryDiskReadBytesPerSecond = r.SecondaryDiskReadBytesPerSecond, SecondaryDiskWriteBytesPerSecond = r.SecondaryDiskWriteBytesPerSecond };
    }
}

public sealed record MacResult(PublishedFrame? Publication, object? Data, string Status = "ok",
    int Count = 0, bool Truncated = false, bool Historical = false, string? Freshness = null,
    bool? IsGap = null);
public sealed record MacSnapshot(MacSystem System, IReadOnlyList<MacProcess> Processes);
public sealed record MacConnection(int Pid, MacIdentity? Identity, string? Name, string Protocol, string? State,
    string? LocalAddress, int? LocalPort, string? RemoteAddress, int? RemotePort);
public sealed record MacConnections(bool Available, bool Incomplete, int UnavailableProcesses,
    int UnavailableSockets, bool ScanLimitReached, bool EndpointsIncluded, IReadOnlyList<MacConnection> Connections);
public sealed record MacUsageEntry(string Name, long CpuTicks, double IoBytes, int Lifetimes, int Running);
public sealed record MacUsage(DateTimeOffset SinceUtc, string Scope, IReadOnlyList<MacUsageEntry> Apps);
public sealed record MacJob(string Label, int? Pid, int LastExitStatus, MacIdentity? Identity);
public sealed record MacJobs(DateTimeOffset ObservedAtUtc, string Scope, uint? UserId, string? Manager,
    bool Available, IReadOnlyList<MacJob> Jobs, bool Truncated)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public Guid? ContextToken { get; init; }
}
public sealed record MacHardware(DateTimeOffset ObservedAtUtc, string? Model, string? ModelIdentifier,
    string? OsVersion, string? OsBuild, string? Processor, ulong? PhysicalCores, ulong? LogicalCores,
    ulong? MemoryBytes, object Graphics, object Disks, IReadOnlyList<string> UnavailableSections)
{
    public object MemoryModules { get; init; } = Array.Empty<object>();
    public object Volumes { get; init; } = Array.Empty<object>();
    public object Networks { get; init; } = Array.Empty<object>();
}
public sealed record MacPerformance(DateTimeOffset StartedAtUtc, double ActualDurationSeconds, MacIdentity? Identity,
    bool TargetsChanged, Dictionary<string, MetricSummary> Metrics, PerformanceBucket[] Trend,
    string[] CollectionErrors);

public static class MacText
{
    public static string Safe(string? value)
    {
        value ??= "";
        var length = Math.Min(value.Length, 512);
        if (length < value.Length && length > 0 && char.IsHighSurrogate(value[length - 1])) length--;
        return string.Concat(value.Take(length)
            .Where(c => !char.IsControl(c) && char.GetUnicodeCategory(c) != UnicodeCategory.Format));
    }
}

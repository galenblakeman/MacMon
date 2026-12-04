using MonCore.Monitoring;

namespace MonCore.MacOS;

public sealed record MacProcessInspection(ProcessLifetimeIdentity Identity, DateTimeOffset ObservedAt,
    ulong? PhysicalFootprintBytes, uint? OpenFileCount, int? Nice);

/// <summary>Current native resource details. Never projected onto historical samples or grouped totals.</summary>
public sealed class MacProcessInspector
{
    private readonly IMacProcessApi _processes;
    private readonly IMacSocketApi _descriptors;
    public MacProcessInspector() : this(new DarwinProcessApi(), new DarwinSocketApi()) { }
    internal MacProcessInspector(IMacProcessApi processes, IMacSocketApi descriptors)
    { _processes = processes; _descriptors = descriptors; }
    public MacProcessInspection? Read(ProcessUsage expected)
    {
        if (expected.ProcessId <= 1 || expected.LifetimeDomain != ProcessLifetimeDomain.UnixMicroseconds ||
            expected.CreationTicks <= 0 || string.IsNullOrEmpty(expected.ImagePath)) return null;
        var info = _processes.ReadInfo(expected.ProcessId);
        if (!MacApplicationInspector.Matches(expected, info, _processes.ReadPath(expected.ProcessId))) return null;
        var descriptors = _descriptors.ReadDescriptors(expected.ProcessId);
        if (!MacApplicationInspector.Matches(expected, _processes.ReadIdentity(expected.ProcessId), _processes.ReadPath(expected.ProcessId))) return null;
        return new(expected.Identity, DateTimeOffset.UtcNow, info!.PhysicalFootprintBytes,
            descriptors.Available && !descriptors.LimitReached ? descriptors.OpenFileCount : null, info.Nice is >= -20 and <= 20 ? info.Nice : null);
    }
}

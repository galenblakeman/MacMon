using static MonCore.MacOS.DarwinObjects;

namespace MonCore.MacOS;

internal sealed record MacGpuSnapshot(string Id, string Name, double? Percent, ulong? UsedBytes)
{
    public bool CanEstimatePower { get; init; }
    internal static MacGpuSnapshot Empty { get; } = new("", "Unavailable", null, null);
}

/// <summary>Optional device-wide IOAccelerator statistics. Does not substitute renderer/tiler counters or app allocation for utilization.</summary>
internal static class DarwinGpuReader
{
    internal static MacGpuSnapshot Read()
    {
        var devices = Services("IOAccelerator", entry =>
        {
            if (IORegistryEntryGetRegistryEntryID(entry, out var id) != 0) return MacGpuSnapshot.Empty;
            var name = Property(entry, "model", Text);
            var stats = Property(entry, "PerformanceStatistics");
            try { return new MacGpuSnapshot(id.ToString(System.Globalization.CultureInfo.InvariantCulture), name.Length > 0 ? name : $"GPU {id}",
                Validate(Number(Get(stats, "Device Utilization %"))), Counter(Get(stats, "In use system memory"))); }
            finally { Release(stats); }
        });
        // Stable, explicit single-adapter semantics; do not switch to whichever GPU is busiest.
        var valid = devices.Where(d => d.Id.Length > 0).OrderBy(d => d.Id, StringComparer.Ordinal).ToArray();
        var selected = valid.FirstOrDefault() ?? MacGpuSnapshot.Empty;
        return selected with { CanEstimatePower = valid.Length == 1 &&
            System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture == System.Runtime.InteropServices.Architecture.Arm64 &&
            selected.Name.StartsWith("Apple ", StringComparison.Ordinal) };
    }
    internal static double? Validate(double? percent) => percent is { } p && double.IsFinite(p) && p is >= 0 and <= 100 ? p : null;
}

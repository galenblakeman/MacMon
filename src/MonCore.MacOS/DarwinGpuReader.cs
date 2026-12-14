using static MonCore.MacOS.DarwinObjects;

namespace MonCore.MacOS;

public sealed record MacGpuChoice(string Id, string Name)
{ public override string ToString() => Name; }
internal interface IMacGpuSelection { string? SelectedGpuId { get; set; } }
internal sealed record MacGpuSnapshot(string Id, string Name, double? Percent, ulong? UsedBytes)
{
    internal ulong RegistryId { get; init; }
    public bool CanEstimatePower { get; init; }
    public bool CanUseSensorTemperature { get; init; } = true;
    internal static MacGpuSnapshot Empty { get; } = new("", "Unavailable", null, null);
}

/// <summary>Device-wide IOAccelerator statistics; never infer arbitrary-PID utilization or dedicated VRAM.</summary>
internal static class DarwinGpuReader
{
    internal static IReadOnlyList<MacGpuSnapshot> ReadDevices() => Services("IOAccelerator", entry =>
    {
        if (IORegistryEntryGetRegistryEntryID(entry, out var id) != 0) return MacGpuSnapshot.Empty;
        var name = Property(entry, "model", Text);
        var stats = Property(entry, "PerformanceStatistics");
        var path = RegistryPath(entry);
        try { return new MacGpuSnapshot(path.Length > 0 ? path : id.ToString(System.Globalization.CultureInfo.InvariantCulture),
            name.Length > 0 ? name : $"GPU {id}", Validate(Number(Get(stats, "Device Utilization %"))), Counter(Get(stats, "In use system memory"))) { RegistryId = id }; }
        finally { Release(stats); }
    }).Where(d => d.Id.Length > 0).OrderBy(d => d.Id, StringComparer.Ordinal).ToArray();

    internal static MacGpuSnapshot Read() => Select(ReadDevices(), null);
    internal static MacGpuSnapshot Select(IReadOnlyList<MacGpuSnapshot> devices, string? selectedId)
    {
        var valid = devices.GroupBy(d => d.Id, StringComparer.Ordinal).Where(g => g.Key.Length > 0 && g.Count() == 1)
            .Select(g => g.Single()).OrderBy(d => d.Id, StringComparer.Ordinal).ToArray();
        var selected = selectedId is { Length: > 0 } ? valid.FirstOrDefault(d => d.Id == selectedId) :
            valid.OrderByDescending(d => Validate(d.Percent) ?? -1).FirstOrDefault();
        selected ??= MacGpuSnapshot.Empty with { Id = selectedId ?? "" };
        return selected with { CanEstimatePower = valid.Length == 1 && valid[0].Id == selected.Id &&
            System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture == System.Runtime.InteropServices.Architecture.Arm64 &&
            selected.Name.StartsWith("Apple ", StringComparison.Ordinal),
            CanUseSensorTemperature = valid.Length == 1 && valid[0].Id == selected.Id };
    }
    internal static double? Validate(double? percent) => percent is { } p && double.IsFinite(p) && p is >= 0 and <= 100 ? p : null;
}

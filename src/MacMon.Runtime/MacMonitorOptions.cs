namespace MacMon.Runtime;

/// <summary>Host-local startup configuration, frozen when the first collector is created.</summary>
public sealed record MacMonitorOptions(string? DiskId = null, string? SecondaryDiskId = null,
    string? InterfaceId = null, string? GpuId = null, bool Sensors = false, bool Traffic = false)
{
    public MacMonitorOptions Validated()
    {
        var normalized = this with { DiskId = Normalize(DiskId, "auto"), SecondaryDiskId = Normalize(SecondaryDiskId, "none"),
            InterfaceId = Normalize(InterfaceId, "auto"), GpuId = Normalize(GpuId, "auto") };
        foreach (var id in new[] { normalized.DiskId, normalized.SecondaryDiskId, normalized.InterfaceId, normalized.GpuId })
            if (id is not null && (id.Length is < 1 or > 512 || MacText.Safe(id) != id))
                throw new ArgumentException("Device IDs must be copied verbatim from device discovery.");
        if (normalized.DiskId is not null && normalized.DiskId == normalized.SecondaryDiskId)
            throw new ArgumentException("Primary and secondary disks must be distinct.");
        return normalized;
    }

    private static string? Normalize(string? id, string automatic) => id == automatic ? null : id;

    public static MacMonitorOptions Parse(string[] args)
    {
        var result = new MacMonitorOptions();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < args.Length; i++)
        {
            var flag = args[i];
            if (!seen.Add(flag)) throw new ArgumentException("Duplicate option.");
            if (flag == "--sensors") { result = result with { Sensors = true }; continue; }
            if (flag == "--traffic") { result = result with { Traffic = true }; continue; }
            if (flag is not ("--disk" or "--disk2" or "--interface" or "--gpu") ||
                ++i >= args.Length || args[i].StartsWith("--", StringComparison.Ordinal)) throw new ArgumentException("Invalid startup option.");
            result = flag switch
            { "--disk" => result with { DiskId = args[i] }, "--disk2" => result with { SecondaryDiskId = args[i] },
                "--interface" => result with { InterfaceId = args[i] }, _ => result with { GpuId = args[i] } };
        }
        return result.Validated();
    }
}

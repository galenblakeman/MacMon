namespace MacMon;

/// <summary>Only non-sensitive choices; no disk paths, provider consent or active execution.</summary>
public sealed record PerformanceTestSettings
{
    public string Mode { get; init; } = "Both";
    public int Minutes { get; init; } = 1;
    public string? Device { get; init; }
    public string GpuWorkload { get; init; } = "Automatic";
    public long FileBytes { get; init; } = 1L << 30;
    public int Passes { get; init; } = 3;
    public string Provider { get; init; } = "MLab";
    public int Page { get; init; }
    public double Width { get; init; } = 1120;
    public double Height { get; init; } = 704;
    public PerformanceTestSettings Normalized() => this with
    {
        Mode = Mode is "Both" or "CPU" or "GPU" ? Mode : "Both",
        Minutes = Minutes is 1 or 3 or 5 or 10 or 15 or 30 ? Minutes : 1,
        Device = Device is { Length: > 0 and <= 32 } && ulong.TryParse(Device, out _) ? Device : null,
        GpuWorkload = GpuWorkload is "Automatic" or "Shader" or "Geometry" or "Texture" ? GpuWorkload : "Automatic",
        FileBytes = FileBytes is 268435456 or 1073741824 or 2147483648 ? FileBytes : 1L << 30,
        Passes = Passes is 1 or 3 or 5 ? Passes : 3,
        Provider = Provider is "MLab" or "Cloudflare" ? Provider : "MLab",
        Page = Math.Clamp(Page, 0, 3),
        Width = double.IsFinite(Width) ? Math.Clamp(Width, 680, 2400) : 1120,
        Height = double.IsFinite(Height) ? Math.Clamp(Height, 520, 1600) : 704
    };
}

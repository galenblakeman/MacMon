using MonCore.Monitoring;

namespace MacMon;

public sealed record MacCaptureOptions(bool Enabled, IReadOnlyList<CaptureRuleSetting> Rules, int CooldownSeconds = 60,
    string? Folder = null, bool Notify = false)
{
    internal const int MaximumTargetsPerMetric = 8;
    public string ReportFolder => Folder ?? Path.Combine(MacPaths.AppSupport, "Captures");
    public static CaptureMetric[] SupportedMetrics => [CaptureMetric.Cpu, CaptureMetric.Memory, CaptureMetric.PrimaryDisk, CaptureMetric.SecondaryDisk, CaptureMetric.Network, CaptureMetric.Gpu, CaptureMetric.Process,
        CaptureMetric.ApplicationCpu, CaptureMetric.ApplicationMemory, CaptureMetric.ApplicationNetwork,
        CaptureMetric.ServiceCpu, CaptureMetric.ServiceMemory, CaptureMetric.ServiceNetwork,
        CaptureMetric.CpuTemperature, CaptureMetric.GpuTemperature, CaptureMetric.PrimaryDiskTemperature, CaptureMetric.SecondaryDiskTemperature, CaptureMetric.PrimaryDiskLatency, CaptureMetric.SecondaryDiskLatency];
    public static MacCaptureOptions Default => new(false,
        CaptureRuleSetting.Defaults.Where(rule => SupportedMetrics.Contains(rule.Metric)).ToArray());
    public MacCaptureOptions Normalized() => new(Enabled, SupportedMetrics.SelectMany(metric =>
    {
        var fallback = Default.Rules.First(rule => rule.Metric == metric);
        var matching = (Rules ?? []).Where(rule => rule is not null && rule.Metric == metric).Select(rule => rule.Normalized());
        if (!fallback.IsTargeted) return new[] { matching.FirstOrDefault() ?? fallback };
        var targets = matching.Where(rule => rule.Enabled || rule.Target.Length > 0)
            .DistinctBy(rule => rule.Target, StringComparer.Ordinal).Take(MaximumTargetsPerMetric).ToArray();
        return targets.Length > 0 ? targets : new[] { (matching.FirstOrDefault() ?? fallback) with { Enabled = false } };
    }).ToArray(), Math.Clamp(CooldownSeconds, 1, 3600), NormalizeFolder(Folder), Notify);
    internal static string? NormalizeFolder(string? folder) => string.IsNullOrWhiteSpace(folder) || folder.Length > 4096 ||
        folder.Any(char.IsControl) || !Path.IsPathFullyQualified(folder) ? null : Path.TrimEndingDirectorySeparator(folder);
}

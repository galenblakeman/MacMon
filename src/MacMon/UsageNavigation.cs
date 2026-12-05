using MonCore.MacOS;
using MonCore.Monitoring;

namespace MacMon;

public sealed record UsageProcessTarget(MonitorSample Sample, ProcessUsage Process, bool Historical);

/// <summary>Resolves the exact retained moment and executable, never a neighbouring sample or reused PID.</summary>
public static class UsageNavigation
{
    public static UsageProcessTarget? Resolve(AppUsage app, IReadOnlyList<MonitorSample> retained, MonitorSample? live,
        MonitorSample? selected = null)
    {
        if (string.IsNullOrEmpty(app.ImagePath)) return null;
        var historical = selected is not null || app.Running == 0;
        var sample = selected is not null ? retained.LastOrDefault(SampleKey.Of(selected).Matches) :
            historical ? app.LastActive is { } key ? retained.LastOrDefault(key.Matches) : null : live;
        var policy = MacFrameSource.IdentityPolicy;
        var process = sample?.Processes.FirstOrDefault(p => p.ImagePath == app.ImagePath &&
            policy.Comparer.Equals(policy.ExecutableKey(p), app.Key));
        return sample is null || process is null ? null : new(sample, process, historical);
    }
}

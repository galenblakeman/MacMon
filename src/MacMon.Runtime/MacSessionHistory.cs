using MonCore.Headless;
using MonCore.Monitoring;

namespace MacMon.Runtime;

public sealed partial class MacMonitor
{
    public MacResult PerformanceHistory(int seconds, DateTimeOffset? endUtc, string sort, int top,
        int? pid, string? expectedStartToken, string? expectedDomain, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var metric = ParseSort(sort);
        var end = (endUtc ?? Runtime.UtcNow).ToUniversalTime();
        if (seconds is < 1 or > 120 || top is < 1 or > 20 || end.UtcTicks < seconds * TimeSpan.TicksPerSecond ||
            (pid.HasValue ? expectedStartToken is null || expectedDomain is null : expectedStartToken is not null || expectedDomain is not null))
            throw new ArgumentException("Invalid retained history query.");
        var target = pid is { } id ? Identity(id, expectedStartToken, expectedDomain) : null;
        var selected = HeadlessQueries.ReadPerformanceHistory(Runtime.ReadAfter(0), end, seconds, metric, top,
            ProcessIdentityPolicy.ExactPaths, target);
        var points = selected.Points.Select(point => new MacSessionPoint(point.Publication.Frame.Full.Timestamp.ToUniversalTime(),
            point.Publication.Frame.Full.IntervalSeconds, point.Publication.Frame.Full.IsGap,
            point.Publication.Frame.Error is null ? null : "collectionFailed", MacSystem.From(point.Publication.Frame.Full),
            point.Processes.Select(MacProcess.From).ToArray(),
            target.HasValue ? point.Processes.Count : point.Publication.Frame.Full.Processes.Count,
            !target.HasValue && point.Publication.Frame.Full.Processes.Count > point.Processes.Count)).ToArray();
        return new(selected.Points.LastOrDefault()?.Publication,
            new MacSessionHistory(selected.RequestedStartUtc, selected.RequestedEndUtc,
                selected.RetainedStartUtc, selected.RetainedEndUtc, points),
            points.Length > 0 && selected.TargetObserved ? "ok" : "notObserved", points.Length,
            Truncated: points.Any(point => point.ProcessesTruncated),
            Historical: true, Freshness: "historical", IsGap: points.Length == 0 || points.Any(point => point.IsGap));
    }
}

public sealed record MacSessionPoint(DateTimeOffset TimestampUtc, double IntervalSeconds, bool IsGap,
    string? CollectionError, MacSystem Resources, IReadOnlyList<MacProcess> Processes, int RetainedProcessCount, bool ProcessesTruncated);
public sealed record MacSessionHistory(DateTimeOffset RequestedStartUtc, DateTimeOffset RequestedEndUtc,
    DateTimeOffset? RetainedStartUtc, DateTimeOffset? RetainedEndUtc, IReadOnlyList<MacSessionPoint> Points);

using MonCore.Monitoring;

namespace MacMon.Runtime;

public sealed partial class MacArchives
{
    public Task<MacResult> CompareIncidentsAsync(string firstPath, string secondPath, string? metric, CancellationToken token)
    {
        var first = LocalPath(firstPath); var second = LocalPath(secondPath);
        if (!first.EndsWith(".mmincident", StringComparison.OrdinalIgnoreCase) ||
            !second.EndsWith(".mmincident", StringComparison.OrdinalIgnoreCase) || first == second)
            throw new ArgumentException("Choose two distinct absolute Mac incident paths.");
        var selected = metric is null ? (CaptureMetric?)null : new MacRecordingOptions(first, Metric: metric).SelectedMetric();
        return ReadAsync(() =>
        {
            var left = IncidentRecording.Load(first); token.ThrowIfCancellationRequested(); RequireMacRecording(left);
            var right = IncidentRecording.Load(second); token.ThrowIfCancellationRequested(); RequireMacRecording(right);
            if (left.Observations.Length == 0 || right.Observations.Length == 0) return Task.FromResult(Historical("notObserved", gap: true));
            var leftMetric = left.Trigger is { } lt && MacIncidentMetric.IsTargeted(lt.Metric) ? lt.Metric : left.Metric;
            var rightMetric = right.Trigger is { } rt && MacIncidentMetric.IsTargeted(rt.Metric) ? rt.Metric : right.Metric;
            if (selected is null && leftMetric != rightMetric)
                return Task.FromResult(Historical("invalidInput", gap: true));
            var common = selected ?? leftMetric;
            if (MacIncidentMetric.IsTargeted(common) &&
                (left.Trigger?.Metric != common || right.Trigger?.Metric != common || string.IsNullOrEmpty(left.Trigger.Target) || string.IsNullOrEmpty(right.Trigger.Target)))
                return Task.FromResult(Historical("invalidInput", gap: true));
            // Reject unsupported saved selections rather than relabeling Windows-only metrics.
            _ = new MacRecordingOptions(first, Metric: common.ToString()).SelectedMetric();
            var a = CompareSide(left, common); var b = CompareSide(right, common);
            return Task.FromResult(Historical(a.ObservedCount > 0 && b.ObservedCount > 0 ? "ok" : "notObserved",
                new MacIncidentComparison(MacIncidentMetric.Name(common), a, b,
                    a.Average is { } x && b.Average is { } y ? y - x : null,
                    a.Peak is { } p && b.Peak is { } q ? q - p : null) { Unit = MacIncidentMetric.Unit(common) }));
        }, token);
    }

    private static MacIncidentComparisonSide CompareSide(IncidentRecording recording, CaptureMetric metric)
    {
        var samples = recording.Observations.Select(frame => frame.Sample).ToArray();
        var selected = samples[recording.SelectedIndex];
        var networks = recording.Observations.Where(frame => frame.Network is not null).ToDictionary(frame => SampleKey.Of(frame.Sample), frame => frame.Network!);
        var readings = samples.Where(sample => !sample.IsGap).Select(sample => (Sample: sample, Value: MacIncidentMetric.Value(metric, sample, recording.Trigger, networks.GetValueOrDefault(SampleKey.Of(sample)))))
            .Where(row => row.Value is { } value && double.IsFinite(value)).ToArray();
        var peak = readings.OrderByDescending(row => row.Value).FirstOrDefault();
        var windows = MacIncidentMetric.Compare(samples, selected, metric, recording.Trigger, recording.Frequency, networks);
        return new(selected.Timestamp.ToUniversalTime(), samples.Length, samples.Count(sample => sample.IsGap), readings.Length,
            readings.Length > 0 ? readings.Average(row => row.Value!.Value) : null, peak.Value,
            peak.Value.HasValue ? peak.Sample.Timestamp.ToUniversalTime() : null, windows.Before, windows.During, windows.After);
    }
}

public sealed record MacIncidentComparisonSide(DateTimeOffset SelectedUtc, int TotalObservations, int GapCount,
    int ObservedCount, double? Average, double? Peak, DateTimeOffset? PeakUtc,
    IncidentTimeline.Reading Before, IncidentTimeline.Reading During, IncidentTimeline.Reading After);
public sealed record MacIncidentComparison(string Metric, MacIncidentComparisonSide First, MacIncidentComparisonSide Second,
    double? AverageChange, double? PeakChange)
{
    public string Unit { get; init; } = "";
}

using MonCore.Monitoring;

namespace MacMon.Runtime;

public sealed partial class MacArchives
{
    private static ResourceTrendMetric ParseTrendMetric(string metric)
    {
        if (!Enum.GetNames<ResourceTrendMetric>().Contains(metric, StringComparer.OrdinalIgnoreCase) ||
            !Enum.TryParse<ResourceTrendMetric>(metric, true, out var selected) ||
            selected is ResourceTrendMetric.CommitUtilizationPercent or ResourceTrendMetric.PagingReadsPerSecond)
            throw new ArgumentException("Select a supported Mac trend metric.");
        return selected;
    }

    public Task<MacResult> TrendSummaryAsync(string[] metrics, DateTimeOffset startUtc, DateTimeOffset endUtc,
        string? filePath, CancellationToken token)
    {
        var start = startUtc.ToUniversalTime(); var end = endUtc.ToUniversalTime();
        var hours = (end - start).TotalHours;
        if (metrics is not { Length: >= 1 and <= 16 } || metrics.Distinct(StringComparer.OrdinalIgnoreCase).Count() != metrics.Length ||
            start.UtcTicks % TimeSpan.TicksPerMinute != 0 || end.UtcTicks % TimeSpan.TicksPerMinute != 0 ||
            hours is < 1 or > 168 || hours != Math.Truncate(hours))
            throw new ArgumentException("Select 1–16 distinct metrics and a minute-aligned window of 1–168 whole hours.");
        var selected = metrics.Select(ParseTrendMetric).ToArray();
        var path = LocalPath(filePath ?? Path.Combine(_directory, "resource-trends.json.gz"));
        return ReadAsync(async () =>
        {
            var saved = (await LoadTrendsAsync(path, token)).Snapshot();
            token.ThrowIfCancellationRequested();
            var rows = selected.Select(metric => ProjectTrends(saved, metric, start, end, end, 1) with
                { Points = [], NextBeforeUtc = null }).ToArray();
            var observed = rows.Any(row => row.ObservedSeconds > 0);
            return Historical(observed ? "ok" : "notObserved", new MacTrendSummary(start, end, rows), rows.Length, gap: !observed);
        }, token);
    }

    public Task<MacResult> RecorderStatusAsync(string? filePath, CancellationToken token)
    {
        var path = LocalPath(filePath ?? Path.Combine(_directory, "resource-trends.json.gz"));
        return ReadAsync(async () =>
        {
            // Capture file metadata from the same handle as the compressed snapshot.
            var (archive, written) = await LoadTrendSnapshotAsync(path, token);
            var buckets = archive.Snapshot().Buckets;
            var now = _clock.GetUtcNow();
            var end = new DateTimeOffset(now.UtcTicks / TimeSpan.TicksPerMinute * TimeSpan.TicksPerMinute, TimeSpan.Zero);
            if (end < DateTimeOffset.MinValue.AddHours(1)) throw new ArgumentException("Clock is outside supported bounds.");
            var start = end.AddHours(-1);
            var last = buckets.LastOrDefault(bucket => bucket.Values.Values.Any(value => value.Average.HasValue));
            var seconds = buckets.Where(bucket => bucket.StartUtc >= start && bucket.StartUtc < end &&
                bucket.Values.TryGetValue(ResourceTrendMetric.Cpu, out var value) && value.Average.HasValue)
                .Sum(bucket => bucket.Values[ResourceTrendMetric.Cpu].ObservedSeconds);
            var age = last is null ? (double?)null : Math.Max(0, (now - last.StartUtc.AddMinutes(1)).TotalSeconds);
            return Historical(last is null ? "notObserved" : "ok", new MacRecorderStatus(buckets.FirstOrDefault()?.StartUtc,
                buckets.LastOrDefault()?.StartUtc, last?.StartUtc, written, start, end,
                Math.Clamp(seconds / 3600, 0, 1), age, last is not null && last.StartUtc <= now && age <= 120), gap: last is null);
        }, token);
    }
}

public sealed record MacTrendSummary(DateTimeOffset SinceUtc, DateTimeOffset UntilUtc, IReadOnlyList<MacResourceTrends> Metrics);
public sealed record MacRecorderStatus(DateTimeOffset? RetainedFirstMinuteUtc, DateTimeOffset? RetainedLastMinuteUtc,
    DateTimeOffset? LastObservedMinuteUtc, DateTimeOffset ArchiveLastWriteUtc, DateTimeOffset CoverageSinceUtc,
    DateTimeOffset CoverageUntilUtc, double LastHourCpuCoverage, double? SecondsSinceLastObservedMinute, bool HasRecentObservations);

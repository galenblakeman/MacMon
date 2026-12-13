using System.Security.Cryptography;
using System.Text.Json;
using MonCore.MacOS;
using MonCore.Monitoring;

namespace MacMon.Runtime;

public sealed partial class MacArchives
{
    public Task<MacResult> DetailedHistoryAsync(DateTimeOffset startUtc, DateTimeOffset endUtc,
        string sort, int offset, int limit, int top, string? filePath, CancellationToken token)
    {
        ValidateWindow(startUtc, endUtc, TimeSpan.FromHours(1));
        _ = MacMonitor.ParseSort(sort);
        if (offset is < 0 or > 3600 || limit is < 1 or > 30 || top is < 1 or > 5)
            throw new ArgumentException("Invalid history page bounds.");
        var path = HistoryPath(filePath);
        return ReadAsync(() =>
        {
            var saved = ReadHistory(path, token);
            var all = saved.Archive.Entries.Select(entry => entry.Sample).ToArray();
            var matches = all.Where(sample => sample.Timestamp >= startUtc && sample.Timestamp < endUtc).ToArray();
            var points = matches.Skip(offset).Take(limit).Select((sample, index) =>
            {
                var processes = Rank(sample.Processes, sort).Take(top).Select(MacProcess.From).ToArray();
                return new MacHistoryPoint(offset + index, sample.Timestamp.ToUniversalTime(), sample.IntervalSeconds,
                    sample.IsGap, sample.UnavailableProcesses, sample.CompactedProcesses, MacSystem.From(sample),
                    processes, sample.Processes.Count, sample.Processes.Count > top) { ResourceOnly = sample.ResourceOnly };
            }).ToArray();
            int? next = offset + points.Length < matches.Length ? offset + points.Length : null;
            var data = new MacDetailedHistory(startUtc.ToUniversalTime(), endUtc.ToUniversalTime(),
                all.Length > 0 ? all.Min(sample => sample.Timestamp).ToUniversalTime() : null,
                all.Length > 0 ? all.Max(sample => sample.Timestamp).ToUniversalTime() : null,
                matches.Length, offset, next, saved.InvestigationStatus,
                "Boot IDs, executable paths, endpoints and raw investigation data are omitted. Process rows are retained observations, not a complete census.", points);
            return Task.FromResult(Historical(points.Length > 0 ? "ok" : "notObserved", data, points.Length,
                next.HasValue || points.Any(point => point.ProcessesTruncated), points.Length == 0 || points.Any(point => point.IsGap)));
        }, token);
    }

    internal string HistoryPath(string? filePath) => LocalPath(filePath ?? Path.Combine(_directory, "history.mmh.gz"));
    internal string IncidentPath(string filePath)
    {
        var path = LocalPath(filePath);
        if (!path.EndsWith(".mmincident", StringComparison.OrdinalIgnoreCase)) throw new ArgumentException("Use a Mac incident file.");
        return path;
    }

    internal static (MacHistoryArchive Archive, string InvestigationStatus) ReadHistory(string path, CancellationToken token)
    {
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        var archive = MacHistoryStore.ReadArchive(file, token);
        var status = "notPresent";
        // Hash the same open resource file, even if the GUI replaces its directory entry meanwhile.
        var sidecar = path + ".investigation.gz";
        try
        {
            if (File.Exists(sidecar))
            {
                token.ThrowIfCancellationRequested(); file.Position = 0;
                var digest = Convert.ToHexString(SHA256.HashData(file));
                status = InvestigationHistory.LoadArchive(sidecar, digest) is null ? "correlationMismatch" : "matched";
                token.ThrowIfCancellationRequested();
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or JsonException or ArgumentException or OverflowException)
        { status = "unavailable"; }
        return (archive, status);
    }

    internal static void ValidateWindow(DateTimeOffset start, DateTimeOffset end, TimeSpan maximum)
    {
        if (end <= start || end - start > maximum) throw new ArgumentException("Invalid historical interval.");
    }

    internal static IOrderedEnumerable<ProcessUsage> Rank(IEnumerable<ProcessUsage> processes, string sort) =>
        processes.OrderByDescending(process => sort switch
        { "memory" => process.WorkingSetBytes, "io" => process.IoBytesPerSecond, "threads" => process.ThreadCount,
            _ => process.ObservedCpuPercent }).ThenBy(process => process.ProcessId).ThenBy(process => process.CreationTicks);
}

/// <summary>Bounded caller-context native evidence. Free text and native identifiers never cross the host boundary.</summary>
public sealed partial class MacEvidence
{
    private readonly Func<DateTimeOffset, DateTimeOffset, CancellationToken, Task<IncidentEventResult>> _read;
    private readonly SemaphoreSlim _slot = new(1, 1);
    public MacEvidence(Func<DateTimeOffset, DateTimeOffset, CancellationToken, Task<IncidentEventResult>>? read = null)
        => _read = read ?? new MacHistoryEventReader().ReadAsync;

    public async Task<MacResult> EventsAsync(DateTimeOffset startUtc, DateTimeOffset endUtc,
        string application, int offset, int limit, bool includeNames, CancellationToken token)
    {
        MacArchives.ValidateWindow(startUtc, endUtc, TimeSpan.FromHours(24));
        ValidateApplication(application);
        if (offset is < 0 or > 500 || limit is < 1 or > 100) throw new ArgumentException("Invalid event page bounds.");
        token.ThrowIfCancellationRequested();
        if (!await _slot.WaitAsync(0, token)) return new(null, null, "busy", Historical: true);
        // Retain the slot until the provider finishes even if it ignores cancellation.
        var worker = Task.Run(async () =>
        {
            try
            {
                var result = await _read(startUtc, endUtc, token);
                token.ThrowIfCancellationRequested();
                return Result(result, startUtc, endUtc, application, offset, limit, includeNames);
            }
            catch (OperationCanceledException) { throw; }
            catch { return new MacResult(null, null, "unavailable", Historical: true, Freshness: "historical", IsGap: true); }
        });
        _ = worker.ContinueWith(completed => { _ = completed.Exception; _slot.Release(); },
            CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        return await worker.WaitAsync(token);
    }

    internal async Task<IncidentEventResult> CaptureForRecordingAsync(DateTimeOffset start, DateTimeOffset end, CancellationToken token)
    {
        if (!await _slot.WaitAsync(0, token)) return IncidentEventResult.Unknown;
        var worker = Task.Run(async () =>
        {
            try { token.ThrowIfCancellationRequested(); return await _read(start, end, token); }
            catch (OperationCanceledException) { throw; }
            catch { return new IncidentEventResult([], [new("Application", IncidentEventCoverageStatus.Unreadable),
                new("System", IncidentEventCoverageStatus.Unreadable)], false); }
        });
        _ = worker.ContinueWith(completed => { _ = completed.Exception; _slot.Release(); },
            CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        return await worker.WaitAsync(token);
    }

    internal static void ValidateApplication(string application)
    {
        if (application is null || application.Length > 256) throw new ArgumentException("Application filter is limited to 256 characters.");
    }

    internal static MacResult Result(IncidentEventResult result, DateTimeOffset start, DateTimeOffset end,
        string application, int offset, int limit, bool names)
    {
        var matches = result.Events.Where(item => item.Timestamp >= start && item.Timestamp < end)
            .Select(Project).Where(item => item is not null && (application.Length == 0 ||
                item.Application?.Contains(application, StringComparison.OrdinalIgnoreCase) == true))
            .Select(item => names ? item! : item! with { Application = null, Version = null })
            .OrderBy(item => item.TimestampUtc).Take(501).ToArray();
        var coverage = result.Coverage.Select(row => new MacEvidenceCoverage(row.Log switch
        { "Application" => "diagnosticReports", "System" => "unifiedLog", _ => "unknown" }, row.Status.ToString())).ToArray();
        var limited = result.LimitReached || matches.Length > 500;
        var kept = matches.Take(500).ToArray();
        var events = kept.Skip(offset).Take(limit).ToArray();
        int? next = offset + events.Length < kept.Length ? offset + events.Length : null;
        var complete = coverage.Count(row => row.Status == "Complete") == 2 && coverage.All(row => row.Status == "Complete") && !limited;
        var data = new MacHistoricalEvents(start.ToUniversalTime(), end.ToUniversalTime(), coverage, limited,
            new(kept.Count(item => item.Kind == "Crash"), kept.Count(item => item.Kind == "Hang"),
                kept.Count(item => item.Kind == "Diagnostic"), kept.Count(item => item.Kind == "Fault"), kept.Count(item => item.Kind == "Error")),
            kept.Length, offset, next, "Raw log text, report reasons, paths, report identifiers and process targets are omitted. Application filtering uses public report names only; unified logs have no verified application identity.", events);
        return new(null, data, complete || events.Length > 0 ? "ok" : "unavailable", events.Length,
            limited || next.HasValue, Historical: true, Freshness: "historical", IsGap: !complete);
    }

    internal static MacHistoricalEvent? Project(IncidentEvent item)
    {
        if (item.Provider == MacDiagnosticReports.Provider && MacDiagnosticReports.Summary(item) is { } report)
            return new(item.Timestamp.ToUniversalTime(), "diagnosticReports", report.Kind, item.Level.ToString(),
                MacText.Safe(Path.GetFileName(report.App)), MacText.Safe(report.Version));
        if (item.Provider == "macOS Unified log")
            return new(item.Timestamp.ToUniversalTime(), "unifiedLog", item.EventId == 17 ? "Fault" : "Error", item.Level.ToString(), null, null);
        return null;
    }
}

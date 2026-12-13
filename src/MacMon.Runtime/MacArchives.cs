using System.Globalization;
using System.IO.Compression;
using System.Text.Json;
using MonCore.Monitoring;

namespace MacMon.Runtime;

/// <summary>Committed GUI evidence only. No sampling, writer leases, directories, migrations or repairs.</summary>
public sealed partial class MacArchives
{
    public const int MaximumIncidentFiles = 5000;
    private readonly string _directory;
    private readonly TimeProvider _clock;
    private readonly SemaphoreSlim _reads = new(1, 1);

    public MacArchives(string? directory = null, TimeProvider? clock = null)
    {
        _directory = LocalPath(directory ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            "Library", "Application Support", "MacMon"));
        _clock = clock ?? TimeProvider.System;
    }

    public Task<MacResult> UsageAsync(string startDate, string endDate, string sort, string filter, int limit,
        string? filePath, CancellationToken token)
    {
        if (!DateOnly.TryParseExact(startDate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var first) ||
            !DateOnly.TryParseExact(endDate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var last) ||
            first > last || last == DateOnly.MaxValue || last.DayNumber - first.DayNumber >= UsageArchive.RetainedDays)
            throw new ArgumentException("Use an inclusive calendar range of at most 35 days in yyyy-MM-dd format.");
        string[] sorts = ["cpu-time", "io", "processes", "last-active"];
        var index = Array.IndexOf(sorts, sort);
        ValidatePage(filter, limit, 200);
        if (index < 0) throw new ArgumentException("Invalid Usage sort.");
        var path = LocalPath(filePath ?? Path.Combine(_directory, "usage-history.json"));
        return ReadAsync(async () =>
        {
            var archive = await UsageArchive.LoadAsync(path, true, token, ProcessIdentityPolicy.ExactPaths);
            token.ThrowIfCancellationRequested();
            var (period, seconds) = archive.Query(first, last);
            // Never send hidden executable keys/paths through a public-name search.
            var matches = period.Apps.Where(app => MacText.Safe(app.Name).Contains(filter, StringComparison.OrdinalIgnoreCase) ||
                MacText.Safe(app.AppName).Contains(filter, StringComparison.OrdinalIgnoreCase)).ToArray();
            var selected = UsageQuery.Select(matches, index >= 2 ? index + 1 : index, "", false, limit + 1,
                app => app.AppName.Length > 0 ? app.AppName : app.Name);
            var entries = selected.Take(limit).Select(app => new MacArchivedApp(
                MacText.Safe(app.AppName.Length > 0 ? app.AppName : app.Name), app.CpuTicks, app.IoBytes, app.Lifetimes,
                app.LastActive?.Timestamp.ToUniversalTime())).ToArray();
            var retained = archive.RetainedDates;
            return Historical(seconds > 0 ? "ok" : "notObserved", new MacArchivedUsage(archive.TimeZoneId, first, last,
                period.Since.ToUniversalTime(), period.Latest.ToUniversalTime(), retained.First, retained.Last,
                seconds, Math.Clamp(seconds / (period.Latest - period.Since).TotalSeconds, 0, 1),
                period.MachineBusyTicks, period.NotAttributedTicks, entries), entries.Length, selected.Count > limit,
                gap: seconds == 0);
        }, token);
    }

    public Task<MacResult> TrendsAsync(string metric, int hours, DateTimeOffset? endUtc, DateTimeOffset? beforeUtc,
        int limit, string? filePath, CancellationToken token, MacArchiveSource source = MacArchiveSource.Session)
    {
        if (!Enum.IsDefined(source) || source == MacArchiveSource.Background && filePath is not null) throw new ArgumentException("Choose a source or an explicit file, not both.");
        if (!Enum.GetNames<ResourceTrendMetric>().Contains(metric, StringComparer.OrdinalIgnoreCase) ||
            !Enum.TryParse<ResourceTrendMetric>(metric, true, out var selected) || !Enum.IsDefined(selected) ||
            selected is ResourceTrendMetric.CommitUtilizationPercent or ResourceTrendMetric.PagingReadsPerSecond ||
            hours is < 1 or > 168 || limit is < 1 or > 240)
            throw new ArgumentException("Invalid Mac trend metric or range.");
        var ticks = (endUtc ?? _clock.GetUtcNow()).UtcTicks;
        var increment = (TimeSpan.TicksPerMinute - ticks % TimeSpan.TicksPerMinute) % TimeSpan.TicksPerMinute;
        if (ticks > DateTimeOffset.MaxValue.UtcTicks - increment || ticks + increment < hours * TimeSpan.TicksPerHour)
            throw new ArgumentException("Invalid trend window.");
        var end = new DateTimeOffset(ticks + increment, TimeSpan.Zero);
        var start = end.AddHours(-hours);
        var cursor = (beforeUtc ?? end).ToUniversalTime();
        if (cursor <= start || cursor > end || cursor.UtcTicks % TimeSpan.TicksPerMinute != 0)
            throw new ArgumentException("Cursor must be a UTC minute inside the requested window.");
        var path = LocalPath(filePath ?? (source == MacArchiveSource.Background ? new MacBackgroundHistory(Path.Combine(_directory, "Background")).TrendPath : Path.Combine(_directory, "resource-trends.json.gz")));
        return ReadAsync(async () =>
        {
            var background = source == MacArchiveSource.Background ? new MacBackgroundHistory(Path.Combine(_directory, "Background")) : null;
            var generation = background?.Generation;
            background?.ValidateFile(path);
            var archive = await LoadTrendsAsync(path, token);
            token.ThrowIfCancellationRequested();
            if (background is not null && generation != background.Generation) return Historical("unavailable", gap: true);
            var result = ProjectTrends(source == MacArchiveSource.Background ? archive.Snapshot(_clock.GetUtcNow()) : archive.Snapshot(), selected, start, end, cursor, limit) with { Source = source, Scope = source == MacArchiveSource.Background ? "This account; machine resources" : "MacMon session history" };
            return Historical(result.ObservedSeconds > 0 ? "ok" : "notObserved", result, result.Points.Count,
                result.NextBeforeUtc.HasValue, gap: result.ObservedSeconds == 0);
        }, token);
    }

    private static MacResourceTrends ProjectTrends(ResourceTrendArchiveState saved, ResourceTrendMetric selected,
        DateTimeOffset start, DateTimeOffset end, DateTimeOffset cursor, int limit)
    {
        var peakOnly = ResourceTrendArchive.IsThermal(selected);
        var matches = saved.Buckets.Where(bucket => bucket.StartUtc >= start && bucket.StartUtc < end &&
            bucket.Values.ContainsKey(selected)).Select(bucket => (bucket.StartUtc, Value: bucket.Values[selected])).ToArray();
        var readable = matches.Where(point => point.Value.Average.HasValue).ToArray();
        var observed = readable.Sum(point => point.Value.ObservedSeconds);
        var changed = matches.Any(point => point.Value.Break == ResourceTrendBreak.ResourceChanged) ||
            readable.Select(point => point.Value.DeviceId).Distinct(StringComparer.Ordinal).Skip(1).Any();
        var peak = readable.OrderByDescending(point => point.Value.Maximum).ThenByDescending(point => point.StartUtc)
            .Select(point => TrendPoint(point.StartUtc, point.Value, peakOnly)).FirstOrDefault();
        var page = matches.Where(point => point.StartUtc < cursor).TakeLast(limit + 1).ToArray();
        var points = page.TakeLast(limit).Select(point => TrendPoint(point.StartUtc, point.Value, peakOnly)).ToArray();
        return new MacResourceTrends(selected.ToString(), Unit(selected),
            peakOnly ? "minutePeak" : "weightedAverage", start, end, saved.Buckets.FirstOrDefault()?.StartUtc,
            saved.Buckets.LastOrDefault()?.StartUtc, observed, Math.Clamp(observed / (end - start).TotalSeconds, 0, 1),
            observed > 0 && !changed && !peakOnly ? readable.Sum(point => point.Value.WeightedSum) / observed : null,
            changed, peak, page.Length > limit ? points[0].MinuteUtc : null, points);
    }

    public Task<MacResult> ListIncidentsAsync(string? folder, int limit, CancellationToken token)
    {
        ValidatePage("", limit, 200);
        var path = LocalPath(folder ?? Path.Combine(_directory, "Incidents"));
        return ReadAsync(() =>
        {
            var files = new List<MacIncidentFile>();
            var scanned = 0; var omitted = 0; var scanLimited = false;
            foreach (var file in Directory.EnumerateFiles(path, "*.mmincident", new EnumerationOptions
                { RecurseSubdirectories = false, AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = false }))
            {
                token.ThrowIfCancellationRequested();
                if (scanned++ == MaximumIncidentFiles) { scanLimited = true; break; }
                var info = new FileInfo(file);
                // The returned identifier must remain usable verbatim in a subsequent read.
                if (MacText.Safe(info.Name) != info.Name) { omitted++; continue; }
                files.Add(new(info.Name, new DateTimeOffset(info.LastWriteTimeUtc), info.Length));
            }
            var selected = files.OrderByDescending(file => file.ModifiedAtUtc).ThenBy(file => file.FileName, StringComparer.Ordinal)
                .Take(limit).ToArray();
            return Task.FromResult(Historical("ok", new MacIncidentList(selected, scanLimited, omitted), selected.Length,
                files.Count > limit || scanLimited || omitted > 0, gap: false));
        }, token);
    }

    public Task<MacResult> IncidentAsync(string filePath, int offset, int limit, int top, CancellationToken token)
    {
        if (!Path.IsPathFullyQualified(filePath) && filePath == Path.GetFileName(filePath) &&
            MacText.Safe(filePath) == filePath)
            filePath = Path.Combine(_directory, "Incidents", filePath);
        var path = LocalPath(filePath);
        if (!path.EndsWith(".mmincident", StringComparison.OrdinalIgnoreCase) || offset is < 0 or > 3599 ||
            limit is < 1 or > 120 || top is < 1 or > 100) throw new ArgumentException("Invalid incident query.");
        return ReadAsync(() =>
        {
            token.ThrowIfCancellationRequested();
            var recording = IncidentRecording.Load(path);
            token.ThrowIfCancellationRequested();
            // The format is shared, but Mac projections must not relabel Windows measurements.
            RequireMacRecording(recording);
            if (offset >= recording.Observations.Length && recording.Observations.Length > 0)
                return Task.FromResult(Historical("notObserved", gap: true));
            var points = recording.Observations.Skip(offset).Take(limit).Select((frame, index) =>
            {
                token.ThrowIfCancellationRequested();
                var processes = frame.Sample.Processes.OrderByDescending(process => process.ObservedCpuPercent ?? -1)
                    .ThenBy(process => process.ProcessId).Take(top).Select(MacProcess.From).ToArray();
                return new MacIncidentPoint(offset + index, frame.Sample.Timestamp.ToUniversalTime(), frame.Sample.IntervalSeconds,
                    frame.Sample.IsGap, frame.Sample.UnavailableProcesses, MacSystem.From(frame.Sample),
                    processes, frame.Sample.Processes.Count, frame.Sample.Processes.Count > top, frame.Network is not null) { ResourceOnly = frame.Sample.ResourceOnly };
            }).ToArray();
            var next = offset + points.Length < recording.Observations.Length ? (int?)(offset + points.Length) : null;
            return Task.FromResult(Historical(points.Length > 0 ? "ok" : "notObserved", new MacIncident(recording.Version,
                MacIncidentMetric.Name(MacIncidentMetric.SavedMetric(recording)), recording.SelectedIndex, recording.Observations.Length,
                recording.Observations.FirstOrDefault()?.Sample.Timestamp.ToUniversalTime(),
                recording.Observations.LastOrDefault()?.Sample.Timestamp.ToUniversalTime(), offset, next,
                recording.Trigger is not null, recording.WindowsEvents.Events.Count > 0, recording.DiskTrace is not null,
                recording.WindowsEvents.Events.Count, recording.WindowsEvents.LimitReached,
                recording.WindowsEvents.Coverage.Select(coverage => new MacSavedEventCoverage(coverage.Log, coverage.Status.ToString())).ToArray(),
                "Executable paths, socket endpoints, event text, trigger targets, raw traffic and disk traces are omitted.", points),
                points.Length, next.HasValue || points.Any(point => point.ProcessesTruncated), gap: points.All(point => point.IsGap)));
        }, token);
    }

    internal static void RequireMacRecording(IncidentRecording recording)
    {
        if (recording.Observations.Any(frame => frame.Sample.Processes.Concat(frame.Owners).Any(process =>
                    process.LifetimeDomain != ProcessLifetimeDomain.UnixMicroseconds) ||
                    frame.Network?.Processes.Any(process => process.LifetimeDomain != ProcessLifetimeDomain.UnixMicroseconds) == true ||
                    frame.Sample.Resources.GpuPercent is not null && frame.Sample.Resources.GpuEngine is not ("" or "Device")))
            throw new InvalidDataException("This reader requires Mac observations.");
    }

    internal async Task<MacResult> ReadAsync(Func<Task<MacResult>> read, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!await _reads.WaitAsync(0, token)) return Historical("busy", gap: true);
        // Keep ownership until parsing actually ends, even if a cancelled caller stops waiting.
        var worker = Task.Run(async () =>
        {
            try { token.ThrowIfCancellationRequested(); return await read(); }
            catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or JsonException or
                ArgumentException or OverflowException or NotSupportedException or TimeZoneNotFoundException or InvalidTimeZoneException)
            { return Historical("unavailable", gap: true); }
        });
        _ = worker.ContinueWith(completed => { _ = completed.Exception; _reads.Release(); },
            CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        return await worker.WaitAsync(token);
    }

    private static MacResult Historical(string status, object? data = null, int count = 0, bool truncated = false,
        bool gap = false) => new(null, data, status, count, truncated, Historical: true, Freshness: "historical", IsGap: gap);

    private static async Task<ResourceTrendArchive> LoadTrendsAsync(string path, CancellationToken token) =>
        (await LoadTrendSnapshotAsync(path, token)).Archive;

    private static async Task<(ResourceTrendArchive Archive, DateTimeOffset Written)> LoadTrendSnapshotAsync(string path, CancellationToken token)
    {
        // One opened committed file: atomic GUI replacement cannot mix versions or turn disappearance into empty data.
        await using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete,
            8192, FileOptions.Asynchronous | FileOptions.SequentialScan);
        if (file.Length is <= 0 or > ResourceTrendArchive.MaximumFileBytes) throw new InvalidDataException("Invalid trend size.");
        var written = new DateTimeOffset(File.GetLastWriteTimeUtc(file.SafeFileHandle));
        await using var gzip = new GZipStream(file, CompressionMode.Decompress);
        using var decoded = new MemoryStream();
        var buffer = new byte[8192];
        while (true)
        {
            var count = await gzip.ReadAsync(buffer, token);
            if (count == 0) break;
            if (decoded.Length > ResourceTrendArchive.MaximumDecodedBytes - count) throw new InvalidDataException("Trend archive expands too large.");
            await decoded.WriteAsync(buffer.AsMemory(0, count), token);
        }
        decoded.Position = 0;
        return (ResourceTrendArchive.Restore(await JsonSerializer.DeserializeAsync<ResourceTrendArchiveState>(decoded,
            cancellationToken: token) ?? throw new InvalidDataException("Empty trend archive.")), written);
    }

    private static void ValidatePage(string filter, int limit, int maximum)
    {
        if (filter is null || filter.Length > 256 || limit < 1 || limit > maximum) throw new ArgumentException("Invalid query bounds.");
    }

    private static string LocalPath(string path)
    {
        if (path is null || path.Length is < 1 or > 4096 || path.Any(char.IsControl) || !Path.IsPathFullyQualified(path))
            throw new ArgumentException("Use an absolute local path.");
        return Path.GetFullPath(path);
    }

    private static MacTrendPoint TrendPoint(DateTimeOffset minute, ResourceTrendValue value, bool peakOnly) => new(
        minute.ToUniversalTime(), peakOnly ? null : value.Average, value.Average.HasValue ? value.Minimum : null,
        value.Average.HasValue ? value.Maximum : null, value.Average.HasValue ? value.ObservedSeconds : 0,
        value.Average.HasValue && value.PeakUtcTicks is { } ticks ? new(ticks, TimeSpan.Zero) : null,
        MacText.Safe(value.DeviceLabel), value.Break.ToString());

    private static string Unit(ResourceTrendMetric metric) => metric switch
    {
        ResourceTrendMetric.Cpu => "percentOfMachineCapacity", ResourceTrendMetric.Gpu => "percentOfDeviceUtilization",
        ResourceTrendMetric.PrimaryDiskActive or ResourceTrendMetric.SecondaryDiskActive => "percentEstimatedIoActivity",
        ResourceTrendMetric.MemoryBytes => "bytes", ResourceTrendMetric.MemoryPercent => "percent",
        ResourceTrendMetric.PrimaryDiskRead or ResourceTrendMetric.PrimaryDiskWrite or ResourceTrendMetric.SecondaryDiskRead or
            ResourceTrendMetric.SecondaryDiskWrite or ResourceTrendMetric.Receive or ResourceTrendMetric.Send => "bytesPerSecond",
        _ when ResourceTrendArchive.IsTemperature(metric) => "celsius",
        _ when ResourceTrendArchive.IsDiskLatency(metric) => "milliseconds",
        _ => "indicator"
    };
}

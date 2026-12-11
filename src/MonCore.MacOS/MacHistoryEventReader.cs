using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using MonCore.Monitoring;

namespace MonCore.MacOS;

/// <summary>Bounded, unprivileged snapshots of available diagnostic reports and retained error/fault log entries.</summary>
public sealed class MacHistoryEventReader
{
    private sealed class LogLimitException : IOException { public LogLimitException() : base("Log output limit reached.") { } }
    private const int MaximumReports = 512, MaximumEvents = 500;
    private readonly string[] _folders;
    private readonly Func<DateTimeOffset, DateTimeOffset, CancellationToken, Task<string>> _logs;
    public MacHistoryEventReader(IEnumerable<string>? folders = null,
        Func<DateTimeOffset, DateTimeOffset, CancellationToken, Task<string>>? logs = null)
    {
        var user = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Library/Logs/DiagnosticReports");
        _folders = (folders ?? new[] { user, Path.Combine(user, "Retired"), "/Library/Logs/DiagnosticReports", "/Library/Logs/DiagnosticReports/Retired" }).ToArray();
        _logs = logs ?? ReadLog;
    }
    public async Task<IncidentEventResult> ReadAsync(DateTimeOffset start, DateTimeOffset end, CancellationToken token)
    {
        if (end < start) throw new ArgumentException("Invalid event interval.");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(5));
        var reports = Task.Run(() => ReadReports(start, end, timeout.Token), timeout.Token);
        var log = ReadLogs(start, end, timeout.Token);
        try { await Task.WhenAll(reports, log).ConfigureAwait(false); }
        catch (OperationCanceledException) when (!token.IsCancellationRequested) { }
        token.ThrowIfCancellationRequested();
        var (events, reportStatus, reportLimit) = reports.IsCompletedSuccessfully ? reports.Result
            : (new List<IncidentEvent>(), IncidentEventCoverageStatus.TimedOut, false);
        var (messages, logStatus, logLimit) = log.IsCompletedSuccessfully ? log.Result
            : (new List<IncidentEvent>(), IncidentEventCoverageStatus.TimedOut, false);
        var rows = events.Concat(messages).DistinctBy(item => MacDiagnosticReports.Summary(item)?.Id is { Length: > 0 } id ? id : $"{item.Timestamp.UtcTicks}:{item.Provider}:{item.Message}")
            .OrderBy(item => item.Timestamp).Take(MaximumEvents).ToArray();
        return new(rows, [new("Application", reportStatus), new("System", logStatus)],
            reportLimit || logLimit || events.Count + messages.Count > MaximumEvents);
    }
    private (List<IncidentEvent>, IncidentEventCoverageStatus, bool) ReadReports(DateTimeOffset start, DateTimeOffset end, CancellationToken token)
    {
        var rows = new List<IncidentEvent>(); var status = IncidentEventCoverageStatus.Complete; var limited = false;
        long bytes = 0;
        var candidates = ReportCandidates(token, ref status, ref limited);
        if (candidates.Count > MaximumReports) limited = true;
        foreach (var candidate in candidates.OrderByDescending(item => item.Written).Take(MaximumReports))
        {
            token.ThrowIfCancellationRequested();
            if (bytes >= 16 * 1024 * 1024 || rows.Count >= 250) { limited = true; break; }
            try
            {
                var file = candidate.File;
                using var stream = file.Open(FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                if (stream.Length > 4 * 1024 * 1024) { limited = true; continue; }
                var buffer = new byte[Math.Min(stream.Length + 1, 4 * 1024 * 1024 + 1)];
                var count = 0;
                while (count < buffer.Length)
                { token.ThrowIfCancellationRequested(); var read = stream.Read(buffer, count, buffer.Length - count); if (read == 0) break; count += read; }
                bytes += count;
                if (count > 4 * 1024 * 1024) { limited = true; continue; }
                var item = MacDiagnosticReports.Parse(Encoding.UTF8.GetString(buffer, 0, count), file.Extension);
                if (item is not null && item.Timestamp >= start && item.Timestamp <= end) rows.Add(item);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or FormatException)
            { status = IncidentEventCoverageStatus.Unreadable; }
        }
        return (rows, status, limited);
    }
    private async Task<(List<IncidentEvent>, IncidentEventCoverageStatus, bool)> ReadLogs(DateTimeOffset start, DateTimeOffset end, CancellationToken token)
    {
        var rows = new List<IncidentEvent>();
        Task<string>? query = null;
        try
        {
            query = _logs(start, end, token);
            var text = await query.WaitAsync(token).ConfigureAwait(false);
            if (text.Length > 1024 * 1024) throw new LogLimitException();
            var (status, limited) = ParseLogLines(text, rows, start, end, token);
            return (rows, status, limited);
        }
        catch (LogLimitException) { return (rows, IncidentEventCoverageStatus.Unreadable, true); }
        catch (TimeoutException) { return (rows, IncidentEventCoverageStatus.TimedOut, false); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or System.ComponentModel.Win32Exception)
        { return (rows, IncidentEventCoverageStatus.Unreadable, false); }
        finally
        {
            if (query is { IsCompleted: false }) _ = query.ContinueWith(task => { if (task.IsFaulted) _ = task.Exception; }, TaskScheduler.Default);
        }
    }
    private static async Task<string> ReadLog(DateTimeOffset start, DateTimeOffset end, CancellationToken token)
    {
        if (!OperatingSystem.IsMacOS()) throw new IOException("Unified log is unavailable.");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token); timeout.CancelAfter(TimeSpan.FromSeconds(3));
        using var process = new Process { StartInfo = new("/usr/bin/log") { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true } };
        foreach (var arg in new[] { "show", "--style", "ndjson", "--timezone", "UTC", "--start", "@" + start.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture),
            "--end", "@" + (end.ToUnixTimeSeconds() + 1).ToString(CultureInfo.InvariantCulture), "--predicate", "logType == 'error' OR logType == 'fault'" }) process.StartInfo.ArgumentList.Add(arg);
        process.Start();
        try
        {
            var output = ReadBounded(process.StandardOutput, 1024 * 1024, timeout.Token);
            var errors = ReadBounded(process.StandardError, 8192, timeout.Token);
            await Task.WhenAll(output, errors, process.WaitForExitAsync(timeout.Token)).ConfigureAwait(false);
            if (process.ExitCode != 0) throw new IOException("Unified log could not be read.");
            return await output;
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested) { throw new TimeoutException("Unified log query timed out."); }
        finally
        {
            if (!process.HasExited)
            { try { process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { } await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false); }
        }
    }
    private static async Task<string> ReadBounded(StreamReader reader, int limit, CancellationToken token)
    {
        var text = new StringBuilder(); var buffer = new char[4096]; int count;
        while ((count = await reader.ReadAsync(buffer.AsMemory(), token)) > 0)
        { if (text.Length + count > limit) throw new LogLimitException(); text.Append(buffer, 0, count); }
        return text.ToString();
    }

    private static (IncidentEventCoverageStatus, bool) ParseLogLines(string text, List<IncidentEvent> rows,
        DateTimeOffset start, DateTimeOffset end, CancellationToken token)
    {
        var status = IncidentEventCoverageStatus.Complete;
        var limited = false;
        using var lines = new StringReader(text); string? line;
        while ((line = lines.ReadLine()) is not null)
        {
            token.ThrowIfCancellationRequested(); if (string.IsNullOrWhiteSpace(line)) continue;
            if (rows.Count >= 250) { limited = true; break; }
            try
            {
                if (ParseLogLine(line, start, end) is { } item) rows.Add(item);
            }
            catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException) { status = IncidentEventCoverageStatus.Unreadable; }
        }
        return (status, limited);
    }

    private static IncidentEvent? ParseLogLine(string line, DateTimeOffset start, DateTimeOffset end)
    {
        using var json = JsonDocument.Parse(line); var root = json.RootElement;
        if (!root.TryGetProperty("timestamp", out var stamp) || !MacDiagnosticReports.TryTime(stamp.GetString(), out var time) || time < start || time > end) return null;
        var kind = root.TryGetProperty("messageType", out var type) ? type.ToString() : "";
        if (!kind.Equals("Error", StringComparison.OrdinalIgnoreCase) && !kind.Equals("Fault", StringComparison.OrdinalIgnoreCase) && kind is not ("16" or "17")) return null;
        return LogEvent(root, time, kind);
    }

    private static IncidentEvent? LogEvent(JsonElement root, DateTimeOffset time, string kind)
    {
        var message = root.TryGetProperty("eventMessage", out var value) ? value.GetString() : null;
        if (string.IsNullOrWhiteSpace(message)) return null;
        var producer = root.TryGetProperty("processImagePath", out var path) && path.ValueKind == JsonValueKind.String
            ? MacDiagnosticReports.Clean(Path.GetFileName(path.GetString()), 64) : "";
        return new(time, "macOS Unified log", kind.Equals("Fault", StringComparison.OrdinalIgnoreCase) || kind == "17" ? 17 : 16,
            IncidentEventLevel.Error, MacDiagnosticReports.Clean((producer.Length > 0 ? producer + " · " : "") + message, 300));
    }
    private List<(FileInfo File, DateTime Written)> ReportCandidates(CancellationToken token, ref IncidentEventCoverageStatus status, ref bool limited)
    {
        var candidates = new List<(FileInfo File, DateTime Written)>();
        foreach (var folder in _folders)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                var entries = new DirectoryInfo(folder).EnumerateFiles("*", new EnumerationOptions { AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = false })
                    .Where(file => new[] { ".ips", ".crash", ".hang", ".spin" }.Contains(file.Extension, StringComparer.OrdinalIgnoreCase))
                    .Take(4097).ToArray();
                if (entries.Length > 4096) limited = true;
                foreach (var file in entries.Take(4096))
                {
                    token.ThrowIfCancellationRequested();
                    try { candidates.Add((file, file.LastWriteTimeUtc)); }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { status = IncidentEventCoverageStatus.Unreadable; }
                }
            }
            catch (DirectoryNotFoundException) { }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { status = IncidentEventCoverageStatus.Unreadable; }
        }
        return candidates;
    }
}

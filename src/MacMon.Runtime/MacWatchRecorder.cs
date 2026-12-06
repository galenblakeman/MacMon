using System.Diagnostics;
using System.Text.Json;
using MonCore.MacOS;
using MonCore.Monitoring;

namespace MacMon.Runtime;

public sealed record MacWatchRecordingOptions(string Directory, int RetentionSeconds = 3600, int CheckpointSeconds = 30, bool IncludeEndpoints = false)
{
    public MacWatchRecordingOptions Validated()
    {
        if (Directory is null || Directory.Length is < 1 or > 4096 || Directory.Any(char.IsControl) || RetentionSeconds is < 1 or > 3600 || CheckpointSeconds is < 1 or > 300)
            throw new ArgumentException("Invalid CLI recording directory, retention or checkpoint interval.");
        var path = Path.GetFullPath(Directory);
        var gui = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Library", "Application Support", "MacMon");
        if (new[] { gui, Path.Combine(gui, "Incidents"), Path.Combine(gui, "Captures") }.Any(reserved =>
            string.Equals(Canonical(path), Canonical(reserved), StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException("Choose a CLI-specific recording directory, separate from GUI evidence.");
        return this with { Directory = path };
    }
    private static string Canonical(string path, int depth = 0)
    {
        if (depth > 40) throw new IOException("Recording path contains too many symbolic links.");
        var full = Path.GetFullPath(path); var current = Path.GetPathRoot(full)!;
        foreach (var part in full[current.Length..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
        {
            current = Path.Combine(current, part);
            FileSystemInfo item = System.IO.Directory.Exists(current) ? new DirectoryInfo(current) : new FileInfo(current);
            if (item.LinkTarget is not null && item.ResolveLinkTarget(true) is { } target) current = Canonical(target.FullName, depth + 1);
        }
        return current;
    }
}

/// <summary>One serialized disk recorder over immutable publications, independent of terminal display pause.</summary>
public sealed class MacWatchRecorder : IAsyncDisposable
{
    public const string HistoryName = "cli-history.mmh.gz", TrendsName = "cli-resource-trends.json.gz";
    internal const string MarkerName = ".macmon-cli-recording.json", LockName = ".macmon-cli-recording.lock";
    private sealed record Marker(int Version, string Owner, string IdentityPolicy);
    private readonly MacMonitor _monitor;
    private readonly MacWatchRecordingOptions _options;
    private readonly FileStream _ownership;
    private readonly ResourceTrendArchive _trends;
    private readonly List<MacHistoryEntry> _history;
    private readonly string? _boot = MacBootIdentity.Read();
    private readonly CancellationTokenSource _stop = new();
    private readonly long _offset;
    private readonly MacCliEvidenceBuffer _evidence = new();
    private long _lastJobs;
    private string? _evidenceRevision;
    private long _sequence, _processes;
    private string? _historyRevision, _trendsRevision;
    private bool _dirty, _first = true;
    private int _count;
    private Exception? _failure;
    private Task? _worker, _disposed;
    private readonly object _lifecycle = new();
    public string HistoryPath => Path.Combine(_options.Directory, HistoryName);
    public string TrendsPath => Path.Combine(_options.Directory, TrendsName);
    public int Observations => Volatile.Read(ref _count);
    public Exception? Failure => Volatile.Read(ref _failure);
    public string Status => Failure is null ? $"REC {Observations}" : "REC ERROR";

    private MacWatchRecorder(MacMonitor monitor, MacWatchRecordingOptions options, FileStream ownership,
        ResourceTrendArchive trends, HistoryLoadResult restored, string? historyRevision, string? trendsRevision)
    {
        _monitor = monitor; _options = options; _ownership = ownership; _trends = trends;
        _history = restored.Entries.ToList(); _offset = restored.ClockOffset;
        _processes = _history.Sum(entry => (long)entry.Sample.Processes.Count); _count = _history.Count;
        _historyRevision = historyRevision; _trendsRevision = trendsRevision;
        _evidenceRevision = MacRecordingFiles.Revision(HistoryPath + MacCliEvidence.Suffix);
        if (_historyRevision is not null && MacCliEvidence.Read(HistoryPath + MacCliEvidence.Suffix, _historyRevision, default) is { } previous) _evidence.Restore(previous);
        _trends.BreakContinuity();
    }

    public static async Task<MacWatchRecorder> OpenAsync(MacMonitor monitor, MacWatchRecordingOptions request, CancellationToken token)
    {
        var options = request.Validated(); var folder = options.Directory;
        var marker = Path.Combine(folder, MarkerName); var lockPath = Path.Combine(folder, LockName);
        if (Directory.Exists(folder) && !File.Exists(marker) && Directory.EnumerateFileSystemEntries(folder).Any(path => path != lockPath))
            throw new IOException("Recording directory is not owned by MacMon CLI; existing files are preserved.");
        MacRecordingFiles.PrivateDirectory(folder);
        var ownership = MacRecordingFiles.Lock(lockPath);
        try
        {
            token.ThrowIfCancellationRequested();
            if (File.Exists(marker))
            {
                if (new FileInfo(marker).LinkTarget is not null) throw new InvalidDataException("Invalid recording ownership marker.");
                using var stream = new FileStream(marker, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
                if (stream.Length > 4096) throw new InvalidDataException("Invalid recording ownership marker.");
                var value = await JsonSerializer.DeserializeAsync<Marker>(stream, cancellationToken: token);
                if (value is not { Version: 1, Owner: "MacMon.Cli", IdentityPolicy: "exact-paths" }) throw new InvalidDataException("Unsupported recording owner or version.");
            }
            else
            {
                // Recheck under ownership: another initializer cannot race us into an unowned nonempty folder.
                if (Directory.EnumerateFileSystemEntries(folder).Any(path => path != lockPath)) throw new IOException("Unowned recording files are preserved.");
                await MacRecordingFiles.CommitAsync(marker, false, path => File.WriteAllBytesAsync(path,
                    JsonSerializer.SerializeToUtf8Bytes(new Marker(1, "MacMon.Cli", "exact-paths")), token), token);
            }
            var history = Path.Combine(folder, HistoryName); var trendsPath = Path.Combine(folder, TrendsName);
            MacRecordingFiles.CheckDestination(history, true); MacRecordingFiles.CheckDestination(trendsPath, true);
            var historyRevision = MacRecordingFiles.Revision(history); var trendsRevision = MacRecordingFiles.Revision(trendsPath);
            var restored = new HistoryLoadResult([]);
            if (historyRevision is not null)
            {
                using var file = new FileStream(history, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
                restored = MacHistoryStore.RestoreArchive(MacHistoryStore.ReadArchive(file, token), options.RetentionSeconds,
                    DateTimeOffset.UtcNow, Stopwatch.GetTimestamp());
                if (restored.Error is not null || !restored.CanSave) throw new InvalidDataException("Saved CLI history clock is unavailable; evidence is preserved.");
            }
            var trends = await ResourceTrendArchive.LoadAsync(trendsPath, token);
            return new(monitor, options, ownership, trends, restored, historyRevision, trendsRevision);
        }
        catch { ownership.Dispose(); throw; }
    }

    public void Start()
    {
        lock (_lifecycle)
        {
            if (_worker is not null || _disposed is not null) throw new InvalidOperationException("Recording already started or closed.");
            _worker = Task.Run(RunAsync);
        }
    }

    private async Task RunAsync()
    {
        try
        {
            await using var lease = await _monitor.Runtime.AcquireAsync(_stop.Token);
            var checkpoint = Stopwatch.GetTimestamp();
            try
            {
                while (true)
                {
                    await _monitor.Runtime.WaitForChangeAsync(_sequence, _stop.Token);
                    Drain(); await ReadJobsAsync();
                    if (Stopwatch.GetElapsedTime(checkpoint).TotalSeconds < _options.CheckpointSeconds) continue;
                    await SaveAsync(); checkpoint = Stopwatch.GetTimestamp();
                }
            }
            catch (OperationCanceledException) when (_stop.IsCancellationRequested) { }
            Drain();
            await SaveAsync();
        }
        catch (OperationCanceledException) when (_stop.IsCancellationRequested) { }
        catch (Exception ex) { Volatile.Write(ref _failure, ex); }
    }

    private async Task ReadJobsAsync()
    {
        if (_lastJobs != 0 && Stopwatch.GetElapsedTime(_lastJobs).TotalSeconds < 5) return;
        _lastJobs = Stopwatch.GetTimestamp();
        try { if ((await _monitor.JobsAsync("", 200, _stop.Token, includeAll: true)).Data is MacJobs jobs) _evidence.Add(jobs); }
        catch (Exception) when (!_stop.IsCancellationRequested) { /* Optional job discovery does not invalidate resource recording. */ }
    }

    private void Drain()
    {
        foreach (var frame in _monitor.Runtime.ReadAfter(_sequence))
        {
            var gap = _first || _sequence > 0 && frame.Sequence != _sequence + 1;
            _sequence = frame.Sequence; _first = false;
            var sample = frame.Frame.Full;
            _evidence.Add(_monitor, frame, _options.IncludeEndpoints);
            if (sample.MonotonicTimestamp <= 0) sample = sample with { MonotonicTimestamp = frame.ObservedAt, IsGap = true };
            if (gap) { sample = sample with { IsGap = true }; _trends.BreakContinuity(); }
            // Trends use the original live clock. Only the checkpoint's clock is rebased after a restart.
            _trends.Add(sample);
            sample = sample with { MonotonicTimestamp = checked(sample.MonotonicTimestamp + _offset) };
            if (_history.Count > 0 && sample.MonotonicTimestamp <= _history[^1].Sample.MonotonicTimestamp)
                throw new InvalidDataException("CLI recording clock did not advance.");
            if (sample.Processes.Count > MacHistoryStore.MaxProcesses) throw new InvalidDataException("One frame exceeds the history process budget.");
            _history.Add(new(sample, _boot)); _processes += sample.Processes.Count; _dirty = true;
            while (_history.Count > MacHistoryStore.MaxSamples || _processes > MacHistoryStore.MaxProcesses ||
                _history.Count > 1 && (sample.MonotonicTimestamp - _history[0].Sample.MonotonicTimestamp) / (double)Stopwatch.Frequency >= _options.RetentionSeconds)
            { _processes -= _history[0].Sample.Processes.Count; _history.RemoveAt(0); }
            Volatile.Write(ref _count, _history.Count);
        }
    }

    private async Task SaveAsync()
    {
        if (!_dirty) return;
        var history = _history.ToArray(); var trends = _trends.Snapshot();
        _historyRevision = await MacRecordingFiles.CommitAsync(HistoryPath, true,
            path => Task.Run(() => MacHistoryStore.Save(path, history)), CancellationToken.None, _historyRevision, checkRevision: true);
        var evidence = _evidence.Snapshot(_historyRevision!, history.Select(entry => entry.Sample).ToArray());
        _evidenceRevision = await MacRecordingFiles.CommitAsync(HistoryPath + MacCliEvidence.Suffix, true,
            path => MacCliEvidence.WriteAsync(path, evidence, CancellationToken.None), CancellationToken.None, _evidenceRevision, checkRevision: true);
        _trendsRevision = await MacRecordingFiles.CommitAsync(TrendsPath, true,
            path => ResourceTrendArchive.SaveAsync(path, trends), CancellationToken.None, _trendsRevision, checkRevision: true);
        _dirty = false;
    }

    public ValueTask DisposeAsync()
    {
        lock (_lifecycle) return new(_disposed ??= CloseAsync());
    }
    private async Task CloseAsync()
    {
        try { await _stop.CancelAsync(); if (_worker is not null) await _worker; }
        finally { _ownership.Dispose(); _stop.Dispose(); }
    }
}

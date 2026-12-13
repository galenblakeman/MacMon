using System.IO.Compression;
using System.Text.Json;
using MonCore.MacOS;
using MonCore.Monitoring;

namespace MacMon.Runtime;

/// <summary>Single sampling owner with independent bounded recent, trend and health publication.</summary>
public sealed class MacBackgroundRecorder(MacBackgroundHistory files, TimeProvider? clock = null)
{
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly Guid _run = Guid.NewGuid();
    private readonly List<MacHistoryEntry> _recent = [];
    private ResourceTrendArchive? _trends;
    private string? _boot;
    private Guid _generation;
    private Task _recentWrite = Task.CompletedTask, _trendWrite = Task.CompletedTask;
    private long? _lastRecent, _lastTrend, _lastHealth;
    private bool _recentRejected, _recentFailed, _trendFailed;
    private bool _recentDirty, _trendDirty;
    private DateTimeOffset? _lastReading, _recentCommit, _trendCommit;
    private string[] _metrics = [];
    private readonly Lock _commitState = new();
    private long _historyOffset;

    public async Task RunAsync(Func<MonitorSample> sample, string? boot, CancellationToken token,
        Func<CancellationToken, ValueTask<bool>>? waitForTick = null)
    {
        using var lease = files.AcquireWriter();
        _boot = boot; _generation = files.Generation;
        if (_generation == Guid.Empty) { _generation = Guid.NewGuid(); files.WriteText(files.GenerationPath, _generation.ToString("D")); }
        Initialize();
        using var timer = waitForTick is null ? new PeriodicTimer(TimeSpan.FromSeconds(2), _clock) : null;
        try
        {
            while (await (waitForTick ?? timer!.WaitForNextTickAsync)(token).ConfigureAwait(false))
            {
                MonitorSample reading;
                try { reading = sample(); }
                catch (Exception error) when (MacBackgroundHistory.ReadError(error))
                { PublishHealth(); continue; }
                Record(reading);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        finally
        {
            await Task.WhenAll(_recentWrite, _trendWrite).ConfigureAwait(false);
            _recentDirty |= _recentFailed; _trendDirty |= _trendFailed;
            QueueWrites(final: true);
            await Task.WhenAll(_recentWrite, _trendWrite).ConfigureAwait(false);
            PublishHealth();
        }
    }
    private void Initialize()
    {
        try
        {
            files.ValidateFile(files.TrendPath);
            _trends = ResourceTrendArchive.LoadAsync(files.TrendPath).GetAwaiter().GetResult();
            _trends.BreakContinuity();
        }
        catch (Exception error) when (MacBackgroundHistory.ReadError(error)) { lock (_commitState) _trendFailed = true; }
        var saved = files.ReadRecent();
        if (saved is not null)
        {
            var restored = MacHistoryStore.RestoreArchive(saved, 3600, _clock.GetUtcNow(), _clock.GetTimestamp(), _clock.TimestampFrequency);
            _recent.AddRange(restored.Entries);
            _historyOffset = restored.ClockOffset;
        }
        _recentRejected = saved is null && File.Exists(files.RecentPath);
        _recentFailed = _recentRejected;
    }
    private void Record(MonitorSample sample)
    {
        if (!sample.ResourceOnly || sample.Processes.Count != 0) throw new InvalidDataException("Collector must supply resource-only samples.");
        var retained = sample with { MonotonicTimestamp = checked(sample.MonotonicTimestamp + _historyOffset) };
        if (_recent.Count > 0 && retained.MonotonicTimestamp <= _recent[^1].Sample.MonotonicTimestamp)
            throw new InvalidDataException("Background clock did not advance.");
        _recent.Add(new(retained, _boot));
        var cutoff = _clock.GetUtcNow().AddHours(-1);
        _recent.RemoveAll(entry => entry.Sample.Timestamp < cutoff);
        if (_recent.Count > 1800) _recent.RemoveRange(0, _recent.Count - 1800);
        _recentDirty = true;
        if (sample.IsGap) _trends?.BreakContinuity();
        if (!sample.IsGap && sample.IntervalSeconds > 0)
        {
            _metrics = Available(sample);
            if (_metrics.Length > 0)
            {
                _lastReading = sample.Timestamp;
                _trends?.Add(sample); _trendDirty = true;
            }
        }
        QueueWrites(final: false);
        if (Due(_lastHealth, 8)) PublishHealth();
    }
    private void QueueWrites(bool final)
    {
        if (_recentDirty && !_recentRejected && _recentWrite.IsCompleted && (final || Due(_lastRecent, 8)))
        {
            var snapshot = _recent.ToArray(); _recentDirty = false; _lastRecent = _clock.GetTimestamp();
            _recentWrite = Task.Run(() =>
            {
                try
                {
                    files.ValidateFile(files.RecentPath);
                    MacHistoryStore.Save(files.RecentPath, snapshot, _clock.TimestampFrequency);
                    lock (_commitState) { _recentFailed = false; _recentCommit = _clock.GetUtcNow(); }
                }
                catch (Exception error) when (MacBackgroundHistory.ReadError(error)) { lock (_commitState) _recentFailed = true; }
            });
        }
        if (_trendDirty && _trends is not null && _trendWrite.IsCompleted && (final || Due(_lastTrend, 60)))
        {
            var snapshot = _trends.Snapshot(_clock.GetUtcNow()); _trendDirty = false; _lastTrend = _clock.GetTimestamp();
            _trendWrite = Task.Run(async () =>
            {
                try
                {
                    files.ValidateFile(files.TrendPath);
                    await ResourceTrendArchive.SaveAsync(files.TrendPath, snapshot, CompressionLevel.Fastest);
                    if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(files.TrendPath, UnixFileMode.UserRead | UnixFileMode.UserWrite);
                    lock (_commitState) { _trendFailed = false; _trendCommit = _clock.GetUtcNow(); }
                }
                catch (Exception error) when (MacBackgroundHistory.ReadError(error)) { lock (_commitState) _trendFailed = true; }
            });
        }
    }
    private bool Due(long? stamp, double seconds) => stamp is null || _clock.GetElapsedTime(stamp.Value).TotalSeconds >= seconds;
    private void PublishHealth()
    {
        _lastHealth = _clock.GetTimestamp();
        MacBackgroundHealth health;
        lock (_commitState) health = new(1, _run, _boot, _generation, _clock.GetUtcNow(), _lastReading,
            _recentCommit, _trendCommit, _recentFailed, _trendFailed, _metrics);
        try { files.WriteText(files.HealthPath, JsonSerializer.Serialize(health)); }
        catch (Exception error) when (MacBackgroundHistory.ReadError(error)) { System.Diagnostics.Trace.TraceWarning("Background health unavailable: {0}", error.Message); }
    }
    private static string[] Available(MonitorSample sample)
    {
        List<string> metrics = [];
        if (sample.TotalCpuPercent.HasValue) metrics.Add("cpu");
        if (sample.Resources.UsedMemoryBytes.HasValue) metrics.Add("memory");
        if (sample.Resources.DiskActivePercent.HasValue || sample.Resources.DiskReadBytesPerSecond.HasValue) metrics.Add("disk");
        if (sample.Resources.ReceiveBytesPerSecond.HasValue) metrics.Add("network");
        if (sample.Resources.GpuPercent.HasValue) metrics.Add("gpu");
        return metrics.ToArray();
    }
}

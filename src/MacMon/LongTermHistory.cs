using System.Text.Json;
using MonCore.Monitoring;

namespace MacMon;

/// <summary>UI-owned aggregates, independent archive leases, and one bounded asynchronous checkpoint.</summary>
internal sealed class LongTermHistory
{
    private readonly string _usagePath, _trendPath, _epoch;
    private readonly Action<Exception>? _failed;
    private readonly TimeProvider _clock;
    private FileStream? _usageLease, _trendLease;
    private Task _write = Task.CompletedTask;
    private bool _closed, _dirty;
    private long _lastWrite;
    private volatile bool _usageSaveFailed, _trendSaveFailed;
    internal UsageArchive? Usage { get; private set; }
    internal ResourceTrendArchive? Trends { get; private set; }
    internal bool Ready { get; private set; }
    internal bool TrendsEnabled { get; private set; }
    internal string? UsageNotice => !Ready ? UiText.Get("Loading Usage archive…") : Usage is null
        ? UiText.Get("Usage archive unavailable; the existing file is preserved.") : _usageSaveFailed
            ? UiText.Get("Usage archive could not be saved.") : null;
    internal string? TrendNotice => !TrendsEnabled ? UiText.Get("Resource trends are off.") : !Ready
        ? UiText.Get("Loading resource trends…") : Trends is null
            ? UiText.Get("Resource trends unavailable; the existing file is preserved.") : _trendSaveFailed
                ? UiText.Get("Resource trends could not be saved.") : null;

    internal LongTermHistory(string directory, string? bootId, bool trendsEnabled = true,
        Action<Exception>? failed = null, TimeProvider? clock = null)
    {
        _usagePath = Path.Combine(directory, "usage-history.json");
        _trendPath = Path.Combine(directory, "resource-trends.json.gz");
        _epoch = bootId ?? "session:" + Guid.NewGuid().ToString("N");
        TrendsEnabled = trendsEnabled; _failed = failed; _clock = clock ?? TimeProvider.System;
        _lastWrite = _clock.GetTimestamp();
    }

    internal async Task Load()
    {
        if (Ready || _closed) return;
        try
        {
            _usageLease = Lease(_usagePath);
            Usage = await Task.Run(() => UsageArchive.LoadAsync(_usagePath, false, default,
                ProcessIdentityPolicy.ExactPaths, _epoch));
        }
        catch (Exception error) when (ArchiveError(error))
        { _usageLease?.Dispose(); _usageLease = null; _failed?.Invoke(error); }
        try
        {
            _trendLease = Lease(_trendPath);
            Trends = await Task.Run(() => ResourceTrendArchive.LoadAsync(_trendPath));
            Trends.BreakContinuity();
            if (!TrendsEnabled)
            {
                Trends = new();
                await Task.Run(() => { if (File.Exists(_trendPath)) File.Delete(_trendPath); });
            }
        }
        catch (Exception error) when (ArchiveError(error))
        { _trendLease?.Dispose(); _trendLease = null; Trends = null; _failed?.Invoke(error); }
        Ready = true; _lastWrite = _clock.GetTimestamp();
    }

    private static FileStream Lease(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        return new FileStream(path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
    }

    internal void Record(MonitorSample sample)
    {
        if (_closed || !Ready) return;
        Usage?.Add(sample);
        if (TrendsEnabled) Trends?.Add(sample);
        _dirty = true;
        TryCheckpoint();
    }

    internal bool TryCheckpoint()
    {
        if (_closed || !Ready || !_dirty || !_write.IsCompleted ||
            _clock.GetElapsedTime(_lastWrite).TotalSeconds < 60) return false;
        QueueSnapshot(); return true;
    }

    private void QueueSnapshot()
    {
        var usage = _usageLease is null ? null : Usage?.Export();
        var trends = _trendLease is null || !TrendsEnabled ? null : Trends?.Snapshot(_clock.GetUtcNow());
        _dirty = false; _lastWrite = _clock.GetTimestamp();
        _write = Task.Run(async () =>
        {
            if (usage is not null)
            {
                try { await UsageArchive.SaveAsync(_usagePath, usage); _usageSaveFailed = false; }
                catch (Exception error) when (ArchiveError(error)) { _usageSaveFailed = true; _failed?.Invoke(error); }
            }
            if (trends is not null)
            {
                try { await ResourceTrendArchive.SaveAsync(_trendPath, trends); _trendSaveFailed = false; }
                catch (Exception error) when (ArchiveError(error)) { _trendSaveFailed = true; _failed?.Invoke(error); }
            }
        });
    }

    internal async Task SetTrendsEnabled(bool enabled)
    {
        if (_closed || enabled == TrendsEnabled) return;
        TrendsEnabled = enabled;
        if (!Ready) return;
        if (enabled) { Trends?.BreakContinuity(); return; }
        // Retain the lease while clearing so another instance cannot race the old writer.
        var previous = _write;
        Trends = _trendLease is null ? null : new ResourceTrendArchive();
        _write = Task.Run(async () =>
        {
            await previous;
            if (_trendLease is null) return;
            try { if (File.Exists(_trendPath)) File.Delete(_trendPath); _trendSaveFailed = false; }
            catch (Exception error) when (ArchiveError(error)) { _trendSaveFailed = true; _failed?.Invoke(error); }
        });
        await _write;
    }

    internal async Task ClearResourceTrends()
    {
        if (_closed || !Ready || _trendLease is null || Trends is null)
            throw new InvalidOperationException("Resource trends are unavailable.");
        // Serialize deletion after the previous checkpoint; retain the archive lease.
        var previous = _write;
        Trends = new ResourceTrendArchive();
        _dirty = true;
        var clearing = Task.Run(async () =>
        {
            await previous;
            try { if (File.Exists(_trendPath)) File.Delete(_trendPath); _trendSaveFailed = false; }
            catch (Exception error) when (ArchiveError(error))
            { _trendSaveFailed = true; _failed?.Invoke(error); throw; }
        });
        // Keep later checkpoints usable even if this explicit operation fails.
        _write = clearing.ContinueWith(_ => { }, TaskScheduler.Default);
        await clearing;
    }

    internal ResourceTrendArchiveState? TrendSnapshot() => TrendsEnabled ? Trends?.Snapshot(_clock.GetUtcNow()) : null;

    internal async Task Complete()
    {
        if (!_closed)
        {
            _closed = true;
            await _write;
            if (Ready) QueueSnapshot();
        }
        await _write;
        _usageLease?.Dispose(); _usageLease = null;
        _trendLease?.Dispose(); _trendLease = null;
    }

    private static bool ArchiveError(Exception error) => error is IOException or InvalidDataException or UnauthorizedAccessException
        or JsonException or ArgumentException or TimeZoneNotFoundException or InvalidTimeZoneException or OverflowException;
}

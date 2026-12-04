using System.Diagnostics;
using MonCore.Monitoring;

namespace MacMon;

/// <summary>UI-thread scheduling with one background write at a time. Disable/delete is ordered after in-flight writes.</summary>
internal sealed class HistoryCheckpointWriter
{
    private readonly string _path;
    private readonly TimeSpan _interval;
    private readonly Func<long> _clock;
    private readonly Action<string, IReadOnlyList<MacHistoryEntry>, InvestigationHistory?> _write;
    private readonly Func<InvestigationHistory>? _investigation;
    private readonly Action<Exception>? _failed;
    private Task _pending = Task.CompletedTask;
    private long _lastQueuedAt;
    private bool _closed;
    internal bool Enabled { get; private set; }

    internal HistoryCheckpointWriter(string path, Action<Exception>? failed = null, TimeSpan? interval = null,
        Func<long>? clock = null, Action<string, IReadOnlyList<MacHistoryEntry>>? write = null,
        Func<InvestigationHistory>? investigation = null)
    {
        _path = path; _failed = failed; _interval = interval ?? TimeSpan.FromMinutes(1);
        _clock = clock ?? Stopwatch.GetTimestamp;
        _write = write is null ? MacHistoryFiles.Save : (file, entries, _) => write(file, entries);
        _investigation = investigation;
        _lastQueuedAt = _clock();
    }

    internal Task SetEnabled(bool enabled, bool deleteDisabledHistory = false)
    {
        if (_closed || Enabled == enabled && !deleteDisabledHistory) return _pending;
        Enabled = enabled;
        if (enabled) { _lastQueuedAt = _clock(); return _pending; }
        if (!deleteDisabledHistory) return _pending;
        var previous = _pending;
        return _pending = Task.Run(async () =>
        {
            await previous.ConfigureAwait(false);
            TryFileWork(() => MacHistoryFiles.Delete(_path));
        });
    }

    internal bool TryCheckpoint(Func<IReadOnlyList<MacHistoryEntry>> snapshot)
    {
        if (_closed || !Enabled || !_pending.IsCompleted) return false;
        var now = _clock();
        if (Stopwatch.GetElapsedTime(_lastQueuedAt, now) < _interval) return false;
        _lastQueuedAt = now;
        // Capture on the owning thread; never enumerate mutable live history in the writer.
        var entries = snapshot();
        if (entries.Count == 0) return false;
        var investigation = _investigation?.Invoke();
        _pending = Task.Run(() => TryFileWork(() => _write(_path, entries, investigation)));
        return true;
    }

    private void TryFileWork(Action action)
    {
        try { action(); }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or System.Text.Json.JsonException or ArgumentException or OverflowException)
        { _failed?.Invoke(ex); }
    }

    internal Task Complete()
    {
        _closed = true; Enabled = false;
        return _pending;
    }
}

using System.Diagnostics;

namespace MacMon;

/// <summary>UI-thread scheduling with one background write at a time. Disable/delete is ordered after in-flight writes.</summary>
internal sealed class HistoryCheckpointWriter
{
    private readonly string _path;
    private readonly TimeSpan _interval;
    private readonly Func<long> _clock;
    private readonly Action<string, IReadOnlyList<MacHistoryEntry>> _write;
    private readonly Action<Exception>? _failed;
    private Task _pending = Task.CompletedTask;
    private long _lastQueuedAt;
    private bool _closed;
    internal bool Enabled { get; private set; }

    internal HistoryCheckpointWriter(string path, Action<Exception>? failed = null, TimeSpan? interval = null,
        Func<long>? clock = null, Action<string, IReadOnlyList<MacHistoryEntry>>? write = null)
    {
        _path = path; _failed = failed; _interval = interval ?? TimeSpan.FromMinutes(1);
        _clock = clock ?? Stopwatch.GetTimestamp;
        _write = write ?? ((file, entries) => MacHistoryStore.Save(file, entries));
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
            TryFileWork(() => { if (File.Exists(_path)) File.Delete(_path); });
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
        _pending = Task.Run(() => TryFileWork(() => _write(_path, entries)));
        return true;
    }

    private void TryFileWork(Action action)
    {
        try { action(); }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        { _failed?.Invoke(ex); }
    }

    internal Task Complete()
    {
        _closed = true; Enabled = false;
        return _pending;
    }
}

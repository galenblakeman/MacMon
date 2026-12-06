using System.Diagnostics;
using System.Text.Json;

namespace MacMon.Cli;

/// <summary>Debounced tab/control deltas merge under the existing private writer lock.</summary>
internal sealed class WatchSettingsSession(CliSettingsStore store, WatchState state)
{
    private CliPreferences _saved = state.CapturePreferences();
    private string _savedJson = JsonSerializer.Serialize(state.CapturePreferences(), CliSettingsStore.Json);
    private string? _pendingJson;
    private long _changedAt, _retryAt;
    private int _failures;
    internal bool Failed { get; private set; }
    internal bool Flush(bool force = false)
    {
        var current = state.CapturePreferences();
        var json = JsonSerializer.Serialize(current, CliSettingsStore.Json);
        var now = Stopwatch.GetTimestamp();
        if (json != _pendingJson) { _pendingJson = json; _changedAt = now; }
        if (json == _savedJson && !force) return false;
        if (!force && (Stopwatch.GetElapsedTime(_changedAt, now).TotalMilliseconds < 400 || now < _retryAt)) return false;
        var previousFailure = Failed;
        try
        {
            store.SaveChanges(_saved, current);
            _saved = current; _savedJson = json; Failed = false; _failures = 0;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or JsonException or ArgumentException)
        {
            Failed = true; _failures++;
            _retryAt = now + (long)(Math.Min(10, Math.Pow(2, Math.Min(4, _failures))) * Stopwatch.Frequency);
        }
        return Failed != previousFailure;
    }
}

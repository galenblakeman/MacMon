using MonCore.Monitoring;

namespace MacMon;

internal static class IncidentSaveRange
{
    internal static IncidentRecording Slice(IncidentRecording recording, int seconds)
    {
        if (seconds is not (0 or 30 or 60 or 300)) throw new ArgumentOutOfRangeException(nameof(seconds));
        if (seconds == 0 || recording.Observations.Length == 0) return recording;
        var selected = recording.Observations[recording.SelectedIndex].Sample;
        bool Within(MonitorSample sample) => sample.MonotonicTimestamp > 0 && selected.MonotonicTimestamp > 0 && recording.Frequency > 0
            ? Math.Abs((decimal)sample.MonotonicTimestamp - selected.MonotonicTimestamp) <= seconds * (decimal)recording.Frequency
            : Math.Abs((sample.Timestamp - selected.Timestamp).TotalSeconds) <= seconds;
        var first = recording.SelectedIndex;
        var end = first + 1;
        while (first > 0 && Within(recording.Observations[first - 1].Sample)) first--;
        while (end < recording.Observations.Length && Within(recording.Observations[end].Sample)) end++;
        var observations = recording.Observations[first..end];
        var earliest = observations.Min(row => row.Sample.Timestamp);
        var latest = observations.Max(row => row.Sample.Timestamp);
        return recording with
        {
            Observations = observations, SelectedIndex = recording.SelectedIndex - first,
            WindowsEvents = recording.WindowsEvents with
            { Events = recording.WindowsEvents.Events.Where(item => item.Timestamp >= earliest && item.Timestamp <= latest).ToArray() },
            DiskTrace = first == 0 && end == recording.Observations.Length ||
                recording.DiskTrace is { StartUtc: { } start, EndUtc: { } finish } && start >= earliest && finish <= latest
                ? recording.DiskTrace : null
        };
    }
}

internal sealed record IncidentSaveSelection(string Path, int SecondsBeforeAndAfter, bool Overwrite);

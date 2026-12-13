using System.Diagnostics;
using Avalonia.Threading;
using MacMon.Runtime;
using MonCore.Monitoring;

namespace MacMon;

public sealed partial class MainWindow
{
    private bool _preparingBackgroundUpdate;
    private void ScheduleBackgroundCatchup(MacBackgroundHistory files, Guid generation, DateTimeOffset? restoredThrough)
    {
        void FirstLive(MonitorSample reading)
        {
            if (reading.IsGap || reading.IntervalSeconds <= 0) return;
            _session.LiveSampleRecorded -= FirstLive;
            _ = Catchup(reading.Timestamp);
        }
        _session.LiveSampleRecorded += FirstLive;
        async Task Catchup(DateTimeOffset liveFrom)
        {
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(10), _shutdown.Token);
                if (_closing || generation != files.Generation) return;
                var archive = await Task.Run(files.ReadRecent, _shutdown.Token);
                if (archive is null || _closing || generation != files.Generation) return;
                var tail = archive with { Entries = archive.Entries.Where(entry =>
                    (!restoredThrough.HasValue || entry.Sample.Timestamp > restoredThrough) && entry.Sample.Timestamp <= liveFrom).ToArray() };
                var existing = new HistoryLoadResult(_historyOrigins.Snapshot(_session.History.Samples), _session.HistoryClockOffset);
                var merged = MacBackgroundMerge.Merge(existing, tail, _preferences.RetentionSeconds, DateTimeOffset.UtcNow, Stopwatch.GetTimestamp());
                // History-only replacement preserves current live state, Usage and investigation sidecars.
                var raw = tail.Entries.Select(entry => entry.Sample with { MonotonicTimestamp = checked((long)(entry.Sample.MonotonicTimestamp * ((double)Stopwatch.Frequency / tail.Frequency))) }).ToArray();
                _session.BackfillResourceHistory(raw, RestartClock.System, DateTimeOffset.UtcNow);
                var boots = merged.Entries.GroupBy(entry => entry.Sample.Timestamp).ToDictionary(group => group.Key, group => group.First().BootId);
                _historyOrigins.Restore(_session.History.Samples.Select(sample => new MacHistoryEntry(sample, boots.GetValueOrDefault(sample.Timestamp))));
                Update();
            }
            catch (OperationCanceledException) when (_shutdown.IsCancellationRequested) { }
            catch (Exception error) when (error is IOException or ArgumentException or OverflowException)
            { Trace.TraceWarning("Background catch-up unavailable: {0}", error.Message); }
        }
    }
}

using System.Diagnostics;
using MonCore.Monitoring;

namespace MacMon.Runtime;

public static class MacBackgroundMerge
{
    public static HistoryLoadResult Merge(HistoryLoadResult desktop, MacHistoryArchive? background,
        int retention, DateTimeOffset now, long timestamp)
    {
        if (background is null || !SafeClock(background.Entries, background.Frequency) ||
            !SafeClock(desktop.Entries, Stopwatch.Frequency)) return desktop;
        var cutoff = now.AddSeconds(-retention);
        bool Eligible(MacHistoryEntry entry) => entry.Sample.Timestamp >= cutoff && entry.Sample.Timestamp <= now;
        var desktopEntries = desktop.Entries.Where(Eligible).ToArray();
        var backgroundEntries = background.Entries.Where(Eligible).ToArray();
        var offset = desktop.Entries.Count > 0 ? desktop.ClockOffset :
            Math.Max(0L, checked((long)(retention + 1) * Stopwatch.Frequency - timestamp));
        // mach_absolute_time may pause in sleep. Join UTC intervals only after validating each
        // continuous segment; explicit gaps remain gaps. Restore every desktop investigation key.
        MonitorSample Normalize(MonitorSample sample) => sample with
        { MonotonicTimestamp = checked(timestamp + offset - (long)((now - sample.Timestamp).TotalSeconds * Stopwatch.Frequency)) };
        var desktopSamples = desktopEntries.Select(entry => Normalize(entry.Sample)).ToArray();
        var originals = new Dictionary<SampleKey, MonitorSample>();
        for (var i = 0; i < desktopSamples.Length; i++) originals.Add(SampleKey.Of(desktopSamples[i]), desktopEntries[i].Sample);
        var clock = new RestartClock(() => timestamp, () => Environment.TickCount64, Stopwatch.Frequency);
        var merged = RecentResourceHistory.Merge(desktopSamples,
            backgroundEntries.Select(entry => Normalize(entry.Sample)).ToArray(), clock, now, retention, offset);
        var desktopBoots = desktop.Entries.ToDictionary(entry => SampleKey.Of(entry.Sample), entry => entry.BootId);
        var backgroundBoots = background.Entries.GroupBy(entry => entry.Sample.Timestamp)
            .ToDictionary(group => group.Key, group => group.Count() == 1 ? group.Single().BootId : null);
        var candidates = merged.Samples.Select(sample => originals.TryGetValue(SampleKey.Of(sample), out var original)
            ? original with { IsGap = sample.IsGap, IntervalSeconds = sample.IntervalSeconds } : sample).ToArray();
        var nextDesktopTicks = new long?[candidates.Length];
        long? nextDesktopTick = null;
        for (var i = candidates.Length - 1; i >= 0; i--)
        {
            nextDesktopTicks[i] = nextDesktopTick;
            if (desktopBoots.ContainsKey(SampleKey.Of(candidates[i]))) nextDesktopTick = candidates[i].MonotonicTimestamp;
        }
        var result = new List<MacHistoryEntry>();
        for (var i = 0; i < candidates.Length; i++)
        {
            var sample = candidates[i];
            var isDesktop = desktopBoots.TryGetValue(SampleKey.Of(sample), out var boot);
            if (!isDesktop)
            {
                // Older desktop files can contain a clock spanning sleep. Preserve their keys
                // and omit imports that cannot fit safely between those observations.
                if (sample.MonotonicTimestamp <= 0 || result.Count > 0 && sample.MonotonicTimestamp <= result[^1].Sample.MonotonicTimestamp ||
                    nextDesktopTicks[i] is { } nextTick && sample.MonotonicTimestamp >= nextTick) continue;
                boot = backgroundBoots.GetValueOrDefault(sample.Timestamp);
            }
            result.Add(new(sample, boot));
        }
        return desktop with { Entries = result, ClockOffset = merged.LiveOffset };
    }
    private static bool SafeClock(IReadOnlyList<MacHistoryEntry> entries, long frequency)
    {
        if (frequency <= 0) return false;
        for (var i = 1; i < entries.Count; i++)
        {
            var before = entries[i - 1]; var after = entries[i];
            var wall = (after.Sample.Timestamp - before.Sample.Timestamp).TotalSeconds;
            if (wall <= 0) return false;
            if (after.Sample.IsGap || before.BootId != after.BootId) continue;
            var elapsed = (after.Sample.MonotonicTimestamp - before.Sample.MonotonicTimestamp) / (double)frequency;
            if (elapsed <= 0 || Math.Abs(wall - elapsed) > 5) return false;
        }
        return true;
    }
}

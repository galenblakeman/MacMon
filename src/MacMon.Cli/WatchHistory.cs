using MacMon.Runtime;
using MonCore.Headless;
using MonCore.Monitoring;

namespace MacMon.Cli;

public static partial class InteractiveWatch
{
    internal sealed partial class WatchView
    {
        private readonly UsageHistory _usageHistory = new(1800, identityPolicy: ProcessIdentityPolicy.ExactPaths);
        private long _usageSequence;
        private long _latestSequence;
        private readonly List<PublishedFrame> _retained = [];
        private bool ObserveFrames()
        {
            var frames = monitor.Runtime.ReadAfter(_latestSequence);
            if (frames.Length == 0)
            {
                if (!state.Paused && _history.Length > 0 && _current?.Sequence != _history[^1].Sequence)
                { _current = _history[^1]; _usage = monitor.Runtime.ReadUsage(); return true; }
                return false;
            }
            foreach (var frame in frames)
            {
                _latestSequence = frame.Sequence; _retained.Add(frame);
                if (frame.Sequence > _usageSequence) { _usageHistory.Add(frame.Frame.Full); _usageSequence = frame.Sequence; }
            }
            TrimRetainedFrames();
            _history = _retained.ToArray();
            if (!state.Paused && _history.Length > 0) { _current = _history[^1]; _usage = monitor.Runtime.ReadUsage(); }
            return true;
        }
        private void TrimRetainedFrames()
        {
            var entries = _retained.Sum(RetainedEntries);
            while (_retained.Count > 1 && (_retained.Count > 1800 || entries > 500_000 ||
                ProcessRanking.Moment(_retained[^1].Frame.Full) - ProcessRanking.Moment(_retained[0].Frame.Full) > 1800))
            {
                var first = _retained[0];
                entries -= RetainedEntries(first);
                _retained.RemoveAt(0);
            }
        }

        private static long RetainedEntries(PublishedFrame frame)
        {
            var network = frame.Frame.ObservedNetwork ?? frame.Network;
            return (long)frame.Frame.Full.Processes.Count + (frame.Frame.Connections?.Connections.Count ?? 0) +
                (network?.Processes.Count ?? 0) + (network?.Owners.Count ?? 0) + (network?.Flows.Count ?? 0) + (network?.CurrentFlows?.Count ?? 0);
        }
        private readonly List<(long Sequence, MacResult Result)> _jobHistory = [];
        private PublishedFrame? Displayed => state.HistoricalSequence is { } sequence
            ? _history.FirstOrDefault(frame => frame.Sequence == sequence) : _current;

        private void ApplyHistoryNavigation()
        {
            if (state.HistoryStep == 0 || _history.Length == 0) { state.HistoryStep = 0; return; }
            var index = state.HistoricalSequence is { } selected ? Array.FindIndex(_history, frame => frame.Sequence == selected) : _history.Length - 1;
            index = Math.Clamp((index < 0 ? 0 : index) + state.HistoryStep, 0, _history.Length - 1);
            state.HistoricalSequence = _history[index].Sequence;
            state.HistoryStep = 0;
        }

        private PublishedUsage? DisplayUsage(PublishedFrame current, out string scope)
        {
            scope = "Observed by this watch session; excludes GUI totals";
            if (state.HistoricalSequence is null) return _usage;
            var period = _usageHistory.Query(current.Frame.Full, state.UsageSeconds);
            scope = period is null ? "Historical Usage unavailable; no live fallback" :
                $"Historical Usage {period.Since.ToLocalTime():T}–{period.Latest.ToLocalTime():T} · {(period.Complete ? "complete" : "partial coverage")} · {state.UsageSeconds}s requested";
            return period is null ? null : new(current, period.Apps, period.Since, period.MachineBusyTicks);
        }

        private static bool IsApp(ProcessUsage process) => process.ImagePath.Contains(".app/Contents/MacOS/", StringComparison.Ordinal);
    }
}

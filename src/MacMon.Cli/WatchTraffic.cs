using MacMon.Runtime;
using MonCore.Headless;
using MonCore.Terminal;

namespace MacMon.Cli;

public static partial class InteractiveWatch
{
    internal sealed partial class WatchView
    {
        private TerminalTable TrafficPeriodTable(TerminalTable table, MacResult result, PublishedFrame current)
        {
            if (state.TrafficSeconds == 0 || result.Data is not MacTraffic traffic)
                return table with { Rows = table.Rows.Take(state.Top == 0 ? int.MaxValue : state.Top).ToArray() };
            var start = current.Frame.Full.Timestamp.AddSeconds(-state.TrafficSeconds);
            var previous = _history.LastOrDefault(frame => frame.Sequence < current.Sequence && frame.Frame.Full.Timestamp <= start) ??
                _history.FirstOrDefault(frame => frame.Sequence < current.Sequence);
            var baseline = previous is null ? null : monitor.ProjectTraffic(previous, state.TrafficSort, "", 200, includeAll: true, historical: true).Data as MacTraffic;
            var matches = baseline?.SessionId == traffic.SessionId ? baseline.Processes.ToDictionary(entry => entry.SegmentId) : [];
            var periods = traffic.Processes.Select(entry =>
            {
                var before = matches.GetValueOrDefault(entry.SegmentId);
                long? received = before is not null && entry.ReceivedBytes >= before.ReceivedBytes ? entry.ReceivedBytes - before.ReceivedBytes : null;
                long? sent = before is not null && entry.SentBytes >= before.SentBytes ? entry.SentBytes - before.SentBytes : null;
                return (entry, received, sent);
            }).ToArray();
            var rows = table.Rows.ToDictionary(row => row.Key);
            var sorted = state.TrafficSort switch
            { "received" => periods.OrderByDescending(p => p.received), "sent" => periods.OrderByDescending(p => p.sent),
                "send" => periods.OrderByDescending(p => p.entry.SendBytesPerSecond), _ => periods.OrderByDescending(p => p.entry.ReceiveBytesPerSecond) };
            return table with
            {
                Rows = sorted.Where(p => rows.ContainsKey(p.entry.SegmentId)).Take(state.Top == 0 ? int.MaxValue : state.Top).Select(p =>
                {
                    var row = rows[p.entry.SegmentId]; var cells = row.Cells.ToArray();
                    cells[3] = p.received?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "—";
                    cells[4] = p.sent?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "—";
                    return row with { Cells = cells };
                }).ToArray(),
                Note = $"Traffic {state.TrafficSeconds}s · {previous?.Frame.Full.Timestamp.ToLocalTime():T}–{current.Frame.Full.Timestamp.ToLocalTime():T} · {(previous is null || previous.Frame.Full.Timestamp > start ? "partial coverage" : "retained counter differences")} · missing/session-changed baselines — · R period"
            };
        }
    }
}

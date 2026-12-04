using MonCore.Monitoring;

namespace MacMon;

internal static class NetworkInvestigation
{
    internal static string Probe(IReadOnlyList<MonitorSample> samples, int index)
    {
        if ((uint)index >= (uint)samples.Count) return UiText.Get("No recent latency probe observation");
        var end = samples[index];
        for (var at = index; at >= 0; at--)
        {
            var sample = samples[at];
            var elapsed = (end.MonotonicTimestamp - sample.MonotonicTimestamp) / (double)System.Diagnostics.Stopwatch.Frequency;
            if (sample.IsGap || elapsed is < 0 or > 5) break;
            if (sample.Resources.NetworkProbe is not { } reading) continue;
            return UiText.Format("Probe {0}: {1} · {2:T}", reading.Target, reading.Outcome switch
            {
                NetworkProbeOutcome.Reply => UiText.Format("{0} ms", reading.RoundTripMilliseconds),
                NetworkProbeOutcome.Timeout => UiText.Get("Timed out; ICMP may be filtered"),
                _ => UiText.Get("Unavailable")
            }, sample.Timestamp.ToLocalTime());
        }
        return UiText.Get("No recent latency probe observation");
    }
    internal static string Summary(MonitorSample sample) => UiText.Format("Interface: {0} · Receive: {1} · Send: {2}",
        sample.Resources.NetworkName, TableUnits.IoRate(sample.Resources.ReceiveBytesPerSecond), TableUnits.IoRate(sample.Resources.SendBytesPerSecond));

    internal static string Minute(ResourceTrendBucket bucket) => string.Join("\n", (bucket.NetworkProbes ?? []).Select(p =>
        UiText.Format("{0:g} · {1} · average {2} ms · peak {3} ms · replies {4} · timeouts {5} · unavailable {6}",
            bucket.StartUtc.ToLocalTime(), p.Target, p.AverageRoundTripMilliseconds is { } avg ? avg.ToString("F1") : "—",
            p.PeakRoundTripMilliseconds?.ToString() ?? "—", p.Replies, p.Timeouts, p.Unavailable)));
}

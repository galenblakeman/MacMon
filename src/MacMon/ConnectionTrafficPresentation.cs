using System.Diagnostics;
using MonCore.Monitoring;

namespace MacMon;

internal sealed record ConnectionTrafficGroup(IReadOnlyList<ProcessUsage> Owners, double? ReceiveRate, double? SendRate,
    long? Received, long? Sent, bool Incomplete, double? RetainedSeconds);

internal static class ConnectionTrafficPresentation
{
    private readonly record struct Segment(ProcessLifetimeIdentity Identity, string Path, Guid Uuid);
    internal static double Moment(ConnectionCapture capture) => capture.Sample.MonotonicTimestamp > 0
        ? capture.Sample.MonotonicTimestamp / (double)Stopwatch.Frequency : capture.Sample.Timestamp.ToUnixTimeMilliseconds() / 1000d;
    private static Segment Identity(ProcessNetworkReading reading, ProcessUsage owner) => new(reading.Identity,
        reading.ImagePath ?? owner.ImagePath, reading.ExecutableUuid);
    private static IEnumerable<(ProcessNetworkReading Reading, ProcessUsage Owner)> Entries(ConnectionCapture capture)
    {
        var exact = new Dictionary<(ProcessLifetimeIdentity, string), ProcessUsage>();
        var legacy = new Dictionary<ProcessLifetimeIdentity, ProcessUsage>();
        foreach (var owner in (capture.Network?.Owners ?? []).Concat(capture.Owners))
        { exact.TryAdd((owner.Identity, owner.ImagePath), owner); legacy.TryAdd(owner.Identity, owner); }
        foreach (var reading in capture.Network?.Processes ?? [])
        {
            var found = reading.ImagePath is { } path ? exact.TryGetValue((reading.Identity, path), out var owner)
                : legacy.TryGetValue(reading.Identity, out owner);
            if (reading.ReceivedBytes >= 0 && reading.SentBytes >= 0 && found) yield return (reading, owner!);
        }
    }
    private static long Add(long total, long next) => next > long.MaxValue - total ? long.MaxValue : total + next;
    private static double? Rate(ProcessNetworkFrame network, IEnumerable<ProcessNetworkReading> readings, bool send)
    {
        var any = false; var total = 0d;
        foreach (var reading in readings)
        {
            if (!Current(network, reading)) continue;
            var value = send ? reading.SendBytesPerSecond : reading.ReceiveBytesPerSecond;
            if (value is null || value < 0 || !double.IsFinite(value.Value)) return null;
            any = true; total += value.Value;
        }
        return any ? total : null;
    }
    private static bool Current(ProcessNetworkFrame network, ProcessNetworkReading reading) => reading.IsCurrent ??
        (network.CurrentLifetimes is null || network.CurrentLifetimes.Contains(reading.Identity));
    internal static Dictionary<string, ConnectionTrafficGroup> Groups(ConnectionCapture? capture,
        IReadOnlyList<ConnectionCapture> history, int seconds)
    {
        var result = new Dictionary<string, ConnectionTrafficGroup>(StringComparer.Ordinal);
        if (capture?.Network is not { } network) return result;
        var (first, incomplete) = WindowBaseline(capture, history, network, seconds);
        var baseline = first is null ? [] : Entries(first).GroupBy(entry => Identity(entry.Reading, entry.Owner))
            .ToDictionary(group => group.Key, group => group.First().Reading);
        foreach (var group in Entries(capture).GroupBy(entry => ConnectionsPresentation.Key(entry.Owner), StringComparer.Ordinal))
            result.Add(group.Key, BuildGroup(group, baseline, network, capture, first, seconds, incomplete));
        return result;
    }

    private static (ConnectionCapture? First, bool Incomplete) WindowBaseline(ConnectionCapture capture,
        IReadOnlyList<ConnectionCapture> history, ProcessNetworkFrame network, int seconds)
    {
        var incomplete = network.Quality != ProcessNetworkQuality.None;
        ConnectionCapture? first = null;
        if (seconds > 0)
        {
            var finish = Moment(capture);
            var window = history.Where(item => Moment(item) <= finish && Moment(item) >= finish - seconds).ToArray();
            first = window.FirstOrDefault(item => UsableInSession(item, network.ObservationSessionId));
            incomplete |= first is null || finish - Moment(first) < seconds - 1 ||
                window.Any(item => !UsableInSession(item, network.ObservationSessionId));
            if (first is not null && Moment(first) >= finish) first = null;
        }
        return (first, incomplete);
    }

    private static bool UsableInSession(ConnectionCapture capture, Guid session) => capture.Network is { } network &&
        network.ObservationSessionId == session && !network.Quality.HasFlag(ProcessNetworkQuality.Unavailable);

    private static ConnectionTrafficGroup BuildGroup(IEnumerable<(ProcessNetworkReading Reading, ProcessUsage Owner)> entries,
        IReadOnlyDictionary<Segment, ProcessNetworkReading> baseline, ProcessNetworkFrame network,
        ConnectionCapture capture, ConnectionCapture? first, int seconds, bool incomplete)
    {
        var (received, sent, partial) = GroupTotals(entries, baseline, seconds, first is not null, incomplete);
        var availableRates = (network.Quality & (ProcessNetworkQuality.Unavailable | ProcessNetworkQuality.WarmingUp)) == 0;
        return new(entries.Select(entry => entry.Owner).DistinctBy(owner => owner.Identity).ToArray(),
            availableRates ? Rate(network, entries.Select(entry => entry.Reading), false) : null,
            availableRates ? Rate(network, entries.Select(entry => entry.Reading), true) : null,
            received, sent, partial, RetainedSeconds(capture, first, seconds));
    }

    private static (long? Received, long? Sent, bool Partial) GroupTotals(IEnumerable<(ProcessNetworkReading Reading, ProcessUsage Owner)> entries,
        IReadOnlyDictionary<Segment, ProcessNetworkReading> baseline, int seconds, bool hasBaseline, bool partial)
    {
        long received = 0, sent = 0;
        var valid = seconds <= 0 || hasBaseline;
        foreach (var entry in entries)
        {
            baseline.TryGetValue(Identity(entry.Reading, entry.Owner), out var before);
            var rx = ReceivedDelta(entry.Reading, before, seconds > 0);
            var tx = SentDelta(entry.Reading, before, seconds > 0);
            if (rx < 0 || tx < 0) { partial = true; valid = false; continue; }
            received = Add(received, rx); sent = Add(sent, tx);
        }
        return (valid ? received : null, valid ? sent : null, partial);
    }

    private static long ReceivedDelta(ProcessNetworkReading reading, ProcessNetworkReading? before, bool window) =>
        window ? (reading.IntervalReceivedBytes ?? reading.ReceivedBytes) - (before?.IntervalReceivedBytes ?? before?.ReceivedBytes ?? 0) : reading.ReceivedBytes;
    private static long SentDelta(ProcessNetworkReading reading, ProcessNetworkReading? before, bool window) =>
        window ? (reading.IntervalSentBytes ?? reading.SentBytes) - (before?.IntervalSentBytes ?? before?.SentBytes ?? 0) : reading.SentBytes;
    private static double? RetainedSeconds(ConnectionCapture capture, ConnectionCapture? first, int seconds) =>
        seconds > 0 ? first is null ? 0 : Math.Max(0, Moment(capture) - Moment(first)) : null;

    internal static ConnectionRow[] Trails(ConnectionRow[] rows, IReadOnlyList<ConnectionCapture> history,
        ConnectionCapture? end, bool send, bool combined = false)
    {
        if (end?.Network is null || rows.Length == 0) return rows;
        var moments = new List<double?[]>();
        var owners = new TrailOwners(rows);
        double previous = 0;
        foreach (var capture in history.Where(item => Moment(item) <= Moment(end) && Moment(item) >= Moment(end) - 30).TakeLast(31))
        {
            var now = Moment(capture);
            if (previous > 0 && now - previous > 2.5) moments.Add(new double?[rows.Length]);
            previous = now;
            var values = new double?[rows.Length];
            var unknown = new bool[rows.Length];
            moments.Add(values);
            if (capture.Network is not { } network || network.ObservationSessionId != end.Network.ObservationSessionId ||
                (network.Quality & (ProcessNetworkQuality.Unavailable | ProcessNetworkQuality.WarmingUp)) != 0) continue;
            ReadTrailRates(network, owners, values, unknown, send, combined);
            for (var i = 0; i < unknown.Length; i++) if (unknown[i]) values[i] = null;
        }
        var maximum = Math.Max(1, moments.SelectMany(values => values).Max() ?? 1);
        return rows.Select((row, index) => row with { TrafficTrail = new(moments.Select(values => values[index]).ToArray(), maximum) }).ToArray();
    }

    private sealed class TrailOwners
    {
        private readonly Dictionary<(ProcessLifetimeIdentity, string), int> exact = [];
        private readonly Dictionary<ProcessLifetimeIdentity, int> legacy = [];
        internal TrailOwners(ConnectionRow[] rows)
        {
            var ambiguous = new HashSet<ProcessLifetimeIdentity>();
            for (var i = 0; i < rows.Length; i++)
                foreach (var owner in rows[i].Members)
                {
                    exact.TryAdd((owner.Identity, owner.ImagePath), i);
                    if (legacy.TryGetValue(owner.Identity, out var existing) && existing != i) ambiguous.Add(owner.Identity);
                    else legacy.TryAdd(owner.Identity, i);
                }
            foreach (var identity in ambiguous) legacy.Remove(identity);
        }
        internal bool TryIndex(ProcessNetworkReading reading, out int index) => reading.ImagePath is { } path
            ? exact.TryGetValue((reading.Identity, path), out index) : legacy.TryGetValue(reading.Identity, out index);
    }

    private static void ReadTrailRates(ProcessNetworkFrame network, TrailOwners owners, double?[] values, bool[] unknown, bool send, bool combined)
    {
        // Index only displayed owners, and scan readings once. Native readings carry the attribution path,
        // so trails need neither full owner dictionaries nor per-frame executable grouping.
        foreach (var reading in network.Processes)
        {
            if (!Current(network, reading)) continue;
            var found = owners.TryIndex(reading, out var index);
            var rate = combined ? reading.ReceiveBytesPerSecond + reading.SendBytesPerSecond :
                send ? reading.SendBytesPerSecond : reading.ReceiveBytesPerSecond;
            if (!found) continue;
            if (rate is >= 0 && double.IsFinite(rate.Value)) values[index] = (values[index] ?? 0) + rate;
            else unknown[index] = true;
        }
    }
}

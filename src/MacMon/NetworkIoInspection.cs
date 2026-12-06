using MonCore.Monitoring;

namespace MacMon;

internal enum NetworkIoRange { Selected, AroundSelection, Entire }
internal sealed record NetworkProcessIo(ProcessUsage Owner, double? Receive, double? Send, double? Received, double? Sent, int Readings);
internal sealed record NetworkInterfaceIo(string Id, string Name, double? Receive, double? Send);
internal sealed record NetworkIoSnapshot(int Observations, int Missing, int Gaps, int Partial, int TotalProcesses,
    ProcessNetworkQuality Quality, ProcessNetworkIncompleteReason Reasons, IReadOnlyList<NetworkProcessIo> Processes,
    IReadOnlyList<NetworkInterfaceIo> Interfaces);

/// <summary>Retained transport observations, never endpoint-count-derived bandwidth or packet capture.</summary>
internal static class NetworkIoInspection
{
    private readonly record struct Key(ProcessLifetimeIdentity Identity, string Path, Guid Image, Guid Session);
    private sealed class Values(ProcessUsage owner)
    {
        internal ProcessUsage Owner = owner;
        internal readonly List<double> Receive = [], Send = [];
        internal double? Received, Sent;
        internal int Readings;
    }
    internal static NetworkIoSnapshot Inspect(IncidentWorkspace workspace, NetworkIoRange range)
    {
        if (workspace.Selected is not { } selected) return new(0, 0, 0, 0, 0, 0, 0, [], []);
        var moment = ProcessRanking.Moment(selected);
        var samples = range == NetworkIoRange.Selected ? new[] { selected } : workspace.Samples.Where(sample =>
            range == NetworkIoRange.Entire || Math.Abs(ProcessRanking.Moment(sample) - moment) <= 15).ToArray();
        var accumulator = new Accumulator(workspace, range);
        foreach (var sample in samples) accumulator.Observe(sample);
        return accumulator.Snapshot(samples.Length);
    }

    private sealed class Accumulator(IncidentWorkspace workspace, NetworkIoRange range)
    {
        private readonly Dictionary<Key, Values> rows = [];
        private Dictionary<Key, ProcessNetworkReading> previous = [];
        private double? previousMoment;
        private readonly Dictionary<(string Id, string Name), (List<double> Receive, List<double> Send)> interfaces = [];
        private int missing, gaps, partial;
        private ProcessNetworkQuality quality;
        private ProcessNetworkIncompleteReason reasons;
        internal void Observe(MonitorSample sample)
        {
            var now = ProcessRanking.Moment(sample);
            var adjacent = previousMoment is { } before && now - before is > 0 and <= 2.5;
            previousMoment = now;
            if (sample.IsGap) { gaps++; previous.Clear(); return; }
            var resource = sample.Resources;
            var interfaceKey = (resource.NetworkId, resource.NetworkName);
            if (!interfaces.TryGetValue(interfaceKey, out var device)) interfaces.Add(interfaceKey, device = ([], []));
            AddRate(device.Receive, resource.ReceiveBytesPerSecond); AddRate(device.Send, resource.SendBytesPerSecond);
            if (workspace.Traffic.GetValueOrDefault(SampleKey.Of(sample))?.Network is not { } network)
            { missing++; previous.Clear(); return; }
            quality |= network.Quality; reasons |= network.IncompleteReasons;
            if (network.Quality != ProcessNetworkQuality.None || network.IncompleteReasons != ProcessNetworkIncompleteReason.None) partial++;
            if ((network.Quality & ProcessNetworkQuality.Unavailable) != 0) { missing++; previous.Clear(); return; }
            ObserveReadings(network, workspace.Traffic[SampleKey.Of(sample)], adjacent);
        }
        private void ObserveReadings(ProcessNetworkFrame network, ConnectionCapture capture, bool adjacent)
        {
            var owners = network.Owners.Concat(capture.Owners)
                .GroupBy(owner => (owner.Identity, owner.ImagePath)).ToDictionary(group => group.Key, group => group.First());
            var current = new Dictionary<Key, ProcessNetworkReading>();
            foreach (var reading in network.Processes)
            {
                if (reading.CreationTicks <= 0 || reading.ReceivedBytes < 0 || reading.SentBytes < 0) continue;
                var owner = ResolveOwner(reading, owners);
                if (owner is null) continue;
                var key = new Key(reading.Identity, owner.ImagePath, reading.ExecutableUuid, network.ObservationSessionId);
                if (!current.TryAdd(key, reading)) continue;
                AddReading(key, owner, reading, network, adjacent);
            }
            previous = current;
        }
        private static ProcessUsage? ResolveOwner(ProcessNetworkReading reading,
            Dictionary<(ProcessLifetimeIdentity Identity, string ImagePath), ProcessUsage> owners)
        {
            ProcessUsage? owner;
            if (reading.ImagePath is { } path) owners.TryGetValue((reading.Identity, path), out owner);
            else
            {
                var matches = owners.Values.Where(item => item.Identity == reading.Identity).Take(2).ToArray();
                owner = matches.Length == 1 ? matches[0] : null;
            }
            return owner;
        }
        private void AddReading(Key key, ProcessUsage owner, ProcessNetworkReading reading,
            ProcessNetworkFrame network, bool adjacent)
        {
            if (!rows.TryGetValue(key, out var values)) rows.Add(key, values = new(owner));
            values.Owner = owner; values.Readings++;
            var isCurrent = reading.IsCurrent ?? (network.CurrentLifetimes is null || network.CurrentLifetimes.Contains(reading.Identity));
            if (isCurrent && (network.Quality & (ProcessNetworkQuality.WarmingUp | ProcessNetworkQuality.Discontinuity)) == 0)
            { AddRate(values.Receive, reading.ReceiveBytesPerSecond); AddRate(values.Send, reading.SendBytesPerSecond); }
            if (range == NetworkIoRange.Selected)
            { values.Received = reading.ReceivedBytes; values.Sent = reading.SentBytes; }
            else if (adjacent && key.Session != Guid.Empty && previous.TryGetValue(key, out var baseline) &&
                (network.Quality & (ProcessNetworkQuality.WarmingUp | ProcessNetworkQuality.Discontinuity)) == 0)
            {
                // Interval counters exclude bytes first discovered late. Cumulative session totals cannot substitute for these.
                AddDelta(ref values.Received, reading.IntervalReceivedBytes, baseline.IntervalReceivedBytes);
                AddDelta(ref values.Sent, reading.IntervalSentBytes, baseline.IntervalSentBytes);
            }
        }
        internal NetworkIoSnapshot Snapshot(int observations)
        {
            var result = rows.Values.Select(value => new NetworkProcessIo(value.Owner, Mean(value.Receive), Mean(value.Send),
                value.Received, value.Sent, value.Readings)).OrderByDescending(row => row.Receive.HasValue || row.Send.HasValue)
                .ThenByDescending(row => (row.Receive ?? 0) + (row.Send ?? 0)).ThenBy(row => row.Owner.ProcessId).ToArray();
            return new(observations, missing, gaps, partial, result.Length, quality, reasons, result.Take(128).ToArray(),
                interfaces.Select(pair => new NetworkInterfaceIo(pair.Key.Id, pair.Key.Name, Mean(pair.Value.Receive), Mean(pair.Value.Send))).ToArray());
        }
    }
    private static void AddRate(List<double> values, double? rate)
    { if (rate is >= 0 && double.IsFinite(rate.Value)) values.Add(rate.Value); }
    private static double? Mean(List<double> values) => values.Count > 0 ? values.Average() : null;
    private static void AddDelta(ref double? total, long? current, long? before)
    { if (current is >= 0 && before is >= 0 && current >= before) total = (total ?? 0) + (current.Value - before.Value); }
}

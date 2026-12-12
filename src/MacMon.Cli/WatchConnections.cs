using System.Globalization;
using MacMon.Runtime;
using MonCore.Headless;
using MonCore.Monitoring;
using MonCore.Terminal;

namespace MacMon.Cli;

public static partial class InteractiveWatch
{
    internal sealed partial class WatchView
    {
        private TerminalTable ConnectionGroups(PublishedFrame current)
        {
            var source = monitor.ProjectTraffic(current, "receive", "", 200, includeAll: true,
                historical: state.Paused || state.HistoricalSequence is not null).Data as MacTraffic;
            var baseline = TrafficBaseline(_history, current, state.TrafficSeconds);
            var rows = BuildConnectionGroups(current, source, baseline, state.TrafficSeconds, includeEndpoints,
                state.AppsOnly, state.Filter, state.ConnectionSort);
            return state.ApplyConnectionPins(rows);
        }
    }

    internal static ProcessNetworkFrame? TrafficBaseline(IReadOnlyList<PublishedFrame> history, PublishedFrame current, int period)
    {
        var network = current.Frame.ObservedNetwork ?? current.Network;
        if (period <= 0 || network is null || network.ObservationSessionId == Guid.Empty ||
            network.Frequency <= 0 || network.TimestampQpc <= 0) return null;
        // Native traffic timestamps retain their own monotonic clock even when sample wall time is rebased.
        var candidates = history.Where(frame => frame.Sequence < current.Sequence)
            .Select(frame => frame.Frame.ObservedNetwork ?? frame.Network)
            .Where(frame => frame is not null && frame.ObservationSessionId == network.ObservationSessionId &&
                frame.Frequency == network.Frequency && frame.TimestampQpc > 0 && frame.TimestampQpc <= network.TimestampQpc)
            .ToArray();
        return candidates.LastOrDefault(frame => frame!.TimestampQpc <= network.TimestampQpc - period * (double)network.Frequency)
            ?? candidates.FirstOrDefault();
    }

    private sealed class ConnectionGroup(string key, string name, string path)
    {
        internal readonly string Key = key, Name = name, Path = path;
        internal readonly HashSet<int> Pids = [];
        internal readonly List<NetworkConnection> Sockets = [];
        internal readonly List<(ProcessNetworkReading Reading, bool Current)> Traffic = [];
    }

    internal static TerminalTable BuildConnectionGroups(PublishedFrame current, MacTraffic? source, ProcessNetworkFrame? baseline,
        int period, bool endpoints, bool appsOnly, string filter, string sort)
    {
        var network = current.Frame.ObservedNetwork ?? current.Network;
        var groups = CollectConnectionGroups(current, source, network);
        var completeRates = source?.Fresh == true && network is not null && (network.Quality & ~(ProcessNetworkQuality.Incomplete | ProcessNetworkQuality.Provisional)) == 0;
        var old = baseline?.Processes.ToLookup(r => (r.Identity, r.ImagePath, r.ExecutableUuid));
        var values = groups.Values.Where(group => !appsOnly || group.Path.Contains(".app/Contents/MacOS/", StringComparison.Ordinal))
            .Where(group => MatchesConnectionFilter(group, filter, endpoints))
            .Select(group =>
            {
                var (rx, tx, received, sent) = ConnectionTotals(group, completeRates, old, period);
                return ConnectionRow(group, endpoints, rx, tx, received, sent);
            });
        var ordered = OrderConnections(values, sort);
        return new(["Name", "TCP", "UDP", "RX B/s", "TX B/s", "Received B", "Sent B"], ordered.Select(v => v.Row).ToArray(),
            ConnectionNote(current, source, baseline, network, period, endpoints));
    }

    private static string ConnectionNote(PublishedFrame current, MacTraffic? source, ProcessNetworkFrame? baseline, ProcessNetworkFrame? network, int period, bool endpoints)
    {
        var partial = period > 0 && (baseline is null || network is null || baseline.Frequency != network.Frequency ||
            baseline.TimestampQpc > network.TimestampQpc - period * (double)network.Frequency);
        var periodText = period == 0 ? "since start" : $"last {period / 60} min";
        return $"Socket observations · {periodText} · {(partial ? "partial coverage · " : "")}" +
            $"incomplete: {current.Frame.Connections?.Incomplete == true || source?.Quality.Contains("Incomplete", StringComparison.Ordinal) == true} · state {source?.Quality ?? "Disabled/unavailable"} · endpoints {(endpoints ? "included" : "omitted")}";
    }
    private static Dictionary<string, ConnectionGroup> CollectConnectionGroups(PublishedFrame current, MacTraffic? source, ProcessNetworkFrame? network)
    {
        var policy = ProcessIdentityPolicy.ExactPaths;
        var groups = new Dictionary<string, ConnectionGroup>(StringComparer.Ordinal);
        var live = current.Frame.Full.Processes.ToLookup(p => p.Identity);
        var owners = (network?.Owners ?? []).Concat(current.Frame.Full.Processes).ToLookup(p => (p.Identity, p.ImagePath));
        ConnectionGroup Group(ProcessUsage process)
        {
            var key = policy.ExecutableKey(process);
            if (!groups.TryGetValue(key, out var group)) groups[key] = group = new(key, MacText.Safe(process.AppName.Length > 0 ? process.AppName : process.Name), process.ImagePath);
            group.Pids.Add(process.ProcessId); return group;
        }
        AddSocketGroups(current, live, Group);
        if (source is not null && network is not null) AddTrafficGroups(network, owners, live, Group);
        return groups;
    }

    private static void AddSocketGroups(PublishedFrame current, ILookup<ProcessLifetimeIdentity, ProcessUsage> live, Func<ProcessUsage, ConnectionGroup> group)
    {
        foreach (var socket in current.Frame.Connections?.Connections ?? [])
        {
            var owner = socket.ProcessCreationTicks is { } start ? live[new(socket.ProcessId, start, socket.LifetimeDomain)].FirstOrDefault() : null;
            owner ??= new(socket.ProcessId, socket.ProcessCreationTicks ?? 0, "Unknown owner", 0) { LifetimeDomain = socket.LifetimeDomain, CpuAvailable = false };
            group(owner).Sockets.Add(socket);
        }
    }

    private static void AddTrafficGroups(ProcessNetworkFrame network, ILookup<(ProcessLifetimeIdentity, string), ProcessUsage> owners,
        ILookup<ProcessLifetimeIdentity, ProcessUsage> live, Func<ProcessUsage, ConnectionGroup> group)
    {
        foreach (var reading in network.Processes.Where(r => r.LifetimeDomain == ProcessLifetimeDomain.UnixMicroseconds))
        {
            var owner = owners[(reading.Identity, reading.ImagePath ?? "")].FirstOrDefault() ?? new ProcessUsage(reading.ProcessId, reading.CreationTicks, "Unknown owner", 0)
            { LifetimeDomain = reading.LifetimeDomain, ImagePath = reading.ImagePath ?? "", CpuAvailable = false };
            group(owner).Traffic.Add((reading, reading.IsCurrent == true && live[reading.Identity].Any(p => p.ImagePath == (reading.ImagePath ?? ""))));
        }
    }

    private static bool MatchesConnectionFilter(ConnectionGroup group, string filter, bool endpoints) =>
        filter.Length == 0 || group.Name.Contains(filter, StringComparison.OrdinalIgnoreCase) || group.Pids.Any(pid => pid.ToString(CultureInfo.InvariantCulture).Contains(filter, StringComparison.Ordinal)) ||
                endpoints && group.Sockets.Any(s => s.LocalEndpoint.ToString().Contains(filter, StringComparison.OrdinalIgnoreCase) || s.RemoteEndpoint?.ToString().Contains(filter, StringComparison.OrdinalIgnoreCase) == true);

    private static (double? Rx, double? Tx, long? Received, long? Sent) ConnectionTotals(ConnectionGroup group, bool completeRates,
        ILookup<(ProcessLifetimeIdentity, string?, Guid), ProcessNetworkReading>? old, int period)
    {
        double? rx = completeRates && group.Traffic.Any(t => t.Current) ? 0 : null, tx = rx;
        long? received = group.Traffic.Count > 0 ? 0 : null, sent = received;
        foreach (var (reading, active) in group.Traffic)
        {
            if (active) { rx = reading.ReceiveBytesPerSecond is { } r ? rx + r : null; tx = reading.SendBytesPerSecond is { } s ? tx + s : null; }
            var previous = old?[(reading.Identity, reading.ImagePath, reading.ExecutableUuid)].SingleOrDefault();
            long? receivedPart = CounterDelta(period, reading.ReceivedBytes, previous?.ReceivedBytes);
            long? sentPart = CounterDelta(period, reading.SentBytes, previous?.SentBytes);
            received = AddCounter(received, receivedPart);
            sent = AddCounter(sent, sentPart);
        }
        return (rx, tx, received, sent);
    }

    private static long? CounterDelta(int period, long current, long? previous) =>
        period == 0 ? current : previous is { } value && current >= value ? current - value : null;
    private static long? AddCounter(long? total, long? part) =>
        part is { } value && total is { } sum && value <= long.MaxValue - sum ? value + sum : null;

    private sealed record ConnectionValue(TerminalRow Row, double? Rx, double? Tx, long? Received, long? Sent, int Tcp, int Udp, int Pid);
    private static ConnectionValue ConnectionRow(ConnectionGroup group, bool endpoints, double? rx, double? tx, long? received, long? sent)
    {
        var tcp = group.Sockets.Count(s => s.Protocol == TransportProtocol.Tcp); var udp = group.Sockets.Count - tcp;
        var details = "PIDs: " + string.Join(", ", group.Pids.Order()) + "\n" +
            (endpoints ? string.Join('\n', group.Sockets.Select(s => $"PID {s.ProcessId} · {s.Protocol} · {s.LocalEndpoint} → {s.RemoteEndpoint} · {s.State}")) : "Endpoints omitted; use --include-endpoints.") +
            "\nTraffic: observed native TCP/UDP, all interfaces; executable groups sum exact paths. Missing baselines remain unavailable.";
        string[] cells =
            [$"{group.Name} ({string.Join(", ", group.Pids.Order())})", tcp.ToString(CultureInfo.InvariantCulture), udp.ToString(CultureInfo.InvariantCulture), TerminalAppearance.Raw(rx), TerminalAppearance.Raw(tx), received?.ToString(CultureInfo.InvariantCulture) ?? "—", sent?.ToString(CultureInfo.InvariantCulture) ?? "—"];
        var row = new TerminalRow(group.Key, cells, details) { PinIdentity = group.Key.StartsWith("path:", StringComparison.Ordinal) ? group.Key : null, PinName = group.Name };
        return new(row, rx, tx, received, sent, tcp, udp, group.Pids.Min());
    }

    private static IOrderedEnumerable<ConnectionValue> OrderConnections(IEnumerable<ConnectionValue> values, string sort)
    {
        return sort == "name" ? values.OrderBy(v => v.Row.Cells[0], StringComparer.OrdinalIgnoreCase) : sort == "pid" ? values.OrderBy(v => v.Pid) :
            values.OrderByDescending(v => sort switch { "send" => v.Tx, "received" => v.Received, "sent" => v.Sent, "tcp" => v.Tcp, "udp" => v.Udp, _ => v.Rx });
    }

}

using System.Text;
using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using Avalonia.Media;
using MonCore.MacOS;
using MonCore.Monitoring;

namespace MacMon;

public sealed record ConnectionRow(string Key, ProcessUsage Owner, IReadOnlyList<ProcessUsage> Members,
    IReadOnlyList<NetworkConnection> Endpoints, bool Pinned) : INotifyPropertyChanged
{
    public ProcessUsage Owner { get; set; } = Owner;
    public IReadOnlyList<ProcessUsage> Members { get; set; } = Members;
    public IReadOnlyList<NetworkConnection> Endpoints { get; set; } = Endpoints;
    public bool Pinned { get; set; } = Pinned;
    public event PropertyChangedEventHandler? PropertyChanged;
    // A presentation clone must not retain another row's UI subscriptions.
    private ConnectionRow(ConnectionRow original)
    {
        Key = original.Key;
        Refresh(original);
    }
    [MemberNotNull(nameof(Owner), nameof(Members), nameof(Endpoints), nameof(TrafficTrail), nameof(TrafficWindowLabel))]
    internal void Refresh(ConnectionRow next)
    {
        Owner = next.Owner; Members = next.Members; Endpoints = next.Endpoints; Pinned = next.Pinned;
        Incomplete = next.Incomplete; EndpointCountsAvailable = next.EndpointCountsAvailable;
        TrafficIncomplete = next.TrafficIncomplete; TrafficIsRate = next.TrafficIsRate;
        ReceiveRateValue = next.ReceiveRateValue; SendRateValue = next.SendRateValue;
        ReceiveValue = next.ReceiveValue; SendValue = next.SendValue;
        ReceivedBytes = next.ReceivedBytes; SentBytes = next.SentBytes; TrafficTrail = next.TrafficTrail;
        TrafficWindowLabel = next.TrafficWindowLabel; TrafficRetainedSeconds = next.TrafficRetainedSeconds;
        PropertyChanged?.Invoke(this, new(null));
    }
    public string Name => Owner.AppName.Length > 0 ? Owner.AppName : Owner.Name;
    public string Path => Owner.ImagePath;
    public IImage? Icon => ApplicationIcons.For(Path);
    public string Pids => string.Join(", ", Members.Select(p => p.ProcessId).Distinct().Order());
    public bool Incomplete { get; set; }
    public bool EndpointCountsAvailable { get; set; } = true;
    public bool TrafficIncomplete { get; set; }
    public bool TrafficIsRate { get; set; } = true;
    public double? ReceiveRateValue { get; set; }
    public double? SendRateValue { get; set; }
    public double? ReceiveValue { get; set; }
    public double? SendValue { get; set; }
    public long? ReceivedBytes { get; set; }
    public long? SentBytes { get; set; }
    public ProcessTrail TrafficTrail { get; set; } = new([]);
    public string TrafficWindowLabel { get; set; } = "Session bytes";
    public double? TrafficRetainedSeconds { get; set; }
    public string ReceiveRateText => ReceiveRateValue is { } value ? (TrafficIncomplete ? "≈ " : "") + TableUnits.IoRate(value) : "—";
    public string SendRateText => SendRateValue is { } value ? (TrafficIncomplete ? "≈ " : "") + TableUnits.IoRate(value) : "—";
    public string ReceivedBytesText => ReceivedBytes is { } value ? (TrafficIncomplete ? "≈ " : "") + TableUnits.IoTotal(value) : "—";
    public string SentBytesText => SentBytes is { } value ? (TrafficIncomplete ? "≈ " : "") + TableUnits.IoTotal(value) : "—";
    public string ReceiveText => TrafficText(ReceiveValue);
    public string SendText => TrafficText(SendValue);
    private string TrafficText(double? value) => value is not { } number ? "—" : (TrafficIncomplete ? "≈ " : "") +
        (TrafficIsRate ? TableUnits.IoRate(number) : TrafficBytes(number));
    public static string TrafficBytes(double value) => TableUnits.IoTotal(value);
    public string TcpText => !EndpointCountsAvailable ? "—" : (Incomplete ? "≈ " : "") + TcpCount.ToString("N0");
    public string UdpText => !EndpointCountsAvailable ? "—" : (Incomplete ? "≈ " : "") + UdpCount.ToString("N0");
    public int TcpCount => Endpoints.Count(endpoint => endpoint.Protocol == TransportProtocol.Tcp);
    public int UdpCount => Endpoints.Count - TcpCount;
    public string PinAction => Pinned ? "★" : "☆";
    public string PinActionName => !CanPin ? UiText.Get("Pinning requires a readable executable path.") : UiText.Format("{0} {1}", UiText.Get(Pinned ? "Unpin" : "Pin"), Name);
    public bool CanPin => Path.StartsWith('/') && !Path.Any(char.IsControl);
    public string Description => Path.Length == 0 ? UiText.Get("Executable path unavailable; grouped by process lifetime.") : Path;
    public string AccessibilityName => string.Join(" · ", new[]
    {
        Name, UiText.Format("PID {0}", Pids),
        "TCP " + Available(TcpText), "UDP " + Available(UdpText),
        Incomplete ? UiText.Get("Partial coverage: some process descriptors or sockets could not be read.") : "",
        UiText.Format("Receive/s: {0} · Send/s: {1}", Available(ReceiveRateText), Available(SendRateText)),
        UiText.Get(TrafficWindowLabel), UiText.Get("Received") + " " + Available(ReceivedBytesText),
        UiText.Get("Sent") + " " + Available(SentBytesText),
        TrafficIncomplete ? UiText.Get("Incomplete") : ""
    }.Where(text => text.Length > 0));
    private static string Available(string text) => text == "—" ? UiText.Get("Unavailable") : text;
    public override string ToString() => AccessibilityName;
}

/// <summary>Exact executable grouping; endpoint counts never imply bandwidth or bytes transferred.</summary>
public static class ConnectionsPresentation
{
    public static string Key(ProcessUsage owner) => MacFrameSource.IdentityPolicy.ExecutableKey(owner);
    public static ConnectionRow[] All(ConnectionCapture? capture, IReadOnlyList<string> pins,
        IReadOnlyList<ConnectionCapture>? history = null, int trafficSeconds = 0)
    {
        if (capture is null) return [];
        var frame = capture.Connections;
        var rows = EndpointRows(capture, pins);
        foreach (var (key, traffic) in ConnectionTrafficPresentation.Groups(capture, history ?? [], trafficSeconds))
        {
            if (!rows.TryGetValue(key, out var row))
            {
                var owner = traffic.Owners[0];
                row = new(key, owner, traffic.Owners, [], owner.ImagePath.Length > 0 && pins.Contains(owner.ImagePath, StringComparer.Ordinal))
                { EndpointCountsAvailable = frame?.Available == true, Incomplete = frame?.PartiallyAvailable == true };
            }
            rows[key] = WithTraffic(row, traffic, trafficSeconds);
        }
        return rows.Values.ToArray();
    }
    private static ConnectionRow WithTraffic(ConnectionRow row, ConnectionTrafficGroup traffic, int trafficSeconds)
    {
        return row with
        {
            Members = row.Members.Concat(traffic.Owners).DistinctBy(owner => owner.Identity).ToArray(),
            TrafficIsRate = trafficSeconds == 0, TrafficIncomplete = traffic.Incomplete,
            TrafficRetainedSeconds = traffic.RetainedSeconds,
            ReceivedBytes = traffic.Received, SentBytes = traffic.Sent,
            ReceiveRateValue = traffic.ReceiveRate, SendRateValue = traffic.SendRate,
            TrafficWindowLabel = trafficSeconds switch { 1800 => "30 min bytes", 60 => "1 min bytes", 300 => "5 min bytes", 600 => "10 min bytes", _ => "Session bytes" },
            ReceiveValue = trafficSeconds == 0 ? traffic.ReceiveRate : traffic.Received,
            SendValue = trafficSeconds == 0 ? traffic.SendRate : traffic.Sent
        };
    }
    private static Dictionary<string, ConnectionRow> EndpointRows(ConnectionCapture capture, IReadOnlyList<string> pins)
    {
        var frame = capture.Connections;
        var rows = new Dictionary<string, ConnectionRow>(StringComparer.Ordinal);
        if (frame?.Available != true) return rows;
        var owners = new Dictionary<ProcessLifetimeIdentity, (ProcessUsage Owner, EndpointGroup? Group)>();
        foreach (var owner in capture.Owners)
            owners.TryAdd(owner.Identity, (owner, null));
        var groups = new Dictionary<string, EndpointGroup>(StringComparer.Ordinal);
        foreach (var endpoint in frame.Connections)
        {
            if (endpoint.Identity is not { } identity || !owners.TryGetValue(identity, out var entry)) continue;
            var group = entry.Group;
            if (group is null)
            {
                var key = Key(entry.Owner);
                if (!groups.TryGetValue(key, out group)) groups.Add(key, group = new());
                // Each lifetime enters its group only on its first endpoint. Keep
                // the association for later endpoints without rehashing the path.
                group.Members.Add(entry.Owner);
                owners[identity] = (entry.Owner, group);
            }
            group.Endpoints.Add(endpoint);
        }
        foreach (var (key, group) in groups)
        {
            var members = group.Members.ToArray();
            var path = members[0].ImagePath;
            rows.Add(key, new(key, members[0], members, group.Endpoints.ToArray(),
                path.Length > 0 && pins.Contains(path, StringComparer.Ordinal)) { Incomplete = frame.PartiallyAvailable });
        }
        return rows;
    }
    private sealed class EndpointGroup
    {
        internal readonly List<ProcessUsage> Members = [];
        internal readonly List<NetworkConnection> Endpoints = [];
    }
    public static ConnectionRow[] Rows(IReadOnlyList<ConnectionRow> all, IReadOnlyList<string> pins, string search,
        bool appsOnly, bool pinnedOnly, int sort, bool ascending, int limit)
    {
        var query = search.Trim();
        var matching = all.Where(row => (!appsOnly || TablePresentation.ApplicationBundle(row.Path) is not null) &&
            (!pinnedOnly || row.Pinned) && Matches(row, query)).ToArray();
        var ranked = matching.Where(row => !row.Pinned);
        double? Value(ConnectionRow row) => sort switch
        { 0 => row.EndpointCountsAvailable ? row.TcpCount : null, 1 => row.EndpointCountsAvailable ? row.UdpCount : null,
            3 => row.ReceiveRateValue, 4 => row.SendRateValue, 5 => row.ReceivedBytes, 6 => row.SentBytes, _ => 0 };
        var ordered = sort == 2 ? ascending ? ranked.OrderBy(row => row.Name, StringComparer.OrdinalIgnoreCase)
                : ranked.OrderByDescending(row => row.Name, StringComparer.OrdinalIgnoreCase)
            : ranked.OrderBy(row => Value(row) is null).ThenBy(row => row, Comparer<ConnectionRow>.Create((a, b) =>
                ascending ? Nullable.Compare(Value(a), Value(b)) : Nullable.Compare(Value(b), Value(a))));
        var capped = TablePresentation.NormalizeLimit(limit);
        return [.. matching.Where(row => row.Pinned).OrderBy(row => IndexOf(pins, row.Path)),
            .. ordered.ThenBy(row => row.Key, StringComparer.Ordinal).Take(capped == 0 ? int.MaxValue : capped)];
    }
    private static bool Matches(ConnectionRow row, string query) =>
        query.StartsWith("path:", StringComparison.OrdinalIgnoreCase) ? row.Path == query[5..] : query.Length == 0 ||
        row.Name.Contains(query, StringComparison.OrdinalIgnoreCase) || row.Path.Contains(query, StringComparison.OrdinalIgnoreCase) ||
        row.Pids.Contains(query, StringComparison.OrdinalIgnoreCase) || row.Endpoints.Any(endpoint =>
            endpoint.LocalEndpoint.ToString().Contains(query, StringComparison.OrdinalIgnoreCase) ||
            endpoint.RemoteEndpoint?.ToString().Contains(query, StringComparison.OrdinalIgnoreCase) == true);

    private static int IndexOf(IReadOnlyList<string> pins, string path)
    {
        for (var i = 0; i < pins.Count; i++) if (pins[i] == path) return i;
        return int.MaxValue;
    }
    public static string Coverage(ConnectionCapture? capture)
    {
        var text = capture?.Connections is not { } frame ? UiText.Get("Connection observations are not retained for this sample.")
            : UiText.Format("Unavailable processes: {0} · unavailable sockets: {1} · scan limit: {2}",
                frame.UnavailableProcesses, frame.UnavailableSockets, UiText.Get(frame.LimitReached ? "Yes" : "No"));
        if (capture?.Network is not { } network) return text;
        text += "\n" + UiText.Get("Traffic totals are observed transport bytes, including loopback. Coverage is incomplete; payloads are not read.");
        foreach (var (reason, label) in new[]
        {
            (ProcessNetworkIncompleteReason.OwnershipUnavailable, "Some flow owners could not be verified."),
            (ProcessNetworkIncompleteReason.NativeLoss, "Native traffic messages were lost or a provider was unavailable."),
            (ProcessNetworkIncompleteReason.InvalidEvent, "A traffic counter or message was invalid."),
            (ProcessNetworkIncompleteReason.ClockDiscontinuity, "Traffic intervals cross a sampling, clock or wake gap."),
            (ProcessNetworkIncompleteReason.CapacityExceeded, "The bounded traffic inventory reached its capacity.")
        }) if (network.IncompleteReasons.HasFlag(reason)) text += "\n" + UiText.Get(label);
        return text;
    }
    public static string Details(ConnectionRow row, ConnectionCapture capture, bool historical)
    {
        var text = new StringBuilder();
        text.AppendLine(row.Name); text.AppendLine(row.Path.Length > 0 ? row.Path : UiText.Get("Executable path unavailable"));
        text.AppendLine(UiText.Format("Observed: {0}", capture.Sample.Timestamp.ToString("yyyy-MM-dd HH:mm:ss zzz")));
        text.AppendLine(UiText.Get(historical ? "Captured endpoint observations" : "Live endpoint observations"));
        text.AppendLine(UiText.Format("Processes: {0}", row.Pids));
        text.AppendLine(UiText.Get("UDP has no reported remote endpoint or TCP state."));
        text.AppendLine(capture.Network is null ? UiText.Get("Per-app traffic is off or was not observed for this capture.") :
            UiText.Get("Traffic totals are observed transport bytes, including loopback. Coverage is incomplete; payloads are not read."));
        text.AppendLine(UiText.Format("Receive/s: {0} · Send/s: {1}", row.ReceiveRateText, row.SendRateText));
        text.AppendLine(UiText.Format("Received: {0} · Sent: {1}", row.ReceivedBytesText, row.SentBytesText));
        if (row.ReceivedBytes is { } rx && row.SentBytes is { } tx)
            text.AppendLine(UiText.Get(row.TrafficWindowLabel)).AppendLine(UiText.Format("Observed byte totals: received {0}; sent {1}", rx, tx));
        if (row.TrafficRetainedSeconds is { } span)
            text.AppendLine(UiText.Format("Retained traffic span: {0:F1}s", span))
                .AppendLine(UiText.Get("Byte windows exclude earlier bytes first discovered late; session totals keep them."));
        text.AppendLine(UiText.Get("Counts describe process/socket observations. A socket shared between processes can appear under each owner."));
        text.AppendLine(Coverage(capture));
        foreach (var endpoint in row.Endpoints)
            text.AppendLine($"PID {endpoint.ProcessId} · {endpoint.Protocol} · {endpoint.LocalEndpoint} → {endpoint.RemoteEndpoint?.ToString() ?? "—"} · {State(endpoint)}");
        return text.ToString();
    }
    public static string State(NetworkConnection endpoint) => endpoint.State is { } state ? UiText.Get(state.ToString()) : "—";
    public static ProcessUsage? NavigationTarget(ConnectionRow row, MonitorSample? live) => live?.Processes.FirstOrDefault(process =>
        row.Members.Any(member => member.Identity == process.Identity && member.ImagePath == process.ImagePath));
}

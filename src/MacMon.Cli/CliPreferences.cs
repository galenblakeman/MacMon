using System.Text.Json.Serialization;
using MacMon.Runtime;

namespace MacMon.Cli;

internal sealed record CliPin(string Id, bool Grouped, string Key, string Name, string BootScope)
{
    internal bool FollowsExecutable => Key.StartsWith("path:", StringComparison.Ordinal);
    internal bool SameTarget(bool grouped, string key, string boot) => Grouped == grouped && Key == key && (FollowsExecutable || BootScope == boot);
    internal static bool ValidKey(bool grouped, string key)
    {
        if (key is null || key.Length is < 1 or > 4096 || key.Any(c => char.IsControl(c) || char.GetUnicodeCategory(c) == System.Globalization.UnicodeCategory.Format)) return false;
        if (key.StartsWith("path:", StringComparison.Ordinal)) return Path.IsPathFullyQualified(key[5..]);
        if (grouped)
        {
            if (!key.StartsWith("lifetime:", StringComparison.Ordinal)) return false;
            key = key[9..];
        }
        var parts = key.Split(':');
        if (parts.Length != 3 || parts[0] != "UnixMicroseconds" || !int.TryParse(parts[1], out var pid) ||
            pid.ToString(System.Globalization.CultureInfo.InvariantCulture) != parts[1]) return false;
        try { return MacMonitor.Identity(pid, parts[2], parts[0]) is not null; }
        catch (ArgumentException) { return false; }
    }
}

internal sealed record CliViewPreferences(int Top = 10, string Filter = "", bool AppsOnly = false, bool PinnedOnly = false);

internal sealed record CliPreferences
{
    [JsonRequired] public int Version { get; init; } = 1;
    [JsonRequired] public string IdentityPolicy { get; init; } = "exact-paths";
    public int Top { get; init; } = 10;
    public string Tab { get; init; } = "processes";
    public string Filter { get; init; } = "";
    public bool Grouped { get; init; }
    public bool PinnedOnly { get; init; }
    public bool NoColor { get; init; }
    public string ProcessSort { get; init; } = "cpu";
    public string UsageSort { get; init; } = "cpu-time";
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? TrafficSort { get; init; } // Legacy Traffic tab only
    public bool TrafficEnabled { get; init; } = true;
    public int TrafficSeconds { get; init; } = 300;
    public string[] ConnectionPins { get; init; } = [];
    public bool AppsOnly { get; init; }
    public bool IncludeWorkers { get; init; } = true;
    public int JobStatus { get; init; }
    public string ConnectionSort { get; init; } = "receive";
    public string JobSort { get; init; } = "cpu";
    public Dictionary<string, CliViewPreferences> Views { get; init; } = [];
    public string[] JobPins { get; init; } = [];
    public CliPin[] Pins { get; init; } = [];

    internal CliPreferences Validated()
    {
        if (Version != 1 || IdentityPolicy != "exact-paths" || Top is < 0 or > 1000 ||
            (Tab != "traffic" && !WatchState.Tabs.Contains(Tab)) || Filter is null || Filter.Length > 256 || MacText.Safe(Filter) != Filter ||
            !WatchState.ProcessSorts.Contains(ProcessSort) || !WatchState.UsageSorts.Contains(UsageSort) || TrafficSort is not (null or "receive" or "send" or "received" or "sent") ||
            Pins is null || Pins.Length > 256) throw new InvalidDataException("Invalid or unsupported CLI preferences.");
        if (TrafficSeconds is not (0 or 60 or 300 or 1800) || ConnectionPins is null || ConnectionPins.Length > 256 || ConnectionPins.Distinct(StringComparer.Ordinal).Count() != ConnectionPins.Length || ConnectionPins.Any(key => !CliPin.ValidKey(false, key) || !key.StartsWith("path:", StringComparison.Ordinal))) throw new InvalidDataException("Invalid traffic preferences.");
        if (!WatchState.ConnectionSorts.Contains(ConnectionSort) || JobStatus is < 0 or > 2 || JobSort is not ("cpu" or "memory" or "io" or "name") || Views is null ||
            Views.Any(pair => (pair.Key != "traffic" && !WatchState.Tabs.Contains(pair.Key)) || pair.Value is null || pair.Value.Top is < 0 or > 1000 || pair.Value.Filter is null || pair.Value.Filter.Length > 256 || MacText.Safe(pair.Value.Filter) != pair.Value.Filter))
            throw new InvalidDataException("Invalid CLI tab preferences.");
        if (JobPins is null || JobPins.Length + Pins.Length + ConnectionPins.Length > 256 || JobPins.Distinct(StringComparer.Ordinal).Count() != JobPins.Length ||
            JobPins.Any(label => string.IsNullOrWhiteSpace(label) || label.Length > 512 || MacText.Safe(label) != label)) throw new InvalidDataException("Invalid job pins.");
        var ids = new HashSet<string>(StringComparer.Ordinal); var targets = new HashSet<string>(StringComparer.Ordinal);
        foreach (var pin in Pins)
        {
            if (pin is null || !Guid.TryParseExact(pin.Id, "D", out _) || !ids.Add(pin.Id) ||
                pin.Name is null || string.IsNullOrWhiteSpace(pin.Name) || MacText.Safe(pin.Name) != pin.Name ||
                pin.BootScope is null || !(Guid.TryParseExact(pin.BootScope, "D", out _) || pin.BootScope.StartsWith("session:", StringComparison.Ordinal) && Guid.TryParseExact(pin.BootScope[8..], "D", out _)) ||
                !CliPin.ValidKey(pin.Grouped, pin.Key) || !targets.Add($"{pin.Grouped}:{(pin.FollowsExecutable ? "" : pin.BootScope)}:{pin.Key}"))
                throw new InvalidDataException("Invalid saved CLI pin.");
        }
        var views = new Dictionary<string, CliViewPreferences>(Views);
        if (views.Remove("traffic", out var legacy) && (Tab == "traffic" || !views.ContainsKey("connections")))
            views["connections"] = legacy;
        return this with
        {
            Pins = Pins.ToArray(), Views = views, TrafficSort = null,
            Tab = Tab == "traffic" ? "connections" : Tab,
            ConnectionSort = Tab == "traffic" ? TrafficSort ?? "receive" : ConnectionSort
        };
    }
}

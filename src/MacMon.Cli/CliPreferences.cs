using System.Text.Json.Serialization;
using MacMon.Runtime;

namespace MacMon.Cli;

internal sealed record CliPin(string Id, bool Grouped, string Key, string Name, string BootScope)
{
    internal bool FollowsExecutable => Grouped && Key.StartsWith("path:", StringComparison.Ordinal);
    internal bool SameTarget(bool grouped, string key, string boot) => Grouped == grouped && Key == key && (FollowsExecutable || BootScope == boot);
    internal static bool ValidKey(bool grouped, string key)
    {
        if (key is null || key.Length is < 1 or > 4096 || key.Any(c => char.IsControl(c) || char.GetUnicodeCategory(c) == System.Globalization.UnicodeCategory.Format)) return false;
        if (grouped && key.StartsWith("path:", StringComparison.Ordinal)) return Path.IsPathFullyQualified(key[5..]);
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

internal sealed record CliPreferences
{
    [JsonRequired] public int Version { get; init; } = 1;
    [JsonRequired] public string IdentityPolicy { get; init; } = "exact-paths";
    public int Top { get; init; } = 20;
    public string Tab { get; init; } = "processes";
    public string Filter { get; init; } = "";
    public bool Grouped { get; init; }
    public bool PinnedOnly { get; init; }
    public bool NoColor { get; init; }
    public string ProcessSort { get; init; } = "cpu";
    public string UsageSort { get; init; } = "cpu-time";
    public string TrafficSort { get; init; } = "receive";
    public CliPin[] Pins { get; init; } = [];

    internal CliPreferences Validated()
    {
        if (Version != 1 || IdentityPolicy != "exact-paths" || Top is < 1 or > 200 ||
            !WatchState.Tabs.Contains(Tab) || Filter is null || Filter.Length > 256 || MacText.Safe(Filter) != Filter ||
            !WatchState.ProcessSorts.Contains(ProcessSort) || !WatchState.UsageSorts.Contains(UsageSort) || !WatchState.TrafficSorts.Contains(TrafficSort) ||
            Pins is null || Pins.Length > 256) throw new InvalidDataException("Invalid or unsupported CLI preferences.");
        var ids = new HashSet<string>(StringComparer.Ordinal); var targets = new HashSet<string>(StringComparer.Ordinal);
        foreach (var pin in Pins)
        {
            if (pin is null || !Guid.TryParseExact(pin.Id, "D", out _) || !ids.Add(pin.Id) ||
                pin.Name is null || string.IsNullOrWhiteSpace(pin.Name) || MacText.Safe(pin.Name) != pin.Name ||
                pin.BootScope is null || !(Guid.TryParseExact(pin.BootScope, "D", out _) || pin.BootScope.StartsWith("session:", StringComparison.Ordinal) && Guid.TryParseExact(pin.BootScope[8..], "D", out _)) ||
                !CliPin.ValidKey(pin.Grouped, pin.Key) || !targets.Add($"{pin.Grouped}:{(pin.FollowsExecutable ? "" : pin.BootScope)}:{pin.Key}"))
                throw new InvalidDataException("Invalid saved CLI pin.");
        }
        return this with { Pins = Pins.ToArray() };
    }
}

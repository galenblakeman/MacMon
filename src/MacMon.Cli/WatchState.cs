using MonCore.Terminal;
using MacMon.Runtime;
using MonCore.MacOS;

namespace MacMon.Cli;

public sealed record WatchOptions(int Top = 10, string Sort = "auto", string Filter = "", string Tab = "processes",
    bool NoColor = false, bool IncludeEndpoints = false, MacMonitorOptions? Monitoring = null, bool Grouped = false, bool PinnedOnly = false, MacWatchRecordingOptions? Recording = null, bool AppsOnly = false, bool IncludePaths = false);

/// <summary>Terminal-owner state. Selecting a row follows its full identity across refreshes.</summary>
internal sealed partial class WatchState
{
    internal static readonly string[] Tabs = ["processes", "jobs", "connections", "usage", "hardware", "traffic"];
    internal static readonly string[] ProcessSorts = ["cpu", "memory", "io", "threads"];
    internal static readonly string[] UsageSorts = ["cpu-time", "io", "processes", "last-active"];
    internal static readonly string[] TrafficSorts = ["receive", "send", "received", "sent"];
    private readonly Dictionary<string, (string? Key, int Offset)> _selection = new();
    internal WatchState(WatchOptions options, CliPreferences? preferences = null, string? bootScope = null)
    {
        if (options.Top is < 0 or > 1000 || options.Filter is null || options.Filter.Length > 256 ||
            !Tabs.Contains(options.Tab)) throw new ArgumentException("Invalid watch options.");
        preferences = preferences?.Validated();
        BootScope = bootScope ?? MacBootIdentity.Read() ?? "session:" + Guid.NewGuid().ToString("D");
        _pins.AddRange(preferences?.Pins ?? []); _jobPins.AddRange(preferences?.JobPins ?? []); _connectionPins.AddRange(preferences?.ConnectionPins ?? []);
        ProcessSort = preferences?.ProcessSort ?? "cpu"; UsageSort = preferences?.UsageSort ?? "cpu-time";
        TrafficSort = preferences?.TrafficSort ?? "receive"; TrafficSeconds = preferences?.TrafficSeconds ?? 300; TrafficEnabled = options.Monitoring?.Traffic ?? false;
        PinnedOnly = options.PinnedOnly; NoColor = options.NoColor;
        if (preferences is not null)
        {
            foreach (var pair in preferences.Views) _views[pair.Key] = pair.Value;
            IncludeWorkers = preferences.IncludeWorkers; JobStatus = preferences.JobStatus; JobSort = preferences.JobSort; ConnectionSort = preferences.ConnectionSort;
        }
        AppsOnly = options.AppsOnly; Grouped = options.Grouped; Top = options.Top; Filter = Draft = options.Filter; Tab = options.Tab;
        var choices = Tab == "usage" ? UsageSorts : Tab == "traffic" ? TrafficSorts : Tab == "jobs" ? ["cpu", "memory", "io", "name"] : Tab == "connections" ? ["receive", "send", "received", "sent", "tcp", "udp", "pid", "name"] : ProcessSorts;
        if (options.Sort != "auto" && (!choices.Contains(options.Sort) || Tab == "hardware"))
            throw new ArgumentException("Sort is not supported for this watch tab.");
        if (options.Sort != "auto")
        {
            if (Tab == "usage") UsageSort = options.Sort;
            else if (Tab == "traffic") TrafficSort = options.Sort;
            else if (Tab == "jobs") JobSort = options.Sort;
            else if (Tab == "connections") ConnectionSort = options.Sort;
            else ProcessSort = options.Sort;
        }
    }

    internal bool Grouped { get; private set; }
    internal int Top { get; private set; }
    internal string Tab { get; private set; }
    internal string Filter { get; private set; }
    internal string Draft { get; private set; }
    internal string ProcessSort { get; private set; } = "cpu";
    internal string UsageSort { get; private set; } = "cpu-time";
    internal string TrafficSort { get; private set; } = "receive";
    internal bool Editing { get; private set; }
    internal bool Paused { get; private set; }
    internal bool Quit { get; private set; }
    internal bool Help { get; private set; }
    internal bool RefreshRequested { get; set; }
    internal TerminalTable Table { get; private set; } = new(["Status"], []);
    internal string? SelectedKey => _selection.GetValueOrDefault(Tab).Key;
    internal int Offset => _selection.GetValueOrDefault(Tab).Offset;

    internal void SetTable(TerminalTable table, int pageSize)
    {
        var selected = SelectedKey;
        var target = Table.Rows.FirstOrDefault(row => row.Key == selected)?.PinIdentity;
        Table = Tab == "processes" ? ApplyPins(table) : Tab == "jobs" ? ApplyJobPins(table) : table;
        if (Tab == "processes" && target is not null && !Table.Rows.Any(row => row.Key == selected))
            selected = Table.Rows.FirstOrDefault(row => row.PinIdentity == target)?.Key ?? selected;
        _selection[Tab] = TerminalNavigation.Reconcile(Table.Rows, selected, Offset, Math.Max(1, pageSize));
    }

    internal bool Handle(ConsoleKeyInfo key, int pageSize)
    {
        pageSize = Math.Max(1, pageSize);
        if (Editing)
        {
            if (key.Key == ConsoleKey.Escape) { Editing = false; Draft = Filter; }
            else if (key.Key == ConsoleKey.Enter) { Editing = false; Filter = Draft; _selection.Clear(); RefreshRequested = true; }
            else if (key.Key == ConsoleKey.Backspace) { if (Draft.Length > 0) Draft = Draft[..^1]; }
            else if (!char.IsControl(key.KeyChar) && Draft.Length < 256) Draft += key.KeyChar;
            return true;
        }
        if (key.KeyChar is 'q' or 'Q') { Quit = true; return true; }
        if (key.Key == ConsoleKey.Escape) { if (Help) Help = false; else if (Details) Details = false; else Quit = true; return true; }
        if (key.KeyChar == '?') { Help = !Help; ResetDetailScroll(); return true; }
        if (Help) return HandleHelp(key, pageSize);
        if (Details) return HandleDetails(key, pageSize);
        if (key.Key == ConsoleKey.Enter) { OpenDetails(); return true; }
        if (key.KeyChar is '[' or ']' || key.Modifiers.HasFlag(ConsoleModifiers.Alt) && key.Key is ConsoleKey.LeftArrow or ConsoleKey.RightArrow)
        {
            HistoryStep += key.KeyChar == '[' || key.Key == ConsoleKey.LeftArrow ?
                (key.Modifiers.HasFlag(ConsoleModifiers.Alt) ? -60 : -1) : (key.Modifiers.HasFlag(ConsoleModifiers.Alt) ? 60 : 1);
            return true;
        }
        if (key.Key == ConsoleKey.LeftArrow || key.Key == ConsoleKey.RightArrow)
        { ColumnOffset = Math.Clamp(ColumnOffset + (key.Key == ConsoleKey.LeftArrow ? -1 : 1), 0, Math.Max(0, Table.Columns.Length - 2)); return true; }
        if (Tab != "hardware" && key.KeyChar is 't' or 'T')
        { int[] limits = [5, 10, 15, 20, 50, 0]; Top = limits[(Array.IndexOf(limits, Top) + 1) % limits.Length]; return true; }
        if (Tab is "processes" or "connections" or "usage" or "traffic" && key.KeyChar is 'a' or 'A') { AppsOnly = !AppsOnly; _selection.Remove(Tab); return true; }
        if (Tab == "jobs" && key.KeyChar is 'w' or 'W') { IncludeWorkers = !IncludeWorkers; return true; }
        if (Tab == "jobs" && key.KeyChar is 's' or 'S') { JobStatus = (JobStatus + 1) % 3; return true; }
        if (Tab == "jobs" && key.KeyChar is 'o' or 'O') { JobSort = JobSort == "cpu" ? "memory" : JobSort == "memory" ? "io" : JobSort == "io" ? "name" : "cpu"; return true; }
        if (key.KeyChar is 'u' or 'U') { UsageSeconds = UsageSeconds == 60 ? 300 : UsageSeconds == 300 ? 1800 : 60; return true; }
        if (key.KeyChar is >= '1' and <= '6')
        {
            var index = key.KeyChar - '1';
            var sorts = Tab == "usage" ? UsageSorts : Tab == "traffic" ? TrafficSorts : Tab == "jobs" ? new[] { "cpu", "memory", "io", "name" } : Tab == "connections" ? new[] { "receive", "send", "received", "sent", "tcp", "udp" } : ProcessSorts;
            if (index < sorts.Length)
            { if (Tab == "usage") UsageSort = sorts[index]; else if (Tab == "traffic") TrafficSort = sorts[index]; else if (Tab == "jobs") JobSort = sorts[index]; else if (Tab == "connections") ConnectionSort = sorts[index]; else if (Tab == "processes") ProcessSort = sorts[index]; ColumnOffset = Math.Max(0, index); }
            return true;
        }
        if (key.KeyChar == '/') { Editing = true; Draft = Filter; return true; }
        if (key.Key == ConsoleKey.Spacebar) { if (HistoricalSequence is not null) { HistoricalSequence = null; Paused = false; } else Paused = !Paused; return true; }
        if (key.KeyChar is 'b' or 'B') { TrafficEnabled = !TrafficEnabled; TrafficToggleRequested = true; return true; }
        if (key.KeyChar is 'r' or 'R')
        { if (Tab is "traffic" or "connections") TrafficSeconds = TrafficSeconds == 0 ? 60 : TrafficSeconds == 60 ? 300 : TrafficSeconds == 300 ? 1800 : 0; else RefreshRequested = true; return true; }
        if (Tab is "connections" or "traffic" && key.KeyChar is 'p' or 'P') { ToggleConnectionPin(); return true; }
        if (Tab == "jobs" && key.KeyChar is 'p' or 'P') { ToggleJobPin(); return true; }
        if (Tab == "processes" && key.KeyChar is 'p' or 'P') { TogglePin(); return true; }
        if (Tab is "processes" or "jobs" or "connections" or "traffic" && key.KeyChar is 'n' or 'N')
        { PinnedOnly = !PinnedOnly; _selection.Remove(Tab); return true; }
        if (key.KeyChar is 'g' or 'G' && Tab == "processes")
        {
            Grouped = !Grouped; _selection.Remove("processes"); Table = new(["Status"], []); return true;
        }
        if (key.KeyChar is 's' or 'S')
        {
            if (Tab == "processes") ProcessSort = ProcessSorts[(Array.IndexOf(ProcessSorts, ProcessSort) + 1) % ProcessSorts.Length];
            if (Tab == "usage") UsageSort = UsageSorts[(Array.IndexOf(UsageSorts, UsageSort) + 1) % UsageSorts.Length];
            if (Tab == "connections") ConnectionSort = ConnectionSort == "pid" ? "name" : "pid";
            if (Tab == "traffic") TrafficSort = TrafficSorts[(Array.IndexOf(TrafficSorts, TrafficSort) + 1) % TrafficSorts.Length];
            return true;
        }
        if (key.Key == ConsoleKey.Tab || key.Key is >= ConsoleKey.F1 and <= ConsoleKey.F6)
        {
            RememberView();
            Tab = key.Key == ConsoleKey.Tab ? Tabs[(Array.IndexOf(Tabs, Tab) +
                (key.Modifiers.HasFlag(ConsoleModifiers.Shift) ? Tabs.Length - 1 : 1)) % Tabs.Length] : Tabs[key.Key - ConsoleKey.F1];
            RestoreView(); ColumnOffset = 0; Help = false; RefreshRequested = true;
            // A key batch can navigate before the next render. Never apply old-tab rows to the new tab.
            Table = new(["Status"], []);
            return true;
        }
        var delta = key.Key switch
        { ConsoleKey.UpArrow => -1, ConsoleKey.DownArrow => 1, ConsoleKey.PageUp => -pageSize,
            ConsoleKey.PageDown => pageSize, ConsoleKey.Home => -Table.Rows.Count, ConsoleKey.End => Table.Rows.Count, _ => 0 };
        if (delta == 0) return false;
        _selection[Tab] = TerminalNavigation.Move(Table.Rows, SelectedKey, Offset, pageSize, delta);
        return true;
    }
}

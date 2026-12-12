using MonCore.Terminal;
using MacMon.Runtime;
using MonCore.MacOS;

namespace MacMon.Cli;

public sealed record WatchOptions(int Top = 10, string Sort = "auto", string Filter = "", string Tab = "processes",
    bool NoColor = false, bool IncludeEndpoints = false, MacMonitorOptions? Monitoring = null, bool Grouped = false, bool PinnedOnly = false, MacWatchRecordingOptions? Recording = null, bool AppsOnly = false, bool IncludePaths = false);

/// <summary>Terminal-owner state. Selecting a row follows its full identity across refreshes.</summary>
internal sealed partial class WatchState
{
    internal static readonly string[] Tabs = ["processes", "jobs", "connections", "usage", "hardware"];
    internal static readonly string[] ProcessSorts = ["cpu", "memory", "io", "threads"];
    internal static readonly string[] UsageSorts = ["cpu-time", "io", "processes", "last-active"];
    internal static readonly string[] ConnectionSorts = ["receive", "send", "received", "sent", "tcp", "udp", "pid", "name"];
    private readonly Dictionary<string, (string? Key, int Offset)> _selection = new();
    internal WatchState(WatchOptions options, CliPreferences? preferences = null, string? bootScope = null)
    {
        if (options.Top is < 0 or > 1000 || options.Filter is null || options.Filter.Length > 256 ||
            !Tabs.Contains(options.Tab)) throw new ArgumentException("Invalid watch options.");
        preferences = preferences?.Validated();
        BootScope = bootScope ?? MacBootIdentity.Read() ?? "session:" + Guid.NewGuid().ToString("D");
        NoColor = options.NoColor;
        LoadPreferences(options, preferences);
        AppsOnly = options.AppsOnly; Grouped = options.Grouped; Top = options.Top; Filter = Draft = options.Filter; Tab = options.Tab;
        ApplyInitialSort(options.Sort);
    }

    private void ApplyInitialSort(string sort)
    {
        var choices = Tab == "usage" ? UsageSorts : Tab == "jobs" ? ["cpu", "memory", "io", "name"] : Tab == "connections" ? ConnectionSorts : ProcessSorts;
        if (sort != "auto" && (!choices.Contains(sort) || Tab == "hardware"))
            throw new ArgumentException("Sort is not supported for this watch tab.");
        if (sort != "auto")
        {
            if (Tab == "usage") UsageSort = sort;
            else if (Tab == "jobs") JobSort = sort;
            else if (Tab == "connections") ConnectionSort = sort;
            else ProcessSort = sort;
        }
    }

    internal bool Grouped { get; private set; }
    internal int Top { get; private set; }
    internal string Tab { get; private set; }
    internal string Filter { get; private set; }
    internal string Draft { get; private set; }
    internal string ProcessSort { get; private set; } = "cpu";
    internal string UsageSort { get; private set; } = "cpu-time";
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
        if (Editing) return HandleEditing(key);
        if (HandleOverlayKeys(key, pageSize)) return true;
        if (HandleHistoryKeys(key)) return true;
        if (HandleViewOptions(key)) return true;
        if (HandleSortSelection(key)) return true;
        if (HandleCollectionKeys(key)) return true;
        if (HandlePinKeys(key)) return true;
        if (HandleSortCycle(key)) return true;
        return HandleNavigation(key, pageSize);
    }

    private bool HandleEditing(ConsoleKeyInfo key)
    {
        if (key.Key == ConsoleKey.Escape) { Editing = false; Draft = Filter; }
        else if (key.Key == ConsoleKey.Enter) { Editing = false; Filter = Draft; _selection.Clear(); RefreshRequested = true; }
        else if (key.Key == ConsoleKey.Backspace) { if (Draft.Length > 0) Draft = Draft[..^1]; }
        else if (!char.IsControl(key.KeyChar) && Draft.Length < 256) Draft += key.KeyChar;
        return true;
    }

    private bool HandleHistoryKeys(ConsoleKeyInfo key)
    {
        if (key.KeyChar is '[' or ']' || key.Modifiers.HasFlag(ConsoleModifiers.Alt) && key.Key is ConsoleKey.LeftArrow or ConsoleKey.RightArrow)
        {
            HistoryStep += HistoryDelta(key);
            return true;
        }
        if (key.Key == ConsoleKey.LeftArrow || key.Key == ConsoleKey.RightArrow)
        { ColumnOffset = Math.Clamp(ColumnOffset + (key.Key == ConsoleKey.LeftArrow ? -1 : 1), 0, Math.Max(0, Table.Columns.Length - 2)); return true; }
        return false;
    }

    private bool HandleViewOptions(ConsoleKeyInfo key)
    {
        if (Tab != "hardware" && char.ToLowerInvariant(key.KeyChar) == 't')
        { int[] limits = [5, 10, 15, 20, 50, 0]; Top = limits[(Array.IndexOf(limits, Top) + 1) % limits.Length]; return true; }
        if (AppTabs.Contains(Tab) && char.ToLowerInvariant(key.KeyChar) == 'a') { AppsOnly = !AppsOnly; _selection.Remove(Tab); return true; }
        if (HandleJobOptions(key)) return true;
        if (char.ToLowerInvariant(key.KeyChar) == 'u') { UsageSeconds = UsageSeconds == 60 ? 300 : UsageSeconds == 300 ? 1800 : 60; return true; }
        return false;
    }

    private bool HandleJobOptions(ConsoleKeyInfo key)
    {
        if (Tab == "jobs" && char.ToLowerInvariant(key.KeyChar) == 'w') { IncludeWorkers = !IncludeWorkers; return true; }
        if (Tab == "jobs" && char.ToLowerInvariant(key.KeyChar) == 's') { JobStatus = (JobStatus + 1) % 3; return true; }
        if (Tab == "jobs" && char.ToLowerInvariant(key.KeyChar) == 'o') { JobSort = JobSort == "cpu" ? "memory" : JobSort == "memory" ? "io" : JobSort == "io" ? "name" : "cpu"; return true; }
        return false;
    }

    private bool HandleSortSelection(ConsoleKeyInfo key)
    {
        if (key.KeyChar is >= '1' and <= '6')
        {
            var index = key.KeyChar - '1';
            var sorts = Tab == "usage" ? UsageSorts : Tab == "jobs" ? new[] { "cpu", "memory", "io", "name" } : Tab == "connections" ? ConnectionSorts : ProcessSorts;
            if (index < sorts.Length)
            { if (Tab == "usage") UsageSort = sorts[index]; else if (Tab == "jobs") JobSort = sorts[index]; else if (Tab == "connections") ConnectionSort = sorts[index]; else if (Tab == "processes") ProcessSort = sorts[index]; if (Tab != "connections") ColumnOffset = index; }
            return true;
        }
        return false;
    }

    private bool HandleCollectionKeys(ConsoleKeyInfo key)
    {
        if (key.KeyChar == '/') { Editing = true; Draft = Filter; return true; }
        if (key.Key == ConsoleKey.Spacebar) { if (HistoricalSequence is not null) { HistoricalSequence = null; Paused = false; } else Paused = !Paused; return true; }
        if (char.ToLowerInvariant(key.KeyChar) == 'b') { TrafficEnabled = !TrafficEnabled; TrafficToggleRequested = true; return true; }
        if (char.ToLowerInvariant(key.KeyChar) == 'r')
        { if (Tab == "connections") TrafficSeconds = TrafficSeconds == 0 ? 60 : TrafficSeconds == 60 ? 300 : TrafficSeconds == 300 ? 1800 : 0; else RefreshRequested = true; return true; }
        return false;
    }

    private bool HandlePinKeys(ConsoleKeyInfo key)
    {
        if (Tab == "connections" && char.ToLowerInvariant(key.KeyChar) == 'p') { ToggleConnectionPin(); return true; }
        if (Tab == "jobs" && char.ToLowerInvariant(key.KeyChar) == 'p') { ToggleJobPin(); return true; }
        if (Tab == "processes" && char.ToLowerInvariant(key.KeyChar) == 'p') { TogglePin(); return true; }
        if (PinTabs.Contains(Tab) && char.ToLowerInvariant(key.KeyChar) == 'n')
        { PinnedOnly = !PinnedOnly; _selection.Remove(Tab); return true; }
        if (char.ToLowerInvariant(key.KeyChar) == 'g' && Tab == "processes")
        {
            Grouped = !Grouped; _selection.Remove("processes"); Table = new(["Status"], []); return true;
        }
        return false;
    }

    private bool HandleSortCycle(ConsoleKeyInfo key)
    {
        if (char.ToLowerInvariant(key.KeyChar) == 's')
        {
            if (Tab == "processes") ProcessSort = ProcessSorts[(Array.IndexOf(ProcessSorts, ProcessSort) + 1) % ProcessSorts.Length];
            if (Tab == "usage") UsageSort = UsageSorts[(Array.IndexOf(UsageSorts, UsageSort) + 1) % UsageSorts.Length];
            if (Tab == "connections") ConnectionSort = ConnectionSorts[(Array.IndexOf(ConnectionSorts, ConnectionSort) + 1) % ConnectionSorts.Length];
            return true;
        }
        return false;
    }

    private bool HandleOverlayKeys(ConsoleKeyInfo key, int pageSize)
    {
        if (char.ToLowerInvariant(key.KeyChar) == 'q') { Quit = true; return true; }
        if (key.Key == ConsoleKey.Escape) { if (Help) Help = false; else if (Details) Details = false; else Quit = true; return true; }
        if (key.KeyChar == '?') { Help = !Help; ResetDetailScroll(); return true; }
        if (Help) return HandleHelp(key, pageSize);
        if (Details) return HandleDetails(key, pageSize);
        if (key.Key == ConsoleKey.Enter) { OpenDetails(); return true; }
        return false;
    }

    private bool HandleNavigation(ConsoleKeyInfo key, int pageSize)
    {
        if (key.Key == ConsoleKey.Tab || key.Key is >= ConsoleKey.F1 and <= ConsoleKey.F5)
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
        {
            ConsoleKey.UpArrow => -1,
            ConsoleKey.DownArrow => 1,
            ConsoleKey.PageUp => -pageSize,
            ConsoleKey.PageDown => pageSize,
            ConsoleKey.Home => -Table.Rows.Count,
            ConsoleKey.End => Table.Rows.Count,
            _ => 0
        };
        if (delta == 0) return false;
        _selection[Tab] = TerminalNavigation.Move(Table.Rows, SelectedKey, Offset, pageSize, delta);
        return true;
    }

    private void LoadPreferences(WatchOptions options, CliPreferences? preferences)
    {
        _pins.AddRange(preferences?.Pins ?? []); _jobPins.AddRange(preferences?.JobPins ?? []); _connectionPins.AddRange(preferences?.ConnectionPins ?? []);
        ProcessSort = preferences?.ProcessSort ?? "cpu"; UsageSort = preferences?.UsageSort ?? "cpu-time";
        TrafficSeconds = preferences?.TrafficSeconds ?? 300; TrafficEnabled = options.Monitoring?.Traffic ?? false;
        PinnedOnly = options.PinnedOnly;
        if (preferences is not null)
        {
            foreach (var pair in preferences.Views) _views[pair.Key] = pair.Value;
            IncludeWorkers = preferences.IncludeWorkers; JobStatus = preferences.JobStatus; JobSort = preferences.JobSort; ConnectionSort = preferences.ConnectionSort;
        }
    }

    internal static readonly HashSet<string> AppTabs = new(StringComparer.Ordinal) { "processes", "connections", "usage" };
    internal static readonly HashSet<string> PinTabs = new(StringComparer.Ordinal) { "processes", "jobs", "connections" };

    private static int HistoryDelta(ConsoleKeyInfo key)
    {
        return key.KeyChar == '[' || key.Key == ConsoleKey.LeftArrow ?
            (key.Modifiers.HasFlag(ConsoleModifiers.Alt) ? -60 : -1) : (key.Modifiers.HasFlag(ConsoleModifiers.Alt) ? 60 : 1);
    }

}

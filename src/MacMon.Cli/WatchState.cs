using MonCore.Terminal;
using MacMon.Runtime;

namespace MacMon.Cli;

public sealed record WatchOptions(int Top = 20, string Sort = "auto", string Filter = "", string Tab = "processes",
    bool NoColor = false, bool IncludeEndpoints = false, MacMonitorOptions? Monitoring = null, bool Grouped = false);

/// <summary>Terminal-owner state. Selecting a row follows its full identity across refreshes.</summary>
internal sealed class WatchState
{
    internal static readonly string[] Tabs = ["processes", "jobs", "connections", "usage", "hardware", "traffic"];
    internal static readonly string[] ProcessSorts = ["cpu", "memory", "io", "threads"];
    internal static readonly string[] UsageSorts = ["cpu-time", "io", "processes", "last-active"];
    internal static readonly string[] TrafficSorts = ["receive", "send", "received", "sent"];
    private readonly Dictionary<string, (string? Key, int Offset)> _selection = new();
    internal WatchState(WatchOptions options)
    {
        if (options.Top is < 1 or > 200 || options.Filter is null || options.Filter.Length > 256 ||
            !Tabs.Contains(options.Tab)) throw new ArgumentException("Invalid watch options.");
        Grouped = options.Grouped; Top = options.Top; Filter = Draft = options.Filter; Tab = options.Tab;
        var choices = Tab == "usage" ? UsageSorts : Tab == "traffic" ? TrafficSorts : ProcessSorts;
        if (options.Sort != "auto" && (!choices.Contains(options.Sort) || Tab is "jobs" or "connections" or "hardware"))
            throw new ArgumentException("Sort is not supported for this watch tab.");
        if (Tab == "usage") UsageSort = options.Sort == "auto" ? UsageSorts[0] : options.Sort;
        else if (Tab == "traffic") TrafficSort = options.Sort == "auto" ? TrafficSorts[0] : options.Sort;
        else ProcessSort = options.Sort == "auto" ? ProcessSorts[0] : options.Sort;
    }

    internal bool Grouped { get; private set; }
    internal int Top { get; }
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
        Table = table;
        _selection[Tab] = TerminalNavigation.Reconcile(table.Rows, SelectedKey, Offset, Math.Max(1, pageSize));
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
        if (key.KeyChar is 'q' or 'Q' || key.Key == ConsoleKey.Escape) { if (Help) Help = false; else Quit = true; return true; }
        if (key.KeyChar == '?') { Help = !Help; return true; }
        if (key.KeyChar == '/') { Editing = true; Draft = Filter; return true; }
        if (key.Key == ConsoleKey.Spacebar) { Paused = !Paused; return true; }
        if (key.KeyChar is 'r' or 'R') { RefreshRequested = true; return true; }
        if (key.KeyChar is 'g' or 'G' && Tab == "processes")
        {
            Grouped = !Grouped; _selection.Remove("processes"); Table = new(["Status"], []); return true;
        }
        if (key.KeyChar is 's' or 'S')
        {
            if (Tab == "processes") ProcessSort = ProcessSorts[(Array.IndexOf(ProcessSorts, ProcessSort) + 1) % ProcessSorts.Length];
            if (Tab == "usage") UsageSort = UsageSorts[(Array.IndexOf(UsageSorts, UsageSort) + 1) % UsageSorts.Length];
            if (Tab == "traffic") TrafficSort = TrafficSorts[(Array.IndexOf(TrafficSorts, TrafficSort) + 1) % TrafficSorts.Length];
            return true;
        }
        if (key.Key == ConsoleKey.Tab || key.KeyChar is >= '1' and <= '6')
        {
            Tab = key.Key == ConsoleKey.Tab ? Tabs[(Array.IndexOf(Tabs, Tab) +
                (key.Modifiers.HasFlag(ConsoleModifiers.Shift) ? Tabs.Length - 1 : 1)) % Tabs.Length] : Tabs[key.KeyChar - '1'];
            Help = false; RefreshRequested = true;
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

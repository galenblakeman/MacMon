using MacMon.Runtime;
using MonCore.Terminal;

namespace MacMon.Cli;

internal sealed partial class WatchState
{
    private readonly List<CliPin> _pins = [];
    private readonly List<string> _jobPins = [];
    private readonly List<string> _connectionPins = [];
    private IReadOnlyDictionary<string, string[]> _search = new Dictionary<string, string[]>();
    internal string BootScope { get; }
    internal bool PinnedOnly { get; private set; }
    internal bool NoColor { get; }
    internal string? PinNotice { get; private set; }
    internal bool IsPinned(TerminalRow row) => row.Key.StartsWith("pin:", StringComparison.Ordinal) || Tab == "jobs" && _jobPins.Contains(row.Key) || Tab == "connections" && row.PinIdentity is { } id && _connectionPins.Contains(id);
    internal int PinCount => _pins.Count(pin => pin.Grouped == Grouped);
    internal void SetProcessSearch(IReadOnlyDictionary<string, string[]> search) => _search = search;

    internal CliPreferences CapturePreferences()
    {
        RememberView();
        return new()
        {
            Top = Top,
            Tab = Tab,
            Filter = Filter,
            Grouped = Grouped,
            PinnedOnly = PinnedOnly,
            NoColor = NoColor,
            ProcessSort = ProcessSort,
            UsageSort = UsageSort,
            Pins = _pins.ToArray(),
            AppsOnly = AppsOnly,
            JobPins = _jobPins.ToArray(),
            ConnectionPins = _connectionPins.ToArray(),
            TrafficEnabled = TrafficEnabled,
            TrafficSeconds = TrafficSeconds,
            Views = new(_views),
            IncludeWorkers = IncludeWorkers,
            JobStatus = JobStatus,
            JobSort = JobSort,
            ConnectionSort = ConnectionSort
        };
    }

    private void ToggleConnectionPin()
    {
        var row = Table.Rows.FirstOrDefault(row => row.Key == SelectedKey);
        if (row?.PinIdentity is not { } identity) return;
        if (_connectionPins.Remove(identity)) return;
        if (_pins.Count + _jobPins.Count + _connectionPins.Count >= 256) { PinNotice = "Pin limit reached (256)"; return; }
        _connectionPins.Add(identity);
    }
    internal TerminalTable ApplyConnectionPins(TerminalTable table)
    {
        var pinned = table.Rows.Where(row => row.PinIdentity is { } id && _connectionPins.Contains(id)).ToArray();
        var unpinned = table.Rows.Except(pinned).Take(Top == 0 ? int.MaxValue : Top);
        return table with
        {
            Rows = pinned.Select(row => row with { Cells = row.Cells.Select((cell, i) => i == 0 ? "* " + cell : cell).ToArray() })
            .Concat(PinnedOnly ? [] : unpinned).ToArray(),
            Note = $"Pins {_connectionPins.Count} · " + table.Note
        };
    }

    private void ToggleJobPin()
    {
        var row = Table.Rows.FirstOrDefault(row => row.Key == SelectedKey);
        if (row is null || row.Key == "status") return;
        if (_jobPins.Remove(row.Key)) return;
        if (_pins.Count + _jobPins.Count + _connectionPins.Count >= 256) { PinNotice = "Pin limit reached (256)"; return; }
        _jobPins.Add(row.Key);
    }

    private TerminalTable ApplyJobPins(TerminalTable table)
    {
        if (table.Columns.Length < 3) return table;
        var pinned = _jobPins.Select(label => PinnedJobRow(table, label));
        var unpinned = table.Rows.Where(row => !_jobPins.Contains(row.Key) &&
            (Filter.Length == 0 || row.Cells.Take(2).Any(cell => cell.Contains(Filter, StringComparison.OrdinalIgnoreCase))) &&
            (JobStatus == 0 || row.Cells[2] == (JobStatus == 1 ? "Running" : "Not running")));
        return table with
        {
            Rows = pinned.Concat(PinnedOnly ? [] : unpinned.Take(Top == 0 ? int.MaxValue : Top)).ToArray(),
            Note = $"Pins {_jobPins.Count} · pinned only {(PinnedOnly ? "on" : "off")} · " + table.Note
        };
    }

    private void TogglePin()
    {
        var row = Table.Rows.FirstOrDefault(row => row.Key == SelectedKey);
        if (row is null) return;
        var existing = _pins.FindIndex(pin => ("pin:" + pin.Id == row.Key || row.Key.StartsWith("pin:" + pin.Id + ":", StringComparison.Ordinal)) || row.PinIdentity is { } key && pin.SameTarget(Grouped, key, BootScope));
        if (existing >= 0) { _pins.RemoveAt(existing); PinNotice = null; return; }
        if (row.PinIdentity is not { } target || !CliPin.ValidKey(Grouped, target)) return;
        if (_pins.Count + _jobPins.Count + _connectionPins.Count >= 256) { PinNotice = "Pin limit reached (256)"; return; }
        var name = MacText.Safe(row.PinName ?? "process");
        _pins.Add(new(Guid.NewGuid().ToString("D"), Grouped, target, string.IsNullOrWhiteSpace(name) ? "process" : name, BootScope));
        PinNotice = null;
    }

    private TerminalTable ApplyPins(TerminalTable table)
    {
        if (table.Columns.Length < 2) return table;
        var pins = _pins.Where(pin => pin.Grouped == Grouped).ToArray();
        var candidates = table.Rows.Where(row => row.Grouped == Grouped && row.PinIdentity is not null).ToArray();
        if (candidates.Length == 0 && pins.Length == 0) return table;
        bool Matches(CliPin pin, TerminalRow row) => pin.SameTarget(Grouped, row.PinIdentity!, BootScope) ||
            !Grouped && pin.BootScope == BootScope && row.Process is { } process && pin.Key == $"{process.LifetimeDomain}:{process.ProcessId}:{process.CreationTicks}";
        var pinned = pins.SelectMany(pin =>
        {
            var currentRows = candidates.Where(row => Matches(pin, row)).ToArray();
            var rows = currentRows.Length > 0 ? currentRows.Cast<TerminalRow?>() : [null];
            return rows.Select(current => PinnedProcessRow(table, pin, current, currentRows.Length));
        });
        var unpinned = candidates.Where(row => !pins.Any(pin => Matches(pin, row)))
            .Where(row => Filter.Length == 0 || (_search.GetValueOrDefault(row.Key) ?? [row.PinName ?? ""])
                .Any(term => term.Contains(Filter, StringComparison.OrdinalIgnoreCase)));
        return table with
        {
            Rows = pinned.Concat(PinnedOnly ? [] : unpinned.Take(Top == 0 ? int.MaxValue : Top)).ToArray(),
            Note = $"Pins {pins.Length} · pinned only {(PinnedOnly ? "on" : "off")} · {PinNotice ?? table.Note}"
        };
    }

    private static TerminalRow PinnedJobRow(TerminalTable table, string label)
    {
        var current = table.Rows.FirstOrDefault(row => row.Key == label);
        var cells = current?.Cells.ToArray() ?? Enumerable.Repeat("—", table.Columns.Length).ToArray();
        cells[0] = "* " + label + (current is null ? " [not observed]" : "");
        return new TerminalRow(label, cells, current?.Details ?? "Pinned label not observed in caller's bootstrap context");

    }

    private TerminalRow PinnedProcessRow(TerminalTable table, CliPin pin, TerminalRow? current, int count)
    {
        var cells = current?.Cells.ToArray() ?? Enumerable.Repeat("—", table.Columns.Length).ToArray();
        var nameIndex = Grouped ? 0 : 1;
        cells[nameIndex] = "* " + (current?.PinName ?? pin.Name) + (current is null ? " [not observed]" : "");
        return new TerminalRow("pin:" + pin.Id + (count > 1 ? ":" + current!.Key : ""), cells, current?.Details ?? "Pinned target not observed; readings unavailable")
        { PinIdentity = pin.Key, PinName = current?.PinName ?? pin.Name, Grouped = pin.Grouped, Process = current?.Process };
    }

}

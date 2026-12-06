using MacMon.Runtime;
using MonCore.Terminal;

namespace MacMon.Cli;

internal sealed partial class WatchState
{
    private readonly List<CliPin> _pins = [];
    private IReadOnlyDictionary<string, string[]> _search = new Dictionary<string, string[]>();
    internal string BootScope { get; }
    internal bool PinnedOnly { get; private set; }
    internal bool NoColor { get; }
    internal string? PinNotice { get; private set; }
    internal int PinCount => _pins.Count(pin => pin.Grouped == Grouped);
    internal void SetProcessSearch(IReadOnlyDictionary<string, string[]> search) => _search = search;

    internal CliPreferences CapturePreferences() => new()
    {
        Top = Top, Tab = Tab, Filter = Filter, Grouped = Grouped, PinnedOnly = PinnedOnly, NoColor = NoColor,
        ProcessSort = ProcessSort, UsageSort = UsageSort, TrafficSort = TrafficSort, Pins = _pins.ToArray()
    };

    private void TogglePin()
    {
        var row = Table.Rows.FirstOrDefault(row => row.Key == SelectedKey);
        if (row is null) return;
        var existing = _pins.FindIndex(pin => "pin:" + pin.Id == row.Key || row.PinIdentity is { } key && pin.SameTarget(Grouped, key, BootScope));
        if (existing >= 0) { _pins.RemoveAt(existing); PinNotice = null; return; }
        if (row.PinIdentity is not { } target || !CliPin.ValidKey(Grouped, target)) return;
        if (_pins.Count >= 256) { PinNotice = "Pin limit reached (256)"; return; }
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
        var pinned = pins.Select(pin =>
        {
            var current = pin.FollowsExecutable || pin.BootScope == BootScope
                ? candidates.FirstOrDefault(row => row.PinIdentity == pin.Key) : null;
            var cells = current?.Cells.ToArray() ?? Enumerable.Repeat("—", table.Columns.Length).ToArray();
            var nameIndex = Grouped ? 0 : 1;
            cells[nameIndex] = "* " + (current?.PinName ?? pin.Name) + (current is null ? " [not observed]" : "");
            return new TerminalRow("pin:" + pin.Id, cells, current is null ? "Pinned target not observed; readings unavailable" : "Pinned target observed")
                { PinIdentity = pin.Key, PinName = current?.PinName ?? pin.Name, Grouped = pin.Grouped };
        });
        var unpinned = candidates.Where(row => !pins.Any(pin => pin.SameTarget(Grouped, row.PinIdentity!, BootScope)))
            .Where(row => Filter.Length == 0 || (_search.GetValueOrDefault(row.Key) ?? [row.PinName ?? ""])
                .Any(term => term.Contains(Filter, StringComparison.OrdinalIgnoreCase)));
        return table with
        {
            Rows = pinned.Concat(PinnedOnly ? [] : unpinned.Take(Top)).ToArray(),
            Note = $"Pins {pins.Length} · pinned only {(PinnedOnly ? "on" : "off")} · {PinNotice ?? table.Note}"
        };
    }
}

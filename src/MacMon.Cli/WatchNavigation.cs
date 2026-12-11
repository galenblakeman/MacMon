using MonCore.Terminal;
using MonCore.Monitoring;

namespace MacMon.Cli;

internal sealed partial class WatchState
{
    private readonly Dictionary<string, CliViewPreferences> _views = [];
    private void RememberView() => _views[Tab] = new(Top, Filter, AppsOnly, PinnedOnly);
    private void RestoreView()
    {
        var view = _views.GetValueOrDefault(Tab) ?? new();
        Top = view.Top; Filter = Draft = view.Filter; AppsOnly = view.AppsOnly; PinnedOnly = view.PinnedOnly;
    }
    internal bool AppsOnly { get; private set; }
    internal bool IncludeWorkers { get; private set; } = true;
    internal int JobStatus { get; private set; }
    internal string ConnectionSort { get; private set; } = "receive";
    internal string JobSort { get; private set; } = "cpu";
    internal int ColumnOffset { get; private set; }
    internal void RevealColumn(int position, int slots)
    {
        if (position < ColumnOffset) ColumnOffset = Math.Max(0, position);
        else if (position >= ColumnOffset + slots) ColumnOffset = Math.Max(0, position - slots + 1);
    }
    internal bool Details { get; private set; }
    internal int DetailOffset { get; private set; }
    internal int DetailPan { get; private set; }
    internal ProcessUsage? DetailProcess { get; private set; }
    internal int DetailGeneration { get; private set; }
    internal void AppendNativeDetails(IEnumerable<string> lines) { DetailLines = DetailLines.Concat(lines).ToArray(); _detailCount = DetailLines.Length; }
    internal string[] DetailLines { get; private set; } = [];
    internal int HistoryStep { get; set; }
    internal long? HistoricalSequence { get; set; }
    internal bool TrafficEnabled { get; private set; }
    internal bool TrafficToggleRequested { get; set; }
    internal int TrafficSeconds { get; private set; } = 300;
    private int _detailVisible = 1, _detailCount;
    internal void SetDetailViewport(int visible, int count)
    { _detailVisible = Math.Max(1, visible); _detailCount = count; DetailOffset = Math.Clamp(DetailOffset, 0, Math.Max(0, count - _detailVisible)); }
    internal bool HandleHelp(ConsoleKeyInfo key, int pageSize) => HandleDetails(key, pageSize);
    internal void ResetDetailScroll() { DetailOffset = 0; DetailPan = 0; }
    internal int UsageSeconds { get; private set; } = 60;

    private void OpenDetails()
    {
        var row = Table.Rows.FirstOrDefault(row => row.Key == SelectedKey);
        if (row is null) return;
        DetailGeneration++; DetailProcess = row.Process;
        // Snapshot the selected row: live reordering must never change an open details target.
        DetailLines = Table.Columns.Zip(row.Cells, (column, cell) => CliText.Translate(column) + ": " + TerminalAppearance.Value(column, cell))
            .Concat(string.IsNullOrEmpty(row.Details) ? [] : row.Details.Split('\n')).Append(Table.Note).ToArray();
        _detailCount = DetailLines.Length; Details = true; DetailOffset = 0; DetailPan = 0;
    }

    private bool HandleDetails(ConsoleKeyInfo key, int pageSize)
    {
        if (key.Key == ConsoleKey.LeftArrow || key.Key == ConsoleKey.RightArrow)
            DetailPan = Math.Clamp(DetailPan + (key.Key == ConsoleKey.LeftArrow ? -8 : 8), 0, Math.Max(0, (Help ? 1024 : DetailLines.Select(line => line.Length).DefaultIfEmpty(0).Max()) - 8));
        var delta = key.Key switch
        { ConsoleKey.UpArrow => -1, ConsoleKey.DownArrow => 1, ConsoleKey.PageUp => -pageSize,
            ConsoleKey.PageDown => pageSize, ConsoleKey.Home => -_detailCount, ConsoleKey.End => _detailCount, _ => 0 };
        DetailOffset = Math.Clamp(DetailOffset + delta, 0, Math.Max(0, _detailCount - _detailVisible));
        return true;
    }
}

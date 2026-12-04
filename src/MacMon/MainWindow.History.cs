namespace MacMon;

public sealed partial class MainWindow
{
    private HistoryWindow? _historyWindow;
    private async Task ShowHistory()
    {
        if (_historyWindow is not null) { _historyWindow.Activate(); return; }
        var selected = TrailHistory().LastOrDefault();
        var workspace = IncidentWorkspace.Capture(_session.History.Samples.ToArray(),
            _session.Connections.Captures, selected);
        _historyWindow = new HistoryWindow(workspace);
        try { await _historyWindow.ShowDialog(this); }
        finally { _historyWindow = null; }
    }
}

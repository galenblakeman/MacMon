using MonCore.Monitoring;
using MonCore.MacOS;

namespace MacMon;

public sealed partial class MainWindow
{
    private HistoryWindow? _historyWindow;
    private bool _loadingHistory;

    private HistoryRefresh CaptureHistory()
    {
        var selected = TrailHistory().LastOrDefault() ?? _session.Latest;
        var workspace = IncidentWorkspace.Capture(_session.History.Samples.Where(sample =>
            _historyOrigins.SameInvestigationContext(selected, sample)).ToArray(), _session.Connections.Captures, selected);
        return new(workspace, _archives.TrendSnapshot(), _archives.TrendNotice);
    }

    private async Task ShowHistory(string? path = null)
    {
        if (_historyWindow is { } existing)
        {
            if (path is not null) await existing.LoadSavedIncident(path);
            if (existing.IsVisible) existing.Activate(); return;
        }
        if (_loadingHistory || _closing) return;
        _loadingHistory = true;
        try
        {
            var snapshot = CaptureHistory();
            var workspace = path is null ? snapshot.Workspace
                : new IncidentWorkspace(await Task.Run(() => IncidentRecording.Load(path)));
            if (_closing) return;
            var window = new HistoryWindow(workspace, IncidentFolders(), snapshot.Trends, snapshot.Notice,
                _preferences.Fahrenheit, CaptureHistory, path is not null, eventReader: new MacHistoryEventReader().ReadAsync);
            window.ConfigureEventsSidebar(_preferences.HistoryEventsCollapsed, _preferences.HistoryEventsRatio);
            window.EventsSidebarChanged += (collapsed, ratio) => _preferences = _preferences with
                { HistoryEventsCollapsed = collapsed, HistoryEventsRatio = ratio };
            window.Closed += (_, _) => { if (ReferenceEquals(_historyWindow, window)) _historyWindow = null; };
            _historyWindow = window;
            window.Show(this);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or System.Text.Json.JsonException or ArgumentException or OverflowException)
        { _operationStatus = UiText.Format("Could not open or save incident: {0}", ex.Message); }
        finally { _loadingHistory = false; }
    }
}

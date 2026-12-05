using MonCore.Monitoring;

namespace MacMon;

public sealed partial class MainWindow
{
    private HistoryWindow? _historyWindow;
    private bool _loadingHistory;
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
            var selected = TrailHistory().LastOrDefault() ?? _session.Latest;
            var workspace = path is null
                ? IncidentWorkspace.Capture(_session.History.Samples.Where(sample =>
                    _historyOrigins.SameInvestigationContext(selected, sample)).ToArray(), _session.Connections.Captures, selected)
                : new IncidentWorkspace(await Task.Run(() => IncidentRecording.Load(path)));
            if (_closing) return;
            _historyWindow = new HistoryWindow(workspace, IncidentFolders(), _archives.TrendSnapshot(), _archives.TrendNotice, _preferences.Fahrenheit);
            _loadingHistory = false;
            await _historyWindow.ShowDialog(this);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or System.Text.Json.JsonException or ArgumentException or OverflowException)
        { _operationStatus = UiText.Format("Could not open or save incident: {0}", ex.Message); }
        finally { _loadingHistory = false; _historyWindow = null; }
    }
}

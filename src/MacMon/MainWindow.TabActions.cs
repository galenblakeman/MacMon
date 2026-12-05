using Avalonia.Controls;
using Avalonia.Input.Platform;
using MonCore.MacOS;
using MonCore.Monitoring;

namespace MacMon;

public sealed partial class MainWindow
{
    private void RevealSelectedProcess()
    {
        if (ProcessList.SelectedItem is null)
        {
            ProcessLimitBox.SelectedIndex = Array.IndexOf(TablePresentation.Limits, 0);
            UpdateProcesses();
        }
        if (ProcessList.SelectedItem is { } row) ProcessList.ScrollIntoView(row);
        ProcessList.Focus();
    }
    private MonitorSample[] ProcessRowHistory(ProcessUsage process, bool grouped)
    {
        var end = TrailHistory().LastOrDefault();
        return end is null ? [] : RowHistoryText.Window(TrailHistory().Where(sample => _historyOrigins.SameInvestigationContext(sample, end)).ToArray());
    }
    private bool CanShowConnections(ProcessUsage process)
    {
        var sample = TrailHistory().LastOrDefault();
        var capture = sample is null ? null : _session.Connections.Find(sample);
        return process.ImagePath.Length > 0 && capture is not null &&
            ConnectionsPresentation.All(capture, []).Any(row => row.Key == ConnectionsPresentation.Key(process));
    }
    private AppUsage? UsageForProcess(ProcessUsage process)
    {
        var end = TrailHistory().LastOrDefault();
        var apps = _inspection.IsHistorical ? end is null ? [] : _session.UsageHistory?.Query(end, RangeSeconds)?.Apps ?? [] : _session.Usage.Apps;
        var key = MacFrameSource.IdentityPolicy.ExecutableKey(process);
        return apps.FirstOrDefault(app => app.ImagePath == process.ImagePath && app.Key == key);
    }
    private void NavigateProcessConnections(ProcessUsage process)
    {
        if (!CanShowConnections(process)) return;
        DataTabs.SelectedIndex = 2; SetPanelCollapsed(false, false); UpdateConnections();
        ConnectionsPanel.SelectProcess(process);
    }
    private void NavigateProcessUsage(ProcessUsage process)
    {
        if (UsageForProcess(process) is not { } app) return;
        UsageScope.SelectedIndex = 0; UsageAppsOnly.IsChecked = false;
        UsageSearch.Text = "path:" + process.ImagePath;
        _usageSelection = app.Key;
        DataTabs.SelectedIndex = 3; SetPanelCollapsed(false, false); UpdateUsage(); UsageList.Focus();
    }
    private void NavigateObservedProcess(ProcessUsage process, MonitorSample sample, bool historical)
    {
        var retained = historical ? _session.History.Samples.LastOrDefault(s => SampleKey.Of(sample).Matches(s)) : _session.LatestFull;
        if (retained?.Processes.FirstOrDefault(p => p.Identity == process.Identity && p.ImagePath == process.ImagePath) is not { } target) return;
        if (historical) InspectSample(retained); else ReturnToLive();
        PinnedOnly.IsChecked = false; ProcessAppsOnly.IsChecked = false;
        GroupProcesses.IsChecked = false; ProcessSearchBox.Text = "";
        _selection.Select(target, false); UpdateRetention();
        DataTabs.SelectedIndex = 0; SetPanelCollapsed(false, false); UpdateProcesses(); ProcessList.Focus();
    }
    private async Task CopyRowHistory(string text)
    {
        if (Clipboard is not { } clipboard) return;
        try { await clipboard.SetTextAsync(text); }
        catch (Exception error) when (error is IOException or InvalidOperationException)
        { _operationStatus = UiText.Format("Copy failed: {0}", error.Message); }
    }
    private void InitializeTabActions()
    {
        ShowProcessConnections.Click += (_, _) =>
        {
            MoreProcessActions.Flyout?.Hide();
            if (ResolveSelection() is { } selected) NavigateProcessConnections(selected.Usage);
        };
        ShowProcessUsage.Click += (_, _) =>
        {
            MoreProcessActions.Flyout?.Hide();
            if (ResolveSelection() is { } selected) NavigateProcessUsage(selected.Usage);
        };
        JobsView.ProcessRequested += NavigateObservedProcess;
        JobsView.CaptureRuleRequested += async label => await ShowSettings(SettingsSection.AutomaticCaptures, new(true, label));
    }
}

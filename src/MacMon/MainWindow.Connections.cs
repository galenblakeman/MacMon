using Avalonia.Controls;
using MonCore.MacOS;
using MonCore.Monitoring;

namespace MacMon;

public sealed partial class MainWindow
{
    private void UpdateConnections()
    {
        if (_session is null || CompactMode || _preferences.ActivityPanelCollapsed || DataTabs.SelectedIndex != 2) return;
        var sample = _inspection.IsHistorical ? TrailHistory().LastOrDefault() : _session.Latest;
        var capture = sample is null ? null : _session.Connections.Find(sample);
        ConnectionsPanel.TrafficMonitoringEnabled = _preferences.PerAppTrafficEnabled;
        ConnectionsPanel.Update(capture, _session.LatestFull, _inspection.IsHistorical, _session.Connections.Captures);
    }
    private void NavigateConnectionProcess(ProcessUsage observed)
    {
        if (_inspection.IsHistorical || _session.LatestFull?.Processes.FirstOrDefault(process =>
            process.Identity == observed.Identity && process.ImagePath == observed.ImagePath) is not { } target) return;
        ReturnToLive();
        PinnedOnly.IsChecked = false; ProcessAppsOnly.IsChecked = false; ProcessSearchBox.Text = "";
        GroupProcesses.IsChecked = true;
        _selection.Select(target, true); UpdateRetention();
        DataTabs.SelectedIndex = 0; UpdateProcesses(); ProcessList.Focus();
    }
}

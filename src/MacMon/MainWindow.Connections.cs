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
        ConnectionsPanel.Update(capture, _inspection.IsHistorical ? sample : _session.LatestFull,
            _inspection.IsHistorical, _session.Connections.Captures);
    }
    private void NavigateConnectionProcess(ProcessUsage observed)
    {
        var sample = _inspection.IsHistorical ? TrailHistory().LastOrDefault() : _session.LatestFull;
        if (sample?.Processes.FirstOrDefault(process =>
            process.Identity == observed.Identity && process.ImagePath == observed.ImagePath) is not { } target) return;
        PinnedOnly.IsChecked = false; ProcessAppsOnly.IsChecked = false; ProcessSearchBox.Text = "";
        GroupProcesses.IsChecked = target.ImagePath.Length > 0;
        _selection.Select(target, Grouped); UpdateRetention();
        DataTabs.SelectedIndex = 0; SetPanelCollapsed(false, false); UpdateProcesses(); RevealSelectedProcess();
    }
}

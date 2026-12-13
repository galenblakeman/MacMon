using Avalonia.Controls;
using MonCore.Monitoring;

namespace MacMon;

public sealed partial class MainWindow
{
    private bool _diagnosticHealthy;
    private bool _diagnosticOutage;
    private void RecordDiagnosticState()
    {
        if (_session.Error is not null || !_session.HasLiveSample)
        { _diagnosticOutage = true; LocalDiagnostics.Current?.Write(DiagnosticEvent.SamplingUnavailable); }
        else
        {
            if (!_diagnosticHealthy) LocalDiagnostics.Current?.Write(DiagnosticEvent.FirstHealthySample);
            else if (_diagnosticOutage) LocalDiagnostics.Current?.Write(DiagnosticEvent.SamplingRecovered);
            _diagnosticHealthy = true; _diagnosticOutage = false;
        }
    }
    internal Avalonia.Point[][] DiagnosticChartPolylines() => Chart.DiagnosticPolylines();
    internal DiagnosticState DiagnosticState()
    {
        var jobs = JobsView.DiagnosticCounts();
        return new(DataTabs.SelectedIndex, _session.History.Samples.Count,
        _session.Connections.Captures.Count, _session.ProcessNetwork?.Processes.Count ?? 0,
        _session.ProcessNetwork?.Quality.HasFlag(ProcessNetworkQuality.Unavailable) != false,
        _session.Connections.WasMemoryLimited, IsVisible && WindowState != WindowState.Minimized, ChartBody.IsEffectivelyVisible,
        DataTabs.SelectedItem is TabItem { Content: Control content } && content.IsEffectivelyVisible, _menuBar?.Available == true, CompactMode,
        JobsView.IncludeWorkers, jobs.Inventory, jobs.Rows, jobs.Workers, jobs.Expanded, jobs.Fresh);
    }
}

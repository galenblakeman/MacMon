using Avalonia.Threading;
using MonCore.Monitoring;

namespace MacMon;

public sealed partial class MainWindow
{
    private AutomaticIncidentRecorder? _incidentRecorder;

    private double? NativeCaptureReading(CaptureRuleSetting rule, MonitorSample sample, ProcessNetworkFrame? network)
    {
        var snapshot = rule.IsService ? JobsView.RuleSnapshotFor(sample) : null;
        return NativeCaptureValues.Read(rule, sample, network, snapshot, snapshot is not null, Environment.ProcessorCount);
    }

    private void ConfigureJobCaptureMonitoring() => JobsView.SetRuleMonitoring(
        _captureOptions.Enabled && _captureOptions.Rules.Any(rule => rule.Enabled && rule.IsService));

    private void FinishAutomaticIncident(Guid id, string? path, Exception? error) => Dispatcher.UIThread.Post(() =>
    {
        if (error is not null)
        {
            LocalDiagnostics.Current?.Write(DiagnosticEvent.CaptureFailed, error);
            if (!_closing) _operationStatus = UiText.Get("Automatic incident could not be saved");
        }
        if (!_closing) RefreshCaptures();
    });

    private IEnumerable<string> IncidentFolders() => new[] { IncidentLibrary.Folder,
            System.IO.Path.Combine(_captureOptions.ReportFolder, "Incidents") }
        .Concat(_captures.Select(record => System.IO.Path.GetDirectoryName(AutomaticIncidentRecorder.PathFor(record))!))
        .Distinct(StringComparer.Ordinal).Take(16);
}

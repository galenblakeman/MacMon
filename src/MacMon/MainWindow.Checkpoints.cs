using Avalonia.Threading;
using MonCore.Monitoring;

namespace MacMon;

public sealed partial class MainWindow
{
    private HistoryCheckpointWriter _checkpointWriter = null!;
    private bool _historyReady;

    private void CheckpointHistory(MonitorSample _)
    {
        if (!_historyReady || _closing || !_historyWritable || !_preferencesWritable) return;
        _checkpointWriter.TryCheckpoint(() => _historyOrigins.Snapshot(_session.History.Samples));
    }

    private void ReportCheckpointFailure(Exception error) => Dispatcher.UIThread.Post(() =>
    {
        LocalDiagnostics.Current?.Write(DiagnosticEvent.SaveFailed, error);
        if (!_closing) _operationStatus = UiText.Get("History checkpoint failed");
    });
}

using Avalonia.Controls;
using MonCore.Monitoring;

namespace MacMon;

public sealed partial class HistoryWindow
{
    private readonly Func<string, IncidentRecording> _loadIncident;
    private readonly SemaphoreSlim _previewSlot = new(1, 1);
    private CancellationTokenSource? _previewRead, _trendRead;
    private bool _closed;
    internal Task SavedPreviewTask { get; private set; } = Task.CompletedTask;

    private void CancelPreview()
    {
        _previewRead?.Cancel();
        SavedPreview.Text = "";
    }

    private async Task PreviewSelectedIncident()
    {
        CancelPreview();
        OpenSaved.IsEnabled = !_busy && SavedIncidents.SelectedItem is SavedIncident;
        if (_closed || HistoryMode.SelectedIndex != 2 || SavedIncidents.SelectedItem is not SavedIncident saved) return;
        using var cancellation = new CancellationTokenSource();
        _previewRead = cancellation;
        SavedPreview.Text = UiText.Get("Loading incident preview…");
        try
        {
            // Serializing reads bounds decoded bundle memory even during rapid selection changes.
            await _previewSlot.WaitAsync(cancellation.Token);
            try
            {
                var recording = await Task.Run(() => _loadIncident(saved.Path), cancellation.Token);
                if (!cancellation.IsCancellationRequested && !_closed) SavedPreview.Text = IncidentSummary(recording);
            }
            finally { _previewSlot.Release(); }
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        catch (Exception ex) when (HistoryTrendNavigation.IsReadError(ex))
        {
            if (!cancellation.IsCancellationRequested && !_closed)
                SavedPreview.Text = UiText.Get("Incident preview unavailable. The file may have moved or could not be read.");
        }
        finally { if (ReferenceEquals(_previewRead, cancellation)) _previewRead = null; }
    }

    private static string IncidentSummary(IncidentRecording recording)
    {
        if (recording.SelectedIndex < 0 || recording.SelectedIndex >= recording.Observations.Length)
            return UiText.Get("No retained observations");
        var selected = recording.Observations[recording.SelectedIndex].Sample;
        var trigger = recording.Trigger;
        var selectedMetric = trigger?.Metric ?? recording.Metric;
        var metricIndex = Array.IndexOf(Metrics, selectedMetric);
        var metric = metricIndex >= 0 ? UiText.Get(Labels[metricIndex]) : MacCaptureReports.MetricLabel(selectedMetric);
        var target = trigger is { Target.Length: > 0 } ? trigger.Target : trigger?.ProcessName;
        return UiText.Format("Selected observation: {0:F}", selected.Timestamp.ToLocalTime()) + "\n" +
            metric + (string.IsNullOrWhiteSpace(target) ? "" : " · " + target) + "\n" +
            UiText.Format("{0} observations · {1} gaps · {2} retained process rows · {3} unavailable processes",
                recording.Observations.Length, recording.Observations.Count(observation => observation.Sample.IsGap),
                selected.Processes.Count, selected.UnavailableProcesses);
    }

    private void TrendSelectionChanged()
    {
        _trendRead?.Cancel();
        UpdateTrendAction();
    }

    private void UpdateTrendAction()
    {
        var bucket = Trends.Selection;
        var metric = Trends.SelectedMetric;
        Trends.ConfigureDetail(!_busy && !_closed && HistoryMode.SelectedIndex == 1 && bucket is not null &&
            (!_openedRecording && HistoryTrendNavigation.DetailedIndex(_workspace.Samples, bucket, metric) >= 0 ||
             HistoryTrendNavigation.KnownPeak(bucket, metric) is not null));
    }

    internal async Task OpenTrendDetail()
    {
        if (_closed || _busy || HistoryMode.SelectedIndex != 1 || Trends.Selection is not { } bucket) return;
        var metric = Trends.SelectedMetric;
        var index = _openedRecording ? -1 : HistoryTrendNavigation.DetailedIndex(_workspace.Samples, bucket, metric);
        if (index >= 0)
        {
            _workspace.SetMetric(HistoryTrendNavigation.DetailMetric(metric));
            _workspace.Select(index); HistoryMode.SelectedIndex = 0; Refresh(); Timeline.Focus();
            return;
        }
        if (HistoryTrendNavigation.KnownPeak(bucket, metric) is not { } peak) return;
        using var cancellation = new CancellationTokenSource();
        _trendRead?.Cancel(); _trendRead = cancellation;
        Trends.DetailNotice(UiText.Get("Looking for a saved incident…"));
        await Work(async () =>
        {
            try
            {
                var recording = await Task.Run(() =>
                {
                    var files = _libraryFolders.SelectMany(folder => IncidentLibrary.List(folder))
                        .DistinctBy(row => row.Path, StringComparer.Ordinal).OrderByDescending(row => row.SavedAt)
                        .Take(200).Select(row => row.Path).ToArray();
                    return HistoryTrendNavigation.FindIncident(files, metric, peak, cancellation.Token, _loadIncident);
                }, cancellation.Token);
                if (cancellation.IsCancellationRequested || _closed || HistoryMode.SelectedIndex != 1 ||
                    Trends.Selection != bucket || Trends.SelectedMetric != metric) return;
                if (recording is not null) { ApplyRecording(recording); Timeline.Focus(); }
                else Trends.DetailNotice(UiText.Get("No saved incident contains this trend peak."));
            }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
            catch (Exception ex) when (HistoryTrendNavigation.IsReadError(ex))
            {
                if (!cancellation.IsCancellationRequested && !_closed)
                    Trends.DetailNotice(UiText.Format("Could not open or save incident: {0}", ex.Message));
            }
            finally { if (ReferenceEquals(_trendRead, cancellation)) _trendRead = null; }
        });
    }

    private void ApplyRecording(IncidentRecording recording)
    {
        CancelEventRead(); _eventsPending = false;
        _workspace = new(recording); _openedRecording = true; ApplyEvents(recording.WindowsEvents); HistoryMode.SelectedIndex = 0;
        OperationStatus.Text = UiText.Get("Saved incident · read only"); Refresh();
    }
}

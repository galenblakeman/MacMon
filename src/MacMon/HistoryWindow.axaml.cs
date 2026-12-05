using System.Globalization;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Platform.Storage;
using MonCore.Monitoring;

namespace MacMon;

public sealed partial class HistoryWindow : Window
{
    private IncidentWorkspace _workspace;
    private readonly string[] _libraryFolders;
    private bool _refreshing, _busy;
    private readonly bool _fahrenheit;
    private static readonly CaptureMetric[] Metrics = [CaptureMetric.Cpu, CaptureMetric.Memory,
        CaptureMetric.PrimaryDisk, CaptureMetric.SecondaryDisk, CaptureMetric.Network, CaptureMetric.Gpu, CaptureMetric.CpuTemperature, CaptureMetric.GpuTemperature, CaptureMetric.PrimaryDiskTemperature, CaptureMetric.SecondaryDiskTemperature];
    private static readonly string[] Labels = ["CPU", "Memory", "Disk", "Disk 2", "Network", "GPU", "CPU temperature", "GPU temperature", "Disk temperature", "Disk 2 temperature"];
    private static readonly int[] ChartMetrics = [0, 1, 3, 5, 2, 4, 0, 4, 3, 5];
    private static FilePickerFileType FileType => new(UiText.Get("MacMon incident")) { Patterns = ["*.mmincident"] };

    public HistoryWindow() : this(IncidentWorkspace.Capture([], [], null)) { }

    internal HistoryWindow(IncidentWorkspace workspace, IEnumerable<string>? libraryFolders = null, ResourceTrendArchiveState? trends = null, string? trendNotice = null, bool fahrenheit = false)
    {
        InitializeComponent();
        _workspace = workspace; _fahrenheit = fahrenheit;
        _libraryFolders = (libraryFolders ?? [IncidentLibrary.Folder]).Prepend(IncidentLibrary.Folder).Distinct(StringComparer.Ordinal).ToArray();
        MetricChoice.ItemsSource = Labels.Select(UiText.Get).ToArray();
        MetricChoice.SelectedIndex = Math.Max(0, Array.IndexOf(Metrics, workspace.Metric));
        MetricChoice.SelectionChanged += (_, _) =>
        {
            if (_refreshing) return;
            _workspace.SetMetric(Metrics[Math.Max(0, MetricChoice.SelectedIndex)]); Refresh();
        };
        Timeline.SampleSelected += sample => { _workspace.Select(Array.FindIndex(_workspace.Samples.ToArray(), SampleKey.Of(sample).Matches)); Refresh(); };
        ObservationSlider.ValueChanged += (_, _) => { if (!_refreshing) { _workspace.Select((int)ObservationSlider.Value); Refresh(); } };
        Previous.Click += (_, _) => { _workspace.Select(_workspace.Index - 1); Refresh(); };
        Next.Click += (_, _) => { _workspace.Select(_workspace.Index + 1); Refresh(); };
        FindPeak.Click += (_, _) =>
        {
            if (IncidentTimeline.Peak(_workspace.Samples, _workspace.Metric) is { } peak)
                _workspace.Select(Array.FindIndex(_workspace.Samples.ToArray(), SampleKey.Of(peak).Matches));
            Refresh();
        };
        OpenTrends.Click += async (_, _) => await new TrendsWindow(trends, trendNotice, _fahrenheit).ShowDialog(this);
        SaveIncident.Click += async (_, _) => await Save();
        ExportIncident.Click += async (_, _) => await Export();
        Timeline.LiveRequested += () => { _workspace.Select(_workspace.Samples.Count - 1); Refresh(); };
        OpenIncident.Click += async (_, _) => await Open();
        OpenSaved.Click += async (_, _) => { if (SavedIncidents.SelectedItem is SavedIncident saved) await LoadSavedIncident(saved.Path); };
        CopyIncident.Click += async (_, _) => { if (Clipboard is { } clipboard) await clipboard.SetTextAsync(Report()); };
        Refresh(); RefreshLibrary();
    }

    private void Refresh()
    {
        _refreshing = true;
        try
        {
            MetricChoice.SelectedIndex = Math.Max(0, Array.IndexOf(Metrics, _workspace.Metric));
            var metric = ChartMetrics[MetricChoice.SelectedIndex];
            Timeline.Mode = ThermalMetrics.IsTemperature(_workspace.Metric) ? ResourceChartMode.Temperatures : ResourceChartMode.Focus;
            Timeline.SensorsEnabled = true; Timeline.Fahrenheit = _fahrenheit;
            Timeline.FocusMetric = metric; Timeline.VisibleMetrics = 1 << metric;
            Timeline.RangeSeconds = Math.Max(120, (int)Math.Ceiling(_workspace.Samples.Count == 0 ? 0 :
                (_workspace.Samples[^1].Timestamp - _workspace.Samples[0].Timestamp).TotalSeconds));
            Timeline.SelectedTimestamp = _workspace.Selected?.MonotonicTimestamp;
            Timeline.Update(_workspace.Samples);
            ObservationSlider.Maximum = Math.Max(1, _workspace.Samples.Count - 1); ObservationSlider.Value = _workspace.Index;
            ObservationSlider.IsEnabled = _workspace.Samples.Count > 1;
            Previous.IsEnabled = _workspace.Index > 0; Next.IsEnabled = _workspace.Index + 1 < _workspace.Samples.Count;
            SaveIncident.IsEnabled = ExportIncident.IsEnabled = CopyIncident.IsEnabled = _workspace.Selected is not null && !_busy;
            Coverage.Text = _workspace.Coverage;
            if (_workspace.Recording.Trigger is { } trigger)
            {
                var rule = new CaptureRuleSetting(trigger.Metric, true, trigger.Threshold, trigger.HoldSeconds) { Target = trigger.Target };
                var value = rule.IsNetwork ? trigger.Value / 8 : trigger.Value;
                var unit = rule.IsNetwork ? "MB/s" : rule.IsMemory ? "MiB" : rule.IsProcessCpu ? "% of one core" : "%";
                Coverage.Text += "\n" + UiText.Format("Rule: {0} · Peak: {1} · Target: {2}", MacCaptureReports.MetricLabel(trigger.Metric),
                    $"{value:F1} {UiText.Get(unit)}", trigger.Target.Length > 0 ? trigger.Target : UiText.Get("System"));
            }
            if (_workspace.Selected is { } sensorSample)
            {
                Coverage.Text += "\n" + string.Join(" · ", new[] { 0, 4, 3, 5 }.Select(m => UiText.Get(ResourceCharts.Names[m]) + " " + SensorPresentation.Temperature(SensorPresentation.Value(sensorSample, m), _fahrenheit)));
                if (sensorSample.Resources.CpuTemperature is { } cpu)
                    Coverage.Text += "\n" + UiText.Get(cpu.SensorName) + " · " + cpu.Source;
            }
            ToolTip.SetTip(Coverage, Coverage.Text);
            SelectedTime.Text = _workspace.Selected?.Timestamp.ToLocalTime().ToString("F", CultureInfo.CurrentCulture) ?? UiText.Get("No retained observations");
            if (_workspace.Compare() is not { } comparison) return;
            ComparisonSummary.Text = UiText.Format("Before: {0} · During: {1} · After: {2}",
                Reading(comparison.Before), Reading(comparison.During), Reading(comparison.After));
            ProcessComparison.Text = string.Join('\n', comparison.Processes.Select(row =>
                $"{row.Process.Name} · PID {row.Process.ProcessId} · {Reading(row.Before, true)} → {Reading(row.During, true)} → {Reading(row.After, true)}\n{row.Process.ImagePath}"));
            TrafficDetails.Text = _workspace.Selected is { } sample && _workspace.Traffic.TryGetValue(SampleKey.Of(sample), out var traffic)
                ? TrafficText(traffic) : UiText.Get("No retained traffic observation");
            if (_workspace.Selected is { } networkSample)
                TrafficDetails.Text = NetworkInvestigation.Summary(networkSample) + "\n" + NetworkInvestigation.Probe(_workspace.Samples, _workspace.Index) +
                    "\n\n" + TrafficDetails.Text;
            var observation = _workspace.Recording.Observations[_workspace.Index];
            LifecycleDetails.Text = observation.Started is null || observation.Stopped is null
                ? UiText.Get("Process starts and stops are unknown for incomplete or compacted observations.")
                : UiText.Format("Started: {0}\nStopped: {1}", string.Join(", ", observation.Started.Select(p => p.Name)),
                    string.Join(", ", observation.Stopped.Select(p => p.Name)));
        }
        finally { _refreshing = false; }
    }
    private string Reading(IncidentTimeline.Reading reading, bool process = false)
    {
        if (reading.Average is not { } value) return "—";
        var text = ThermalMetrics.IsTemperature(_workspace.Metric) ? SensorPresentation.Temperature(value, _fahrenheit) : _workspace.Metric == CaptureMetric.Memory && process ? TableUnits.Memory(value)
            : _workspace.Metric == CaptureMetric.Network || process && _workspace.Metric is CaptureMetric.PrimaryDisk or CaptureMetric.SecondaryDisk
                ? TableUnits.IoRate(value * (_workspace.Metric == CaptureMetric.Network && !process ? 125000 : 1))
                : $"{value:F1}%";
        return UiText.Format("{0} ({1} readings)", text, reading.Observations);
    }
    private static string TrafficText(ConnectionCapture capture) => string.Join("\n\n",
        ConnectionsPresentation.All(capture, []).Select(row => ConnectionsPresentation.Details(row, capture, true)));
    private string Report() => $"{SelectedTime.Text}\n{Coverage.Text}\n{ComparisonSummary.Text}\n{ProcessComparison.Text}\n{TrafficDetails.Text}\n{LifecycleDetails.Text}";
    private void RefreshLibrary()
    {
        try { SavedIncidents.ItemsSource = _libraryFolders.SelectMany(folder => IncidentLibrary.List(folder))
            .DistinctBy(item => item.Path, StringComparer.Ordinal).OrderByDescending(item => item.SavedAt).Take(200).ToArray(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { OperationStatus.Text = ex.Message; }
    }
    private async Task Save()
    {
        if (_busy || _workspace.Selected is null) return;
        var snapshot = new IncidentWorkspace(_workspace.Snapshot());
        await Work(async () =>
        {
            await Task.Run(() => IncidentLibrary.Save(snapshot));
            OperationStatus.Text = UiText.Get("Incident saved"); RefreshLibrary();
        });
    }
    private async Task Export()
    {
        if (_busy || _workspace.Selected is null) return;
        var snapshot = _workspace.Snapshot();
        await Work(async () =>
        {
            var file = await StorageProvider.SaveFilePickerAsync(new() { Title = UiText.Get("Export incident…"),
                SuggestedFileName = $"MacMon-{DateTimeOffset.Now:yyyyMMdd-HHmmss}.mmincident", FileTypeChoices = [FileType], DefaultExtension = "mmincident" });
            if (file?.TryGetLocalPath() is not { } path) return;
            await Task.Run(() => snapshot.Save(path));
            OperationStatus.Text = UiText.Get("Incident saved");
        });
    }
    private async Task Open()
    {
        await Work(async () =>
        {
            var files = await StorageProvider.OpenFilePickerAsync(new() { Title = UiText.Get("Open incident…"), AllowMultiple = false, FileTypeFilter = [FileType] });
            if (files.FirstOrDefault()?.TryGetLocalPath() is { } path) await LoadWorkspace(path);
        });
    }
    internal async Task LoadSavedIncident(string path) => await Work(() => LoadWorkspace(path));
    private async Task LoadWorkspace(string path)
    {
        var recording = await Task.Run(() => IncidentRecording.Load(path));
        _workspace = new(recording); OperationStatus.Text = UiText.Get("Saved incident · read only"); Refresh();
    }
    private async Task Work(Func<Task> action)
    {
        if (_busy) return;
        _busy = true; SaveIncident.IsEnabled = ExportIncident.IsEnabled = CopyIncident.IsEnabled = OpenIncident.IsEnabled = OpenSaved.IsEnabled = false;
        try { await action(); }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or System.Text.Json.JsonException or ArgumentException or OverflowException)
        { OperationStatus.Text = UiText.Format("Could not open or save incident: {0}", ex.Message); }
        finally { _busy = false; SaveIncident.IsEnabled = ExportIncident.IsEnabled = CopyIncident.IsEnabled = _workspace.Selected is not null; OpenIncident.IsEnabled = OpenSaved.IsEnabled = true; }
    }
}

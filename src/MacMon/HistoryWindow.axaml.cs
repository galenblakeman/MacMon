using System.Globalization;
using MacMon.Runtime;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Platform.Storage;
using MonCore.Monitoring;

namespace MacMon;

public sealed partial class HistoryWindow : Window
{
    private IncidentWorkspace _workspace;
    private string[] _libraryFolders;
    internal string SaveFolder { get; set; } = IncidentLibrary.Folder;
    internal Func<IncidentSaveDialog, Task<IncidentSaveSelection?>>? ShowIncidentSave { get; set; }
    private bool _refreshing, _busy;
    private readonly bool _fahrenheit;
    private readonly Func<HistoryRefresh>? _reload;
    private bool _openedRecording;
    private HistoryComparisonRow[] _comparisonRows = [];
    private HistoryMomentRow[] _momentRows = [];
    private static readonly CaptureMetric[] Metrics = [CaptureMetric.Cpu, CaptureMetric.Memory,
        CaptureMetric.PrimaryDisk, CaptureMetric.SecondaryDisk, CaptureMetric.Network, CaptureMetric.Gpu, CaptureMetric.CpuTemperature, CaptureMetric.GpuTemperature, CaptureMetric.PrimaryDiskTemperature, CaptureMetric.SecondaryDiskTemperature];
    private static readonly string[] Labels = ["CPU", "Memory", "Disk", "Disk 2", "Network", "GPU", "CPU temperature", "GPU temperature", "Disk temperature", "Disk 2 temperature"];
    private static readonly int[] ChartMetrics = [0, 1, 3, 5, 2, 4, 0, 4, 3, 5];
    private static FilePickerFileType FileType => new(UiText.Get("MacMon incident")) { Patterns = ["*.mmincident"] };

    public HistoryWindow() : this(IncidentWorkspace.Capture([], [], null)) { }

    internal HistoryWindow(IncidentWorkspace workspace, IEnumerable<string>? libraryFolders = null, ResourceTrendArchiveState? trends = null, string? trendNotice = null, bool fahrenheit = false, Func<HistoryRefresh>? reload = null, bool openedRecording = false, Func<string, IncidentRecording>? loadIncident = null, Func<DateTimeOffset, DateTimeOffset, CancellationToken, Task<IncidentEventResult>>? eventReader = null, Func<IReadOnlyList<string>, CancellationToken, IReadOnlyList<SavedIncident>>? listIncidents = null)
    {
        InitializeComponent();
        _loadIncident = loadIncident ?? IncidentRecording.Load;
        _listIncidents = listIncidents ?? IncidentLibrary.ListFolders;
        _workspace = workspace; _fahrenheit = fahrenheit; _reload = reload; _openedRecording = openedRecording;
        Trends.Update(trends, trendNotice, fahrenheit);
        InitializeBackgroundTrends();
        HistoryMode.SelectedIndex = 0;
        HistoryMode.SelectionChanged += (_, e) =>
        {
            if (e.Source != HistoryMode) return;
            UpdateMode();
        };
        RefreshHistory.Click += async (_, _) => await Reload();
        SavedIncidents.SelectionChanged += async (_, _) =>
        {
            if (!_updatingLibrary) _librarySelection = (SavedIncidents.SelectedItem as SavedIncident)?.Path;
            await (SavedPreviewTask = PreviewSelectedIncident());
        };
        SavedIncidents.DoubleTapped += async (_, _) => { if (SavedIncidents.SelectedItem is SavedIncident saved) await LoadSavedIncident(saved.Path); };
        SavedIncidents.KeyDown += async (_, e) =>
        {
            if (e.Key != Key.Enter || SavedIncidents.SelectedItem is not SavedIncident saved) return;
            e.Handled = true; await LoadSavedIncident(saved.Path);
        };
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
        SaveIncident.Click += async (_, _) => await Save();
        ExportIncident.Click += async (_, _) => await Export();
        Timeline.LiveRequested += () => { _workspace.Select(_workspace.Samples.Count - 1); Refresh(); };
        OpenIncident.Click += async (_, _) => await Open();
        OpenSaved.Click += async (_, _) => { if (SavedIncidents.SelectedItem is SavedIncident saved) await LoadSavedIncident(saved.Path); };
        CopyIncident.Click += async (_, _) => { if (Clipboard is { } clipboard) await clipboard.SetTextAsync(Report()); };
        Trends.SelectionChanged += TrendSelectionChanged;
        Trends.DetailRequested += async () => await OpenTrendDetail();
        Closed += (_, _) => { _closed = true; CancelLibraryRefresh(); CancelPreview(); _trendRead?.Cancel(); };
        Refresh(); UpdateMode(); InitializeHistoryShortcuts(); InitializeEvents(eventReader); InitializeDiskIo(); InitializeNetworkIo();
    }

    private void Refresh()
    {
        _refreshing = true;
        try
        {
            RefreshTimeline();
            RefreshObservationNavigation();
            RefreshObservationSummary();
            if (_workspace.Compare() is not { } comparison)
            {
                ComparisonSummary.Text = TrafficDetails.Text = LifecycleDetails.Text = "";
                ProcessComparison.ItemsSource = _comparisonRows = [];
                MomentProcesses.ItemsSource = _momentRows = [];
                return;
            }
            RefreshComparison(comparison);
            RefreshMomentProcesses();
            RefreshTrafficAndLifecycle();
        }
        finally { _refreshing = false; RefreshDiskIo(); RefreshNetworkIo(); RefreshEvents(); RefreshHistoryShortcuts(); }
    }
    private string Reading(IncidentTimeline.Reading reading, bool process = false)
    {
        if (reading.Average is not { } value) return "—";
        return UiText.Format("{0} ({1} readings)", Value(value, process), reading.Observations);
    }
    private static string Percent(double? value) => value is { } number && double.IsFinite(number) ? $"{number:F1}%" : "—";
    private string Value(double value, bool process = false) => ThermalMetrics.IsTemperature(_workspace.Metric)
        ? SensorPresentation.Temperature(value, _fahrenheit)
        : _workspace.Metric == CaptureMetric.Memory && process ? TableUnits.Memory(value)
        : _workspace.Metric == CaptureMetric.Network || process && _workspace.Metric is CaptureMetric.PrimaryDisk or CaptureMetric.SecondaryDisk
            ? TableUnits.IoRate(value * (_workspace.Metric == CaptureMetric.Network && !process ? 125000 : 1))
            : Percent(value);
    private static string TrafficText(ConnectionCapture capture) => string.Join("\n\n",
        ConnectionsPresentation.All(capture, []).Select(row => ConnectionsPresentation.Details(row, capture, true)));
    private string Report()
    {
        RefreshDiskIo(force: true); RefreshNetworkIo(force: true);
        return string.Join('\n', SelectedTime.Text, Coverage.Text, Source.Text, ComparisonSummary.Text,
        string.Join('\n', _comparisonRows.Select(row => $"{row.Name} · PID {row.Pid} · {row.Before} → {row.During} → {row.After} · {row.Change}\n{row.Path}")),
        string.Join('\n', _momentRows.Select(row => $"{row.Name} · PID {row.Pid} · {row.Cpu} · {row.Memory} · {row.Io} · {row.Gpu} · {row.Network}\n{row.Path}")),
        TrafficDetails.Text, LifecycleDetails.Text, _diskIoReport, _networkIoReport, EventCoverage.Text,
        string.Join('\n', _events.Events.Select(item => EventLabel(item) + " · " + EventMessage(item))));
    }

    private void UpdateMode()
    {
        _trendRead?.Cancel(); Trends.DetailNotice(null);
        if (HistoryMode.SelectedIndex != 2) { CancelLibraryRefresh(); CancelPreview(); }
        DetailedSurface.IsVisible = HistoryMode.SelectedIndex == 0;
        TrendSurface.IsVisible = Trends.IsVisible = HistoryMode.SelectedIndex == 1;
        SavedSurface.IsVisible = HistoryMode.SelectedIndex == 2;
        RefreshHistory.IsEnabled = !_busy && (SavedSurface.IsVisible || _reload is not null);
        if (SavedSurface.IsVisible) SavedLibraryTask = RefreshLibrary();
        TrendSourcePanel.IsVisible = HistoryMode.SelectedIndex == 1;
        UpdateTrendAction();
    }

    internal async Task Reload()
    {
        if (_busy) return;
        if (HistoryMode.SelectedIndex == 2)
        {
            await (SavedLibraryTask = RefreshLibrary());
            return;
        }
        if (_reload is null) return;
        await Work(async () =>
        {
            var next = _reload();
            // Preserve an inspected observation only when it is still retained. An opened
            // incident returns to current history on an explicit Refresh.
            var previous = _openedRecording ? null : _workspace.Selected;
            next.Workspace.SetMetric(_workspace.Metric);
            if (previous is not null)
            {
                var index = Array.FindIndex(next.Workspace.Samples.ToArray(), SampleKey.Of(previous).Matches);
                if (index >= 0) next.Workspace.Select(index);
            }
            CancelEventRead(); _workspace = next.Workspace; _openedRecording = false;
            ApplyEvents(_workspace.Recording.WindowsEvents);
            EventsTask = ReadEvents();
            if (TrendSource.SelectedIndex == 1) await RefreshBackgroundTrends();
            else Trends.Update(next.Trends, next.Notice, _fahrenheit);
            OperationStatus.Text = ""; Refresh();
        });
    }
    internal async Task Save(string? initialFolder = null)
    {
        if (_busy || _workspace.Selected is null) return;
        var workspace = _workspace;
        var snapshot = workspace.Snapshot();
        await Work(async () =>
        {
            var folder = initialFolder ?? SaveFolder;
            await Task.Run(() => Directory.CreateDirectory(folder));
            if (_closed) return;
            var dialog = new IncidentSaveDialog(snapshot, folder);
            var choice = ShowIncidentSave is { } show ? await show(dialog) : await dialog.ShowDialog<IncidentSaveSelection?>(this);
            if (choice is null || _closed) return;
            var recording = IncidentSaveRange.Slice(SnapshotWithEvents(workspace, snapshot), choice.SecondsBeforeAndAfter);
            await Task.Run(() => MacEvidenceFiles.SaveIncident(choice.Path, recording, choice.Overwrite));
            SaveFolder = Path.GetDirectoryName(choice.Path)!;
            _libraryFolders = _libraryFolders.Append(SaveFolder).Distinct(StringComparer.Ordinal).ToArray();
            OperationStatus.Text = UiText.Get("Incident saved"); await (SavedLibraryTask = RefreshLibrary());
        });
    }
    private async Task Export()
    {
        if (_busy || _workspace.Selected is null) return;
        var workspace = _workspace;
        var snapshot = workspace.Snapshot();
        await Work(async () =>
        {
            var file = await StorageProvider.SaveFilePickerAsync(new() { Title = UiText.Get("Export incident…"),
                SuggestedFileName = $"MacMon-{DateTimeOffset.Now:yyyyMMdd-HHmmss}.mmincident", FileTypeChoices = [FileType], DefaultExtension = "mmincident" });
            if (file?.TryGetLocalPath() is not { } path) return;
            var recording = SnapshotWithEvents(workspace, snapshot);
            await Task.Run(() => MacEvidenceFiles.SaveIncident(path, recording));
            OperationStatus.Text = UiText.Get("Incident saved");
        });
    }
    private async Task Open()
    {
        await Work(async () =>
        {
            var path = PickIncidentToOpen is { } pick ? await pick() :
                (await StorageProvider.OpenFilePickerAsync(new() { Title = UiText.Get("Open incident…"), AllowMultiple = false, FileTypeFilter = [FileType] }))
                .FirstOrDefault()?.TryGetLocalPath();
            if (!_closed && path is not null) await LoadWorkspace(path);
        });
    }
    internal async Task LoadSavedIncident(string path) => await Work(() => LoadWorkspace(path));
    private async Task LoadWorkspace(string path)
    {
        var recording = await Task.Run(() => _loadIncident(path));
        if (!_closed) ApplyRecording(recording);
    }
    private async Task Work(Func<Task> action)
    {
        if (_busy) return;
        _busy = true; UpdateTrendAction(); RefreshHistory.IsEnabled = false; SaveIncident.IsEnabled = ExportIncident.IsEnabled = CopyIncident.IsEnabled = OpenIncident.IsEnabled = OpenSaved.IsEnabled = false;
        RefreshHistoryShortcuts();
        try { await action(); }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or System.Text.Json.JsonException or ArgumentException or OverflowException)
        { OperationStatus.Text = UiText.Format("Could not open or save incident: {0}", ex.Message); }
        finally { _busy = false; SaveIncident.IsEnabled = ExportIncident.IsEnabled = CopyIncident.IsEnabled = _workspace.Selected is not null; OpenIncident.IsEnabled = true; OpenSaved.IsEnabled = SavedIncidents.SelectedItem is SavedIncident;
            RefreshHistory.IsEnabled = SavedSurface.IsVisible || _reload is not null; UpdateTrendAction(); RefreshHistoryShortcuts(); }
    }
    private void RefreshTimeline()
    {
        MetricChoice.SelectedIndex = Math.Max(0, Array.IndexOf(Metrics, _workspace.Metric));
        var metric = ChartMetrics[MetricChoice.SelectedIndex];
        Timeline.Mode = ThermalMetrics.IsTemperature(_workspace.Metric) ? ResourceChartMode.Temperatures : ResourceChartMode.Focus;
        // A recording is independent of today's hardware and collection preferences.
        // Keep partial recordings visible while leaving missing observations as gaps.
        Timeline.SensorsEnabled = _workspace.Samples.Any(sample => SensorPresentation.Value(sample, metric) is not null);
        Timeline.Fahrenheit = _fahrenheit;
        Timeline.ShowHistoryProbeTimeouts = _workspace.Metric == CaptureMetric.Network;
        SelectedProbeDetails.IsVisible = Timeline.ShowHistoryProbeTimeouts;
        SelectedProbeDetails.Text = Timeline.ShowHistoryProbeTimeouts ? NetworkInvestigation.Probe(_workspace.Samples, _workspace.Index) : "";
        Timeline.FocusMetric = metric; Timeline.VisibleMetrics = 1 << metric;
        Timeline.RangeSeconds = Math.Max(120, (int)Math.Ceiling(_workspace.Samples.Count == 0 ? 0 :
            (_workspace.Samples[^1].Timestamp - _workspace.Samples[0].Timestamp).TotalSeconds));
        Timeline.SelectedTimestamp = _workspace.Selected?.MonotonicTimestamp;
        Timeline.Update(_workspace.Samples);
    }

    private void RefreshObservationNavigation()
    {
        ObservationSlider.Maximum = Math.Max(1, _workspace.Samples.Count - 1); ObservationSlider.Value = _workspace.Index;
        ObservationSlider.IsEnabled = _workspace.Samples.Count > 1;
        Previous.IsEnabled = _workspace.Index > 0; Next.IsEnabled = _workspace.Index + 1 < _workspace.Samples.Count;
        SaveIncident.IsEnabled = ExportIncident.IsEnabled = CopyIncident.IsEnabled = _workspace.Selected is not null && !_busy;
    }

    private void RefreshObservationSummary()
    {
        Coverage.Text = _workspace.Coverage;
        AppendTriggerSummary();
        if (_workspace.Selected is { } sensorSample)
        {
            Coverage.Text += "\n" + string.Join(" · ", new[] { 0, 4, 3, 5 }.Select(m => UiText.Get(ResourceCharts.Names[m]) + " " + SensorPresentation.Temperature(SensorPresentation.Value(sensorSample, m), _fahrenheit)));
            if (sensorSample.Resources.CpuTemperature is { } cpu)
                Coverage.Text += "\n" + UiText.Get(cpu.SensorName) + " · " + cpu.Source;
        }
        if (_workspace.Selected?.ResourceOnly == true)
            Coverage.Text += "\n" + UiText.Get("Process details were not collected.");
        ToolTip.SetTip(Coverage, Coverage.Text);
        SelectedTime.Text = _workspace.Selected?.Timestamp.ToLocalTime().ToString("F", CultureInfo.CurrentCulture) ?? UiText.Get("No retained observations");
        Source.Text = UiText.Get(_openedRecording ? "Saved incident · read only" : "Retained history");
    }

    private void AppendTriggerSummary()
    {
        if (_workspace.Recording.Trigger is { } trigger)
        {
            var rule = new CaptureRuleSetting(trigger.Metric, true, trigger.Threshold, trigger.HoldSeconds) { Target = trigger.Target };
            var value = rule.IsNetwork ? trigger.Value / 8 : trigger.Value;
            var unit = rule.IsNetwork ? "MB/s" : rule.IsMemory ? "MiB" : rule.IsProcessCpu ? "% of one core" : "%";
            Coverage.Text += "\n" + UiText.Format("Rule: {0} · Peak: {1} · Target: {2}", MacCaptureReports.MetricLabel(trigger.Metric),
                $"{value:F1} {UiText.Get(unit)}", trigger.Target.Length > 0 ? trigger.Target : UiText.Get("System"));
        }
    }

    private void RefreshComparison(IncidentTimeline.Comparison comparison)
    {
        ComparisonSummary.Text = UiText.Format("Before: {0} · During: {1} · After: {2}",
            Reading(comparison.Before), Reading(comparison.During), Reading(comparison.After));
        _comparisonRows = comparison.Processes.Select(row => new HistoryComparisonRow(row.Process.Name,
            row.Process.ProcessId, row.Process.ImagePath, Reading(row.Before, true), Reading(row.During, true),
            Reading(row.After, true), row.Change is { } delta
                ? (delta > 0 ? "+" : delta < 0 ? "−" : "") + Value(Math.Abs(delta), true) : "—")).ToArray();
        ProcessComparison.ItemsSource = _comparisonRows;
    }

    private void RefreshMomentProcesses()
    {
        var selected = _workspace.Selected!;
        var capture = _workspace.Traffic.GetValueOrDefault(SampleKey.Of(selected));
        var rates = IncidentTimeline.ProcessReadings(selected, CaptureMetric.Network, capture)
            .ToDictionary(row => (row.Process.Identity, row.Process.ImagePath), row => row.Value);
        _momentRows = IncidentTimeline.Contributors(selected, _workspace.Metric, capture).Select(process =>
            new HistoryMomentRow(process.Name, process.ProcessId, process.ImagePath,
                Percent(process.ObservedCpuPercent), TableUnits.Memory(process.WorkingSetBytes),
                TableUnits.IoRate(process.IoBytesPerSecond), Percent(process.GpuPercent),
                TableUnits.IoRate(rates.GetValueOrDefault((process.Identity, process.ImagePath)))) { Process = process }).ToArray();
        if (_eventMappings.FirstOrDefault(row => row.Event == _selectedEvent)?.LinkedProcess is { } linked &&
            !_momentRows.Any(row => row.Process?.Identity == linked.Identity && row.Path == linked.ImagePath))
            _momentRows = [.. _momentRows, new HistoryMomentRow(linked.Name, linked.ProcessId, linked.ImagePath,
                "—", "—", "—", "—", "—") { Process = linked }];
        MomentProcesses.ItemsSource = _momentRows;
    }

    private void RefreshTrafficAndLifecycle()
    {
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
}

internal sealed record HistoryRefresh(IncidentWorkspace Workspace, ResourceTrendArchiveState? Trends, string? Notice);
public sealed record HistoryComparisonRow(string Name, int Pid, string Path, string Before, string During, string After, string Change)
{
    public string AccessibilityName => string.Join(" · ", Name, UiText.Format("PID {0}", Pid),
        HistoryRowName.Value("Before", Before), HistoryRowName.Value("During", During),
        HistoryRowName.Value("After", After), HistoryRowName.Value("Change", Change));
    public override string ToString() => AccessibilityName;
}
public sealed record HistoryMomentRow(string Name, int Pid, string Path, string Cpu, string Memory, string Io, string Gpu, string Network)
{
    public string AccessibilityName => string.Join(" · ", Name, UiText.Format("PID {0}", Pid),
        HistoryRowName.Value("CPU", Cpu), HistoryRowName.Value("Memory", Memory),
        HistoryRowName.Value("I/O", Io), HistoryRowName.Value("GPU", Gpu), HistoryRowName.Value("Network", Network));
    public override string ToString() => AccessibilityName;
    internal ProcessUsage? Process { get; init; }
}

internal static class HistoryRowName
{
    internal static string Value(string label, string value) =>
        UiText.Get(label) + ": " + (value == "—" ? UiText.Get("Unavailable") : value);
}

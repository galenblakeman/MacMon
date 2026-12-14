using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.Platform.Storage;
using Avalonia.Input.Platform;
using Avalonia.Input;
using MonCore.MacOS;
using MonCore.Monitoring;

namespace MacMon;

public sealed partial class MainWindow : Window
{
    private readonly CancellationTokenSource _shutdown = new();
    private readonly MonitorSession _session;
    private readonly MacFrameSource _source = new();
    private Task? _sampling;
    private Task? _startup;
    private bool _openedOnce;
    private readonly string _updateRestartPath = Path.Combine(MacPaths.AppSupport, "UpdateRestart");
    private readonly string _historyPath = Path.Combine(MacPaths.AppSupport, "history.mmh.gz");
    private readonly HistoryProvenance _historyOrigins;
    private bool _historyWritable = true;
    private readonly CaptureReportWriter _reportWriter;
    private readonly List<MacCaptureRecord> _captures = [];
    private MacCaptureOptions _captureOptions = MacCaptureOptions.Default;
    private CaptureRules _captureRules = new([], TimeSpan.FromSeconds(60), Environment.ProcessorCount);
    private bool _closing;
    private bool _shutdownComplete;
    private readonly string? _bootId = MacBootIdentity.Read();
    private readonly string _preferencesPath = Path.Combine(MacPaths.AppSupport, "settings.json");
    private MacPreferences _preferences = new();
    private bool _preferencesWritable = true;
    private bool _keepHistory;
    private bool _settingsOpen;
    private int _settingsSection;
    private Task<string?>? _settingsSave;
    private bool _processActionPending;
    private Task<string?[]>? _termination;
    private ProcessSelection _selection = new(MacFrameSource.IdentityPolicy);
    private volatile Func<ProcessUsage, bool>? _retain;
    private bool _refreshingRows;
    private string _operationStatus = "";
    private readonly ProcessPins _pins = new(MacFrameSource.IdentityPolicy);
    private readonly HistoryInspection _inspection = new();
    private int RangeSeconds => (_historyRange switch { 1 => 600, 2 => 1800, 3 => 3600, _ => 120 }) is var seconds && seconds <= _preferences.RetentionSeconds ? seconds : 120;
    private bool Grouped => GroupProcesses.IsChecked == true;

    private WindowViewState _viewState = new(new MacPreferences());
    private bool _switchingView;
    private bool CompactMode => _viewState.CompactMode;

    public MainWindow()
    {
        InitializeComponent();
        UpdateTitleBarInsets();
        _historyOrigins = new HistoryProvenance(_bootId);
        VersionLabel.Text = typeof(MainWindow).Assembly.GetName().Version?.ToString(3);
        OpenHistory.Click += async (_, _) => await ShowHistory();
        PinSelection.Click += (_, _) => MoreProcessActions.Flyout?.Hide();
        RevealExecutable.Click += (_, _) => MoreProcessActions.Flyout?.Hide();
        ShowUsageActions.IsCheckedChanged += (_, _) => ButtonIcon.SetKind(ShowUsageActions, ShowUsageActions.IsChecked == true ? "ChevronDown" : "ChevronUp");
        MacDesktopIntegration.Activated += ShowFromShortcut;
        _session = new MonitorSession(() => _source,
            () => new SamplingOptions(Retain: _retain),
            action => Dispatcher.UIThread.Post(action), identityPolicy: MacFrameSource.IdentityPolicy, retainConnectionProcessSamples: false, retainUsageHistory: true);
        _checkpointWriter = new(_historyPath, ReportCheckpointFailure, investigation: () => _session.CaptureInvestigation());
        _archives = new(MacPaths.AppSupport, _bootId);
        InitializeUsagePeriods();
        InitializeResourceDetails();
        InitializeGaugeDetails();
        _session.Recorded += Update;
        _session.Recorded += RecordDiagnosticState;
        _session.Recorded += UpdateMenuBarStatus;
        PropertyChanged += (_, change) =>
        {
            if (change.Property == IsExtendedIntoWindowDecorationsProperty) UpdateTitleBarInsets();
            if ((change.Property == WindowStateProperty || change.Property == IsVisibleProperty) &&
                IsVisible && WindowState != WindowState.Minimized) Update();
            if (change.Property == WindowStateProperty && WindowState == WindowState.Minimized) HideResourceDetails();
        };
        _reportWriter = new CaptureReportWriter((record, error) =>
            Dispatcher.UIThread.Post(() => CompleteCaptureReport(record, error)));
        _session.LiveSampleRecorded += _gaugeHistory.Observe;
        if (DiagnosticSession.Active) _session.LiveSampleRecorded += DiagnosticSession.Observe;
        ResourceCards.Columns = 5;
        _session.LiveSampleRecorded += ObserveCaptures;
        _session.LiveSampleRecorded += JobsView.ObserveLiveSample;
        _session.LiveSampleRecorded += CheckpointHistory;
        _session.LiveSampleRecorded += _archives.Record;
        ConnectionsPanel.SummaryChanged += summary => { ConnectionSummary.Text = summary; ToolTip.SetTip(ConnectionSummary, summary + "\n" + ConnectionsPanel.SummaryDetails); };
        ConnectionsPanel.ProcessRequested += NavigateConnectionProcess;
        ConnectionsPanel.TrafficSettingsRequested += async () => await ShowSettings(SettingsSection.ProcessTraffic);
        StartupPanel.SummaryChanged += summary => StartupSummary.Text = summary;
        JobsView.SummaryChanged += summary => { JobSummary.Text = summary; ToolTip.SetTip(JobSummary,JobsView.SummaryDetails); };
        CompactPanel.PerformanceTestsRequested += async () => await ShowPerformanceTests();
        CompactPanel.InfoRequested += async () => await ShowHardwareInfo();
        CompactPanel.ExportRequested += async () => await ShowExportDialog();
        CompactPanel.FullViewRequested += () => SetCompactView(false);
        CompactPanel.SettingsRequested += async () => await ShowSettings();
        CompactPanel.TopmostChanged += SetAlwaysOnTop;
        SizeChanged += (_, args) =>
        {
            if (!_switchingView && IsVisible) _viewState.ObserveSize(args.NewSize, WindowState == WindowState.Normal);
        };
        AutomaticCaptures.Click += (_, _) => ShowCapturesMenu();
        KeyDown += async (_, args) =>
        {
            if (args.Key == Key.F8 && args.KeyModifiers == KeyModifiers.None && !CompactMode)
            { args.Handled = true; ToggleChartView(); }
            else if (args.Key == Key.M && args.KeyModifiers == (KeyModifiers.Meta | KeyModifiers.Shift))
            { args.Handled = true; SetCompactView(!CompactMode); }
            else if (args.Key == Key.Escape && CompactMode)
            { args.Handled = true; SetCompactView(false); }
            else if (args.Key == Key.P && args.KeyModifiers == KeyModifiers.Meta)
            { args.Handled = true; await ShowSettings(); }
        };
        UsageSearch.TextChanged += (_, _) => UpdateUsage();

        ResetUsage.Click += (_, _) => { if (UsageScope.SelectedIndex == 0 && !_inspection.IsHistorical) _session.Usage.Reset(DateTimeOffset.Now); UpdateUsage(); };
        DataTabs.SelectionChanged += (_, args) => { if (args.Source == DataTabs) { UpdateTabSummary(); UpdateProcesses(); UpdateUsage(); UpdateConnections(); JobsView.SetActive(!CompactMode && DataTabs.SelectedIndex == 1); StartupPanel.SetActive(!CompactMode && DataTabs.SelectedIndex == 4); } };
        ProcessSearchBox.TextChanged += (_, _) => UpdateProcesses();

        ProcessList.SelectionChanged += (_, _) =>
        {
            if (_refreshingRows) return;
            if (ProcessList.SelectedItem is ProcessRow row) _selection.Select(row.Process, Grouped);
            else _selection = new ProcessSelection(MacFrameSource.IdentityPolicy);
            UpdateRetention();
            UpdateSelection();
        };
        GroupProcesses.IsCheckedChanged += (_, _) =>
        {
            _selection = new ProcessSelection(MacFrameSource.IdentityPolicy);
            UpdateRetention();
            UpdateProcesses();
        };
        PinnedOnly.IsCheckedChanged += (_, _) => UpdateProcesses();
        PinSelection.Click += (_, _) =>
        {
            var selected = _selection.Resolve(LiveHistory(), Grouped, _inspection.IsHistorical, Sort);
            if (selected is null || !_historyOrigins.CanPin(TrailHistory().LastOrDefault(), Grouped, _inspection.IsHistorical)) return;
            _pins.Toggle(selected.Usage, Grouped);
            UpdateRetention();
            UpdateProcesses();
        };
        InitializeCharts();
        InitializeTables();
        InitializeActivityHeader();
        Chart.CaptureSelected += SelectCapture;

        Chart.SampleSelected += InspectSample;
        ChartViewButton.Click += (_, _) => ToggleChartView();
        ShowProperties.Click += async (_, _) => await ShowProcessDetails();
        CopyProcessDetails.Click += async (_, _) => await CopyProcess();
        RevealExecutable.Click += (_, _) => RevealSelectedExecutable();
        EndProcess.Click += async (_, _) => await EndSelectedProcesses();
        SuspendProcess.Click += async (_, _) => { MoreProcessActions.Flyout?.Hide(); await SuspendSelectedProcess(); };
        ResumeProcess.Click += async (_, _) => { MoreProcessActions.Flyout?.Hide(); await ResumeSelectedProcess(); };
        ApplyPreferences();
        InitializeDesktop();
        Opened += (_, _) =>
        {
            // Avalonia raises Opened again after Hide/Show. Startup owns one sampling loop per window.
            if (_openedOnce) return;
            _openedOnce = true;
            LocalDiagnostics.Current?.Write(DiagnosticEvent.WindowReady);
            RestoreWindowPlacement(true); _placementRestored = true; ConfigureMenuBar(); _startup = StartAsync();
        };
        Closing += OnClosing;
    }

    private readonly ResourceGaugeHistory _gaugeHistory = new();

    private bool _defaultPrimaryDisk;

    private void Update()
    {
        UpdateOperationStatus();
        if (_session is null || !IsVisible || WindowState == WindowState.Minimized) return;
        UpdateFullMinimumHeight();
        SelectDefaultPrimaryDisk();
        var sample = _session.Latest;
        UpdateGaugeDetails();
        if (CompactMode) { UpdateCompactReadings(sample); return; }
        if (sample is null) { ShowReadingsUnavailable(); return; }
        UpdateFullReadings(sample);
    }

    private void UpdateOperationStatus()
    {
        StatusLabel.IsVisible = _operationStatus.Length > 0;
        if (StatusLabel.IsVisible) StatusLabel.Text = _operationStatus;
    }

    private void SelectDefaultPrimaryDisk()
    {
        if (_defaultPrimaryDisk && _source.DiskChoices.Count > 0)
        {
            _defaultPrimaryDisk = false;
            _preferences = _preferences with { PrimaryDiskId = MacPreferences.DefaultDisk(_source.DiskChoices) };
            _source.PrimaryDiskId = _preferences.PrimaryDiskId;
        }
    }

    private void UpdateCompactReadings(MonitorSample? sample)
    {
        if (sample is not null && _session.HasLiveSample) UpdateResourceGauges(sample);
        else ClearGauges();
        CompactPanel.Status = CompactStatus(sample);
    }

    private string CompactStatus(MonitorSample? sample)
    {
        return _operationStatus.Length > 0 ? _operationStatus : sample is null ? UiText.Get("Readings unavailable · retrying…") : !_session.HasLiveSample
            ? UiText.Get("Restored history · waiting for live readings…") : _session.Error is not null
            ? UiText.Get("Some readings are unavailable · retrying…") : UiText.Format("Live · updated {0} · peak markers show the last {1} minutes", sample.Timestamp.ToString("HH:mm:ss"), _preferences.GaugePeakWindowSeconds / 60);
    }

    private void ShowReadingsUnavailable()
    {
        ClearGauges();
        if (_operationStatus.Length == 0) StatusLabel.Text = UiText.Get("Readings unavailable · retrying…");
        _refreshingRows = true;
        ProcessList.ItemsSource = Array.Empty<ProcessRow>();
        _refreshingRows = false;
        EmptyProcessLabel.IsVisible = true;
        EmptyProcessLabel.Text = UiText.Get("Process readings unavailable · retrying…");
        SelectionLabel.Text = UiText.Get("Selected process readings unavailable.");
    }

    private void UpdateFullReadings(MonitorSample sample)
    {
        UpdateResourceGauges(sample);
        UpdateChartInspection();
        if (!_preferences.ChartPanelCollapsed) Chart.Update(_inspection.ChartHistory(_session.History.Samples));
        UpdateChartLabels();
        if (_captureCard.IsOpen) UpdateCaptureCard();

        UpdateProcesses();
        UpdateUsage();
        UpdateConnections();
        StatusLabel.Text = _session.Error is null
            ? UiText.Interpolate($"Updated {sample.Timestamp:HH:mm:ss} · macOS {Environment.OSVersion.Version}")
            : UiText.Get("Some readings are unavailable · retrying…");
        if (!_session.HasLiveSample)
        {
            ClearGauges();
            StatusLabel.Text = UiText.Get("Restored history · waiting for live readings…");
        }
        UpdateOperationStatus();
    }

    private void UpdateChartInspection()
    {
        var display = TrailHistory();
        var captured = display.LastOrDefault();
        JobsView.SetInspection(_inspection.IsHistorical ? captured : null, _inspection.IsHistorical);
        Chart.SelectedTimestamp = _inspection.IsHistorical ? captured?.MonotonicTimestamp ?? _inspection.SelectedKey?.MonotonicTimestamp : null;
    }

    private ResourceGauge[] VisibleGauges => CompactMode ? CompactPanel.Gauges : [CpuGauge, MemoryGauge, NetworkGauge, StorageGauge, GpuGauge, SecondDiskGauge];
    private void UpdateResourceGauges(MonitorSample sample)
    {
        var descriptions = ResourceGaugeDescriptions.Create(sample, _source.Memory, _preferences);
        var gauges = VisibleGauges;
        for (var index = 0; index < gauges.Length; index++) gauges[index].Update(_gaugeHistory.Readings[index], descriptions[index]);
    }

    private void ClearGauges()
    {
        foreach (var gauge in VisibleGauges)
            gauge.Update(GaugeReading.Empty, "Waiting for live readings…");
    }

    private static string Rate(double? value) => TableUnits.IoRate(value);

    private ProcessSort Sort => _processRanking.Sort switch
    {
        6 => ProcessSort.Gpu,
        1 => ProcessSort.Memory,
        2 => ProcessSort.Threads,
        3 => ProcessSort.Io,
        _ => ProcessSort.Cpu
    };

    private void UpdateProcesses()
    {
        if (_session is null || CompactMode || _preferences.ActivityPanelCollapsed || DataTabs.SelectedIndex != 0) return;
        var display = TrailHistory();
        if (display.LastOrDefault() is not { } sample)
        {
            _refreshingRows = true;
            ProcessList.ItemsSource = Array.Empty<ProcessRow>();
            _refreshingRows = false;
            EmptyProcessLabel.IsVisible = true;
            EmptyProcessLabel.Text = UiText.Get("Selected capture is no longer retained");
            ProcessSelectionName.Text = UiText.Get("Select a process"); SelectionIcon.IsVisible = false; ProcessSelectionStatus.IsVisible = false;
            PinSelection.IsEnabled = false;
            ProcessCountLabel.Text = UiText.Get("Capture expired");
            SelectionLabel.Text = UiText.Get("Return to Live or select another moment.");
            ProcessActionsPanel.IsVisible = false;
            return;
        }
        UpdateProcessHeaders();
        var rows = PresentedProcesses(sample);
        _refreshingRows = true;
        ProcessList.ItemsSource = rows;
        ProcessList.SelectedItem = rows.FirstOrDefault(row => _selection.Contains(row.Process, Grouped));
        _refreshingRows = false;
        EmptyProcessLabel.IsVisible = rows.Length == 0;
        EmptyProcessLabel.Text = sample.ResourceOnly ? UiText.Get("Process details were not collected.") : _session.Error == SamplingError.ProcessesUnavailable
            ? UiText.Get("Process enumeration unavailable · retrying…")
            : sample.IsGap ? UiText.Get("Establishing process baselines…") : UiText.Get("No matching processes");
        ProcessCountLabel.Text = UiText.Format("Processes: {0} · Threads: {1}", sample.Resources.ProcessCount?.ToString("N0") ?? "—", sample.ResourceOnly ? "—" : sample.Processes.Sum(p => (long)(p.ThreadCount ?? 0)).ToString("N0"));
        ToolTip.SetTip(ProcessCountLabel,UiText.Interpolate($"{rows.Length} rows shown; {sample.UnavailableProcesses} processes unavailable. Thread count sums readable observations; handles are not collected on macOS."));
        UpdateSelection();
    }

    private void UpdateSelection()
    {
        var selected = ResolveSelection();
        SuspendProcess.IsEnabled = CanSuspendSelected; ResumeProcess.IsEnabled = CanResumeSelected;
        RefreshSelectionHeading(selected);
        RefreshEndProcess(selected);
        RefreshSelectionActions(selected);
        SelectionLabel.Text = selected is null ? "" : Grouped
            ? UiText.Format("{0} processes", selected.Usage.MemberCount.ToString("N0"))
            : UiText.Interpolate($"PID {selected.Usage.ProcessId}");
        if (selected is not null && !string.IsNullOrWhiteSpace(selected.Usage.AppName)) SelectionLabel.Text += " · " + selected.Usage.AppName;
        ProcessSelectionStatus.IsVisible = selected is not null;
        ProcessSelectionStatusText.Text = selected is null ? "" : selected.State != PinnedProcessState.Present
            ? ProcessDetails.State(selected.State) : SuspensionLabel(selected.Usage) is { Length: > 0 } suspension ? suspension : UiText.Get(_inspection.IsHistorical ? "Captured" : "Live");
    }

    private void UpdateRetention()
    {
        var selection = _selection.RetentionSnapshot();
        var pins = _pins.RetentionSnapshot();
        _retain = selection is null ? pins : pins is null ? selection : process => selection(process) || pins(process);
    }

    private IReadOnlyList<MonitorSample> TrailHistory()
    {
        return !_inspection.IsHistorical && !_session.HasLiveSample ? [] :
            _inspection.DisplayHistory(_session.History.Samples, _session.LatestFull);
    }

    private IReadOnlyList<MonitorSample> LiveHistory()
    {
        return TrailHistory().TakeLast(ProcessRanking.DefaultWindowSeconds + 1).ToArray();
    }

    private async Task Export(CsvExportKind kind, bool chartRange = true)
    {
        var snapshot = CaptureExportSnapshot(kind, chartRange);
        var status = await snapshot.Save(ChooseExportDestination);
        if (status is not null) _operationStatus = status;
    }

    private async Task<ExportDestination?> ChooseExportDestination(FilePickerSaveOptions options)
    {
        var file = await StorageProvider.SaveFilePickerAsync(options);
        return file is null ? null : new ExportDestination(file.TryGetLocalPath());
    }

    private ExportSnapshot CaptureExportSnapshot(CsvExportKind kind, bool chartRange)
    {
        var samples = (chartRange ? HistoryInspection.VisibleSamples(_session.History.Samples, RangeSeconds) : _session.History.Samples).ToArray();
        var sampleKeys = samples.Select(sample => sample.MonotonicTimestamp).ToHashSet();
        var connections = _session.Connections.Captures.Where(capture => !chartRange || sampleKeys.Contains(capture.Sample.MonotonicTimestamp)).ToArray();
        var jobs = JobsView.ExportSnapshots(chartRange && samples.Length > 0 ? samples[^1].Timestamp - TimeSpan.FromSeconds(RangeSeconds) : null);
        return new(kind, samples, connections, jobs, SelectedUsagePeriod(), _session.Usage.Since);
    }

    private void UpdateUsage()
    {
        if (_session is null || CompactMode || _preferences.ActivityPanelCollapsed || DataTabs.SelectedIndex != 3) return;
        UpdateUsageHeaders();
        _usagePeriod = SelectedUsagePeriod();
        ResetUsage.IsEnabled = UsageScope.SelectedIndex == 0 && !_inspection.IsHistorical;
        CopyUsage.IsEnabled = _usagePeriod is not null;
        var rows = UsagePresentation.Rows(_usagePeriod?.Apps ?? [], _usagePeriod?.MachineBusyTicks ?? 0,
            UsageSearch.Text ?? "", (UsageSort)Math.Max(0, _usageRanking.Sort), SelectedLimit(UsageLimitBox),
            UsageAppsOnly.IsChecked == true, _usageAscending, _usagePeriod?.Latest,
            UsageScope.SelectedIndex > 0 || _inspection.IsHistorical);
        _refreshingUsage = true;
        try
        {
            UsageList.ItemsSource = rows;
            UsageList.SelectedItem = rows.FirstOrDefault(row => row.App.Key == _usageSelection);
        }
        finally { _refreshingUsage = false; }
        UpdateUsageSelection();
        UpdateUsageStatus();
    }

    private void ObserveCaptures(MonitorSample sample)
    {
        if (_incidentRecorder is { PendingCount: > 0 } pending && _session.Latest is { } retained)
            pending.Observe(retained, _session.Connections.Find(retained));
        if (!_captureOptions.Enabled) return;
        var firedCaptures = _captureRules.Observe(sample, network: _session.ProcessNetwork);
        if (firedCaptures.Count == 0) return;
        foreach (var fired in firedCaptures)
        {
            RecordAutomaticCapture(fired);
        }
        RefreshCaptures();
    }

    private void RecordAutomaticCapture(CaptureFired fired)
    {
        var record = MacCaptureReports.Create(fired, _captureOptions.ReportFolder);
        _incidentRecorder ??= new(FinishAutomaticIncident);
        if (!_incidentRecorder.Arm(record, fired, _session.History.Samples, _session.Connections.Captures))
            _operationStatus = UiText.Get("Automatic incident limit reached");
        if (!_reportWriter.Enqueue(record, MacCaptureReports.AutomaticText(fired)))
        {
            record = record with { State = "Failed" };
            _operationStatus = UiText.Get("Capture report queue is full; report could not be saved.");
        }
        _captures.Add(record);
        if (_captures.Count > 200) _captures.RemoveAt(0);
    }

    private void RefreshCaptures()
    {
        Chart.Captures = _captures.ToArray();
        CaptureToolbar.Update(AutomaticCaptures, _captureOptions.Enabled, _captures.Count);
    }

    private async void SelectCapture(MacCaptureRecord record)
    {
        var sample = _session.History.Samples.FirstOrDefault(record.Peak.Matches);
        if (sample is not null) { DataTabs.SelectedIndex = 0; InspectSample(sample); }
        else if (File.Exists(AutomaticIncidentRecorder.PathFor(record))) await ShowHistory(AutomaticIncidentRecorder.PathFor(record));
        else OpenReport(record);
    }

    private void OpenReport(MacCaptureRecord record)
    {
        if (!File.Exists(record.ReportPath)) { _operationStatus = UiText.Get("Capture report is unavailable or still saving."); return; }
        try { Process.Start(new ProcessStartInfo("/usr/bin/open") { UseShellExecute = false, ArgumentList = { record.ReportPath } }); }
        catch (Exception ex) when (ex is IOException or System.ComponentModel.Win32Exception)
        { _operationStatus = UiText.Interpolate($"Could not open report: {ex.Message}"); }
    }

    private PinnedProcess? ResolveSelection()
    {
        var history = LiveHistory();
        return history.Count == 0 || history[^1].ResourceOnly ? null : _selection.Resolve(history, Grouped, _inspection.IsHistorical, Sort);
    }

    private (PinnedProcess? Selected, MonitorSample? Sample) SelectedProcess() =>
        (ResolveSelection(), TrailHistory().LastOrDefault());

    private bool _readingProcessDetails;
    private int _processCopyRevision;
    private async Task ShowProcessDetails()
    {
        if (_readingProcessDetails) return;
        var (selected, sample) = SelectedProcess();
        if (selected is null || sample is null) return;
        _readingProcessDetails = true;
        try
        {
            var grouped = Grouped; var historical = _inspection.IsHistorical;
            var metadataTask = ApplicationMetadataReader.Read(selected.Usage.ImagePath);
            var resourcesTask = ApplicationClassification.ReadResources(selected.Usage);
            var classification = await ApplicationClassification.Read(selected.Usage);
            var metadata = await metadataTask;
            var resources = await resourcesTask;
            if (_closing) return;
            await new ProcessDialog("Process properties", ProcessDetails.Text(selected, sample, grouped, historical, metadata, classification, true, resources)).ShowDialog<bool>(this);
        }
        finally { _readingProcessDetails = false; }
    }

    private async Task CopyProcess()
    {
        var (selected, sample) = SelectedProcess();
        if (selected is null || sample is null || Clipboard is not { } clipboard) return;
        var revision = ++_processCopyRevision;
        var grouped = Grouped; var historical = _inspection.IsHistorical;
        var metadataTask = ApplicationMetadataReader.Read(selected.Usage.ImagePath);
        var resourcesTask = ApplicationClassification.ReadResources(selected.Usage);
        var classification = await ApplicationClassification.Read(selected.Usage);
        var metadata = await metadataTask;
        var resources = await resourcesTask;
        if (_closing || revision != _processCopyRevision) return;
        await clipboard.SetTextAsync(ProcessDetails.Text(selected, sample, grouped, historical, metadata, classification, true, resources));
        _operationStatus = UiText.Get("Process details copied.");
    }

    private void RevealSelectedExecutable()
    {
        var (selected, _) = SelectedProcess();
        if (selected is null || !File.Exists(selected.Usage.ImagePath)) { _operationStatus = UiText.Get("Executable path is unavailable."); return; }
        try { using var reveal = Process.Start(new ProcessStartInfo("/usr/bin/open")
            { UseShellExecute = false, ArgumentList = { "-R", selected.Usage.ImagePath } }); }
        catch (Exception ex) when (ex is IOException or System.ComponentModel.Win32Exception)
        { _operationStatus = UiText.Interpolate($"Could not reveal executable: {ex.Message}"); }
    }

    internal MacProcessActions ProcessActions { get; set; } = new();

    private async Task EndSelectedProcesses()
    {
        var (selected, _) = SelectedProcess();
        if (_processActionPending || _inspection.IsHistorical || selected?.State != PinnedProcessState.Present || _session.LatestFull is not { } latest) return;
        var members = SelectedProcessMembers(selected.Usage, latest);
        if (members.Length == 0) { _operationStatus = UiText.Get("The selected process is no longer observed."); return; }
        var actions = ProcessActions;
        var targets = members.Select(actions.Prepare).ToArray();
        if (targets.Any(target => target is null))
        { _operationStatus = UiText.Get("Could not prepare every target. System, other-user, MacMon, changed or inaccessible processes are protected."); return; }
        _processActionPending = true;
        try
        {
            if (!await new ProcessDialog(Grouped ? "End executable group?" : "End process?", TerminationDetails(targets), true).ShowDialog<bool>(this)) return;
            if (ResumeTerminationTargets(members) is { } resumeError)
            { _operationStatus = UiText.Get(resumeError); return; }
            _termination = Task.Run(() => targets.Select(target => actions.Terminate(target!)).ToArray());
            var results = await _termination;
            _operationStatus = TerminationStatus(results);
        }
        finally { _processActionPending = false; if (!_closing) UpdateSelection(); }
    }

    private ProcessUsage[] SelectedProcessMembers(ProcessUsage usage, MonitorSample latest)
    {
        var policy = MacFrameSource.IdentityPolicy;
        return latest.Processes.Where(process => Grouped
            ? policy.Comparer.Equals(policy.ExecutableKey(process), policy.ExecutableKey(usage))
            : process.Identity == usage.Identity).ToArray();
    }

    private static string TerminationDetails(MacProcessActionTarget?[] targets) =>
        UiText.Get("Request SIGTERM for exactly these observed process lifetimes? Unsaved work can be lost.\nProcesses started after this dialog opens are excluded. macOS may deny the request, and a process may ignore SIGTERM.\n\n") +
        string.Join("\n", targets.Select(target => $"{target!.Process.Name} · PID {target.Process.ProcessId}\n{target.Process.ImagePath}"));

    private string? ResumeTerminationTargets(ProcessUsage[] members)
    {
        foreach (var member in members)
            if (_suspensions.Owns(member) && _suspensions.Resume(member) is { } error) return error;
        return null;
    }

    internal static string TerminationStatus(string?[] results)
    {
        var errors = results.Where(error => error is not null).ToArray();
        return UiText.Interpolate($"Termination requested for {results.Length - errors.Length} of {results.Length} captured targets.") +
            (errors.Length > 0 ? $" {errors[0]}" : "");
    }

    private async Task ShowSettings(int? section = null, CaptureRuleTarget? captureTarget = null)
    {
        if (_settingsOpen || _closing) return;
        HideResourceDetails();
        _settingsOpen = true;
        var window = new SettingsWindow(PreferencesSnapshot(), SettingsNetworks(), section ?? _settingsSection,
            _preferencesWritable, SaveSettings, _source.DiskChoices, sensors: () => _source.Sensors, retrySensors: _source.RetrySensors, clearResourceTrends: _archives.ClearResourceTrends, gpus: _source.GpuChoices, activeGpuId: _session.Latest?.Resources.GpuId, diskSensors: () => _source.DiskSensors);
        if (captureTarget is { Valid: true }) window.PrepareCaptureRule(captureTarget);
        if (CompactMode) window.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        try { await window.ShowDialog(this); }
        finally { _settingsSection = window.Section; _settingsOpen = false; }
    }

    private IReadOnlyList<MacNetworkChoice> SettingsNetworks()
    {
        var networks = new[] { new MacNetworkChoice("", "Automatic · active Ethernet/Wi-Fi") }
            .Concat(_source.NetworkInterfaces).ToList();
        if (_source.NetworkInterfaceId is { Length: > 0 } id && networks.All(choice => choice.Id != id))
            networks.Add(new(id, UiText.Interpolate($"{id} · disconnected")));
        return networks;
    }

    private Task<string?> SaveSettings(SettingsValues values) => _settingsSave = SaveSettingsCore(values);

    private async Task<string?> SaveSettingsCore(SettingsValues values)
    {
        if (!_preferencesWritable) return "The existing preferences file is protected from replacement.";
        var snapshot = values.ApplyTo(PreferencesSnapshot(), _bootId);
        var nativeError = await SettingsEffects.Save(_preferences, snapshot, new NativeDesktopSettingsServices(),
            () => Task.Run(() => MacPreferenceStore.Save(_preferencesPath, snapshot)));
        if (nativeError is not null) return UiText.Get(nativeError);
        await ApplySavedPreferences(snapshot);
        return null;
    }

    private async Task ApplySavedPreferences(MacPreferences snapshot)
    {
        var previousFolder = _captureOptions.ReportFolder;
        _defaultPrimaryDisk = false;
        _preferences = snapshot;
        await _archives.SetTrendsEnabled(snapshot.KeepResourceTrends);
        ConfigureMenuBar();
        SetAlwaysOnTop(snapshot.AlwaysOnTop);
        var previouslyKeptHistory = _keepHistory;
        _keepHistory = snapshot.KeepHistory;
        await _checkpointWriter.SetEnabled(_keepHistory, deleteDisabledHistory: previouslyKeptHistory && !_keepHistory && _historyWritable);
        _session.History.Resize(snapshot.RetentionSeconds);
        _gaugeHistory.WindowSeconds = snapshot.GaugePeakWindowSeconds;
        _source.GpuId = snapshot.GpuId;
        _source.NetworkInterfaceId = snapshot.NetworkId;
        _source.PerAppTrafficEnabled = snapshot.PerAppTrafficEnabled;
        _source.HardwareSensorsEnabled = snapshot.HardwareSensorsEnabled;
        _source.NetworkProbeTargets = snapshot.NetworkProbesEnabled ? snapshot.NetworkProbeTargets : [];
        _source.PrimaryDiskId = snapshot.PrimaryDiskId; _source.SecondaryDiskId = snapshot.SecondaryDiskId;
        UpdateDiskLayout();
        RestoreCharts();
        await ApplyCapturePreferences(snapshot, previousFolder);
        ApplySavedAppearance(snapshot);
        _performanceTestsWindow?.RefreshPresentation();
    }

    private async Task ApplyCapturePreferences(MacPreferences snapshot, string previousFolder)
    {
        if (_captureOptions.Enabled != snapshot.Captures.Enabled ||
            _captureOptions.CooldownSeconds != snapshot.Captures.CooldownSeconds ||
            !_captureOptions.Rules.SequenceEqual(snapshot.Captures.Rules))
        {
            _captureRules = new(snapshot.Captures.Rules, TimeSpan.FromSeconds(snapshot.Captures.CooldownSeconds), Environment.ProcessorCount,
                identityPolicy: MacFrameSource.IdentityPolicy, scopedValue: NativeCaptureReading);
        }
        var previouslyEnabled = _captureOptions.Enabled;
        _captureOptions = snapshot.Captures;
        ConfigureJobCaptureMonitoring();
        if (previouslyEnabled && !_captureOptions.Enabled && _incidentRecorder is { } recorder)
        {
            _incidentRecorder = null;
            await recorder.Complete();
        }
        if (previousFolder != _captureOptions.ReportFolder)
        {
            await ReloadCaptureReports();
        }
    }

    private async Task ReloadCaptureReports()
    {
        var reports = await Task.Run(() => MacCaptureReports.LoadRecords(_captureOptions.ReportFolder));
        if (!_closing)
        {
            var known = _captures.Select(r => r.Id).ToHashSet(); _captures.AddRange(reports.Where(r => !known.Contains(r.Id)));
            _captures.Sort((a, b) => a.Peak.Timestamp.CompareTo(b.Peak.Timestamp));
            if (_captures.Count > 200) _captures.RemoveRange(0, _captures.Count - 200);
            RefreshCaptures();
        }
    }

    private void ApplySavedAppearance(MacPreferences snapshot)
    {
        UiText.Apply(snapshot.Language);
        StartupPanel.RefreshPresentation();
        CaptureToolbar.Update(AutomaticCaptures, _captureOptions.Enabled, _captures.Count);
        (Application.Current as App)?.ApplyAppearance(snapshot.Theme, snapshot.Palette, snapshot.GaugeStyle, snapshot.CustomPalettes);
        _operationStatus = UiText.Get(_preferences.MenuBarEnabled && _menuBar?.Available != true
            ? "The menu bar is unavailable. Closing the window will quit MacMon." : "Preferences saved");
        Update();
    }

    private void ApplyPreferences()
    {
        var loaded = MacPreferenceStore.Load(_preferencesPath, _bootId);
        _preferences = loaded.Preferences; _preferencesWritable = loaded.CanSave;
        _defaultPrimaryDisk = loaded.DefaultPrimaryDisk;
        UiText.Apply(_preferences.Language);
        StartupPanel.RefreshPresentation();
        (Application.Current as App)?.ApplyAppearance(_preferences.Theme, _preferences.Palette, _preferences.GaugeStyle, _preferences.CustomPalettes);
        if (loaded.Error is not null) { LocalDiagnostics.Current?.Write(DiagnosticEvent.PreferencesRecovered); _operationStatus = loaded.Error; }
        Width = _preferences.Width; Height = _preferences.Height;
        if (Screens.Primary is { } screen)
        {
            Width = Math.Min(Width, Math.Max(MinWidth, screen.WorkingArea.Width / screen.Scaling - 40));
            Height = Math.Min(Height, Math.Max(MinHeight, screen.WorkingArea.Height / screen.Scaling - 60));
        }
        MainLayout.RowDefinitions[1].Height = new GridLength(_preferences.DashboardRatio, GridUnitType.Star);
        MainLayout.RowDefinitions[3].Height = new GridLength(1, GridUnitType.Star);
        _pins.Restore(_preferences.Pins);
        GroupProcesses.IsChecked = _preferences.Grouped; PinnedOnly.IsChecked = _preferences.PinnedOnly;
        _processRanking.Sort = _preferences.ProcessSort == 5 ? 0 : _preferences.ProcessSort; _usageRanking.Sort = _preferences.UsageSort is 3 or 4 ? 0 : _preferences.UsageSort;
        IndividualProcesses.IsChecked = !Grouped;
        RestoreTables();
        ConnectionsPanel.Restore(_preferences with { ConnectionLimit = _preferences.ProcessLimit });
        JobsView.IncludeWorkers = _preferences.JobIncludeWorkers; JobsView.Pins = _preferences.JobPins; JobsView.PinnedOnly = _preferences.JobPinnedOnly; JobsView.SortIndex = _preferences.JobSort; JobsView.SortAscending = _preferences.JobAscending ?? _preferences.JobSort < 3; JobsView.FilterIndex = _preferences.JobFilter; JobsView.RowLimit = _preferences.ProcessLimit;
        _source.PrimaryDiskId = _preferences.PrimaryDiskId; _source.SecondaryDiskId = _preferences.SecondaryDiskId;
        UpdateDiskLayout();
        RestoreCharts();
        DataTabs.SelectedIndex = _preferences.DataTab;
        SetAlwaysOnTop(_preferences.AlwaysOnTop);
        _keepHistory = _preferences.KeepHistory;
        _ = _checkpointWriter.SetEnabled(_keepHistory);
        _session.History.Resize(_preferences.RetentionSeconds);
        _gaugeHistory.WindowSeconds = _preferences.GaugePeakWindowSeconds;
        _source.GpuId = _preferences.GpuId;
        _source.NetworkInterfaceId = _preferences.NetworkId;
        _source.PerAppTrafficEnabled = _preferences.PerAppTrafficEnabled;
        _source.HardwareSensorsEnabled = _preferences.HardwareSensorsEnabled;
        _source.NetworkProbeTargets = _preferences.NetworkProbesEnabled ? _preferences.NetworkProbeTargets : [];
        _captureOptions = _preferences.Captures;
        ConfigureJobCaptureMonitoring();
        CaptureToolbar.Update(AutomaticCaptures, _captureOptions.Enabled, _captures.Count);
        _captureRules = new(_captureOptions.Rules, TimeSpan.FromSeconds(_captureOptions.CooldownSeconds), Environment.ProcessorCount,
            identityPolicy: MacFrameSource.IdentityPolicy, scopedValue: NativeCaptureReading);
        UpdateRetention();
        _viewState = new(_preferences with { Width = Width, Height = Height, CompactMode = _preferences.StartupView switch { "Full" => false, "Compact" => true, _ => _preferences.CompactMode } });
        UpdateTabSummary();
        ApplyViewLayout();
    }

    private MacPreferences PreferencesSnapshot()
    {
        // Native resizes can leave requested Width/Height stale; save measured client bounds.
        _viewState.ObserveSize(ClientSize, IsVisible && WindowState == WindowState.Normal);
        if (_placementRestored) _viewState.ObservePosition(Position, IsVisible && WindowState == WindowState.Normal);
        return _viewState.ApplyTo(_preferences with
        {
            ProcessAscending = _processAscending, UsageAscending = _usageAscending,
            ProcessLimit = SelectedLimit(ProcessLimitBox), UsageLimit = SelectedLimit(UsageLimitBox),
            ProcessAppsOnly = ProcessAppsOnly.IsChecked == true, UsageAppsOnly = UsageAppsOnly.IsChecked == true,
            ActionsHidden = _actionBars.Hidden, ProcessActionsHidden = _actionBars.Hidden,
            ChartMode = Chart.Mode, VisibleMetrics = CurrentChart().VisibleMetrics, FocusMetric = CurrentChart().FocusMetric,
            BootId = _bootId, Grouped = Grouped, PinnedOnly = PinnedOnly.IsChecked == true,
            Pins = _pins.Snapshot(), ProcessSort = _processRanking.Sort, UsageSort = _usageRanking.Sort,
            ConnectionLimit = ConnectionsPanel.RowLimit, ConnectionSort = ConnectionsPanel.SortIndex, ConnectionTrafficDisplay = ConnectionsPanel.TrafficDisplayIndex, ConnectionTrafficLayoutVersion = 2, ConnectionAscending = ConnectionsPanel.SortAscending,
            ConnectionAppsOnly = ConnectionsPanel.AppsOnly, ConnectionPinnedOnly = ConnectionsPanel.PinnedOnly, ConnectionPins = ConnectionsPanel.Pins,
            JobIncludeWorkers = JobsView.IncludeWorkers, JobPins = JobsView.Pins, JobPinnedOnly = JobsView.PinnedOnly, DataTab = DataTabs.SelectedIndex, JobSort = JobsView.SortIndex, JobAscending = JobsView.SortAscending, JobFilter = JobsView.FilterIndex, JobLimit = JobsView.RowLimit, HistoryRange = _historyRange, NetworkId = _source.NetworkInterfaceId,
            AlwaysOnTop = Topmost, Captures = _captureOptions, KeepHistory = _keepHistory,
            DashboardRatio = _preferences.ChartPanelCollapsed || _preferences.ActivityPanelCollapsed ? _preferences.DashboardRatio : MainLayout.RowDefinitions[1].Height.Value / Math.Max(0.01, MainLayout.RowDefinitions[3].Height.Value)
        }).RememberChart();
    }

    private void ShowFromShortcut() => Dispatcher.UIThread.Post(() =>
    {
        if (_closing) return;
        Show(); if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        FitWindowToScreen();
        Activate(); MacDesktopIntegration.Activate();
    });

    private async Task StartAsync()
    {
        BackgroundCollectionService.RestoreAfterUpdate();
        var shortcutError = MacDesktopIntegration.SetShortcut(_preferences.ShowShortcut);
        if (shortcutError is not null) _operationStatus = UiText.Get(shortcutError);
        await _archives.SetTrendsEnabled(_preferences.KeepResourceTrends);
        await _archives.Load();
        if (_archives.Usage is { } usageArchive && UsageDate.SelectedDate == DateTime.Today)
            UsageDate.SelectedDate = usageArchive.CalendarDate(DateTimeOffset.Now).ToDateTime(TimeOnly.MinValue);
        var keep = _keepHistory;
        var range = _preferences.RetentionSeconds;
        var restart = await Task.Run(() => MacUpdateRestart.Consume(_updateRestartPath, _bootId, range, DateTimeOffset.UtcNow, Stopwatch.GetTimestamp()));
        var ordinaryFiles = await Task.Run(() => keep
            ? MacHistoryFiles.Load(_historyPath, range, DateTimeOffset.UtcNow, Stopwatch.GetTimestamp()) : new MacHistoryFilesResult(new([])));
        var ordinaryHistory = ordinaryFiles.History;
        var restored = restart?.History ?? ordinaryHistory;
        var backgroundFiles = new MacMon.Runtime.MacBackgroundHistory();
        var backgroundGeneration = backgroundFiles.Generation;
        var backgroundRecent = await Task.Run(backgroundFiles.ReadRecent);
        if (backgroundGeneration == backgroundFiles.Generation)
            restored = MacMon.Runtime.MacBackgroundMerge.Merge(restored, backgroundRecent, range,
                DateTimeOffset.UtcNow, Stopwatch.GetTimestamp());
        var reports = await Task.Run(() => MacCaptureReports.LoadRecords(_captureOptions.ReportFolder));
        if (_closing) return;
        _historyWritable = ordinaryHistory.CanSave;
        _historyOrigins.Restore(restored.Entries);
        _session.SetHistoryClockOffset(restored.ClockOffset);
        // Restore the bounded history as a batch; redraw once instead of rebuilding every intermediate view.
        _session.Recorded -= Update;
        try { foreach (var entry in restored.Entries) _session.Record(entry.Sample); }
        finally { _session.Recorded += Update; }
        RestoreInvestigation(restart, ordinaryFiles, restored);
        _captures.AddRange(reports.Select(record => record with { Peak = restored.ResolvePeak(record.Peak) }));
        RefreshCaptures();
        Update();
        LocalDiagnostics.Current?.Write(DiagnosticEvent.SamplingStarted);
        _historyReady = true;
        _sampling = _session.Run(_shutdown.Token);
        ScheduleBackgroundCatchup(backgroundFiles, backgroundGeneration, restored.Entries.LastOrDefault()?.Sample.Timestamp);
    }

    private void ClearSelection()
    {
        _selection = new ProcessSelection(MacFrameSource.IdentityPolicy);
        UpdateRetention();
    }

    private void InspectSample(MonitorSample sample)
    {
        if (!_historyOrigins.SameBoot(TrailHistory().LastOrDefault(), sample)) ClearSelection();
        _inspection.Select(sample, _session.History.Latest); Update();
        UpdateCaptureCard(); Chart.Focus(); _captureCard.ShowAt(Chart);
    }

    private async void OnClosing(object? sender, WindowClosingEventArgs args)
    {
        if (_shutdownComplete) return;
        if (DesktopMenu.HideInsteadOfClose(_preferences.MenuBarEnabled, _preferences.CloseToMenuBar,
            _menuBar?.Available == true, args.IsProgrammatic, args.CloseReason, _closing))
        { args.Cancel = true; HideToMenuBar(); return; }
        args.Cancel = true;
        if (_closing) return;
        if (_suspensions.Count > 0 && !await ResumeBeforeClosing()) return;
        if (MacUpdater.RestartRequested)
        {
            if (_preparingBackgroundUpdate) return;
            _preparingBackgroundUpdate = true;
            var backgroundError = await new BackgroundCollectionService().PrepareUpdateAsync();
            _preparingBackgroundUpdate = false;
            if (backgroundError is not null)
            {
                MacUpdater.CancelShutdown();
                BackgroundCollectionService.RestoreAfterUpdate();
                await new ProcessDialog("Background collection", UiText.Get(backgroundError)).ShowDialog<bool>(this);
                return;
            }
        }
        _closing = true;
        await StopPerformanceTestsForShutdown();
        StopDesktop();
        MacDesktopIntegration.Activated -= ShowFromShortcut; MacDesktopIntegration.Dispose();
        HideResourceDetails();
        IsEnabled = false;
        _session.Close();
        _session.Recorded -= Update;
        _session.Recorded -= RecordDiagnosticState;
        _session.Recorded -= UpdateMenuBarStatus;
        _session.LiveSampleRecorded -= _gaugeHistory.Observe;
        _session.LiveSampleRecorded -= ObserveCaptures;
        _session.LiveSampleRecorded -= JobsView.ObserveLiveSample;
        _session.LiveSampleRecorded -= CheckpointHistory;
        _session.LiveSampleRecorded -= _archives.Record;
        await JobsView.Stop();
        await StartupPanel.Stop();
        await _shutdown.CancelAsync();
        if (_startup is not null) await _startup;
        if (_sampling is not null) await _sampling;
        if (_incidentRecorder is not null) await _incidentRecorder.Complete();
        await _checkpointWriter.Complete();
        await _archives.Complete();
        await _reportWriter.Complete();
        if (_termination is not null) await _termination;
        if (_settingsSave is not null) await _settingsSave;
        await SaveBeforeShutdown();
        _shutdown.Dispose();
        _shutdownComplete = true;
        MacUpdater.CompleteShutdown();
        Close();
    }

    private void RefreshSelectionHeading(PinnedProcess? selected)
    {
        ProcessActionsPanel.IsVisible = selected is not null && ShowProcessActions.IsChecked == true;
        ProcessSelectionName.Text = selected?.Usage.Name ?? UiText.Get("Select a process");
        ToolTip.SetTip(ProcessSelectionName,selected?.Usage.Name);
        SelectionIcon.IsVisible = selected is not null;
        SelectionIcon.Source = selected is null ? null : ApplicationIcons.For(selected.Usage.ImagePath);
        ButtonIcon.SetKind(ShowProcessActions, ShowProcessActions.IsChecked == true ? "ChevronDown" : "ChevronUp");
        RevealExecutable.IsEnabled = selected is not null && selected.Usage.ImagePath.Length > 0;
    }

    private void RefreshEndProcess(PinnedProcess? selected)
    {
        EndProcess.Content = Grouped ? UiText.Get("End group…") : UiText.Get("End process…");
        EndProcess.IsEnabled = !_processActionPending && !_inspection.IsHistorical && selected?.State == PinnedProcessState.Present &&
            selected.Usage.ProcessId > 1 && (Grouped
                ? selected.Usage.MemberIds.Count > 0 && selected.Usage.MemberIds.All(pid => pid > 1 && pid != Environment.ProcessId)
                : selected.Usage.ProcessId != Environment.ProcessId);
    }

    private void RefreshSelectionActions(PinnedProcess? selected)
    {
        ToolTip.SetTip(SelectionLabel,selected?.Usage.ImagePath);
        PinSelection.IsEnabled = selected is not null && _historyOrigins.CanPin(TrailHistory().LastOrDefault(), Grouped, _inspection.IsHistorical);
        ShowProcessConnections.IsEnabled = selected is not null && CanShowConnections(selected.Usage);
        ShowProcessUsage.IsEnabled = selected is not null && UsageForProcess(selected.Usage) is not null;
        PinSelection.Content = selected is not null && _pins.Contains(selected.Usage, Grouped) ? UiText.Get("Unpin selected") : UiText.Get("Pin selected");
    }

    private void CompleteCaptureReport(MacCaptureRecord record, string? error)
    {
        if (_closing) return;
        var index = _captures.FindIndex(capture => capture.Id == record.Id);
        if (index >= 0) _captures[index] = record with { State = error is null ? "Saved" : "Failed" };
        if (error is not null) { LocalDiagnostics.Current?.Write(DiagnosticEvent.CaptureFailed); _operationStatus = UiText.Interpolate($"Capture report failed: {error}"); }
        else if (_captureOptions.Notify && !_closing) MacDesktopIntegration.Notify(UiText.Get("Automatic capture saved"), record.Label);
        RefreshCaptures();
    }
    private void UpdateUsageStatus()
    {
        var attribution = new UsageAttribution(_usagePeriod?.NotAttributedTicks ?? 0, _usagePeriod?.MachineBusyTicks ?? 0);
        UnattributedCpu.Text = attribution.Cpu; UnattributedShare.Text = attribution.Share;
        var total = _usagePeriod?.Apps.Count.ToString("N0") ?? "—";
        var active = _usagePeriod is not null && UsageScope.SelectedIndex == 0 && !_inspection.IsHistorical
            ? _usagePeriod.Apps.Count(app => app.Running > 0).ToString("N0") : "—";
        UsageStatus.Text = UiText.Get("Total") + ": " + total + " · " + UiText.Get("Active") + ": " + active;
        if (_usagePeriod is { } visiblePeriod)
            UsageCoverage.Text += " · " + UiText.Format("{0:g} – {1:g}", visiblePeriod.Since.ToLocalTime(), visiblePeriod.Latest.ToLocalTime());
        ToolTip.SetTip(UsageStatus, UsageCoverage.Text + "\n" + UiText.Get("Includes exited apps. Busy share uses observed machine CPU time. Missing intervals are excluded; disk I/O excludes network. Historical periods show lifetime observations without live running counts."));
    }

    private void RestoreInvestigation(UpdateRestartResult? restart, MacHistoryFilesResult ordinaryFiles, HistoryLoadResult restored)
    {
        if ((restart is null ? ordinaryFiles.Investigation : restart.Investigation) is { } investigation && _bootId is not null)
            _session.RestoreInvestigation(investigation.Rebase(restored.Entries.Where(entry => entry.BootId == _bootId)
                .Select(entry => entry.Sample).ToArray(), restored.RebasedKeys));
        if (restart is not null) _session.Usage.Restore(restart.Usage);
        if (restored.Entries.LastOrDefault() is { } latest)
        {
            _inspection.Select(latest.Sample);
            _operationStatus = restart is null ? UiText.Interpolate($"Restored {restored.Entries.Count} history samples; session Usage starts fresh.")
                : UiText.Get("Restored history and session usage after updating.");
        }
        if (restored.Error is not null) _operationStatus = restored.Error;
    }

    private async Task SaveBeforeShutdown()
    {
        if (MacUpdater.RestartRequested)
        {
            var updateHistory = _historyOrigins.Snapshot(_session.History.Samples);
            var usage = _session.Usage.Export();
            var updateInvestigation = _session.CaptureInvestigation();
            try { await Task.Run(() => MacUpdateRestart.Save(_updateRestartPath, _bootId, DateTimeOffset.UtcNow, updateHistory, usage, updateInvestigation)); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            { LocalDiagnostics.Current?.Write(DiagnosticEvent.SaveFailed, ex); await new ProcessDialog("Update session could not be saved", ex.Message).ShowDialog<bool>(this); }
        }
        if (_preferencesWritable)
        {
            var snapshot = PreferencesSnapshot().Normalized(_bootId);
            var history = _historyOrigins.Snapshot(_session.History.Samples);
            var investigation = _session.CaptureInvestigation();
            try
            {
                await Task.Run(() =>
                {
                    if (_historyWritable)
                    {
                        if (snapshot.KeepHistory) MacHistoryFiles.Save(_historyPath, history, investigation);
                        else MacHistoryFiles.Delete(_historyPath);
                    }
                    MacPreferenceStore.Save(_preferencesPath, snapshot);
                });
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
            { LocalDiagnostics.Current?.Write(DiagnosticEvent.SaveFailed, ex); await new ProcessDialog("Preferences or history could not be saved", UiText.Interpolate($"{ex.Message}\nThe app will close without saving these settings.")).ShowDialog<bool>(this); }
        }
    }
}

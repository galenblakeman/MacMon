using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using MonCore.MacOS;
using System.Text.Json;

namespace MacMon.PerformanceTests;

public sealed partial class PerformanceTestsWindow : Window
{
    private readonly IPerformanceRunCoordinator _coordinator;
    internal Task? ActionTask { get; private set; }
    internal Func<Task<bool>>? ConfirmStopAndClose { get; set; }
    internal Task? ClosingTask { get; private set; }
    private readonly Dictionary<PerformanceTestKind, List<PerformanceUpdate>> _updates = [];
    private readonly Dictionary<PerformanceTestKind, PerformanceReport> _reports = [];
    private readonly Dictionary<PerformanceTestKind, PerformanceConfiguration> _configurations = [];
    private PerformanceTestKind _selected;
    private string[] _names = [];
    private bool _allowClose, _confirming, _selecting;
    private readonly DispatcherTimer _chartRefresh = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private bool _chartDirty;
    private readonly Func<MacSensorSnapshot> _sensorSnapshot;
    private readonly Func<bool> _sensorsEnabled;
    private readonly Func<bool> _fahrenheit;
    private readonly Func<PerformanceDevice[]> _devices;
    private bool _updatingChartChoices;
    private readonly Dictionary<PerformanceTestKind, string> _chosenUnits = [];
    internal event Action<PerformanceTestSettings>? SettingsChanged;
    private static string DefaultDiskFolder => Path.Combine(MacPaths.AppSupport, "PerformanceTests");
    private int _targetReadVersion;
    private bool _closed;
    private PerformanceEnvironment? _environment;
    private int _lastStatusSecond = -1;
    private string? _lastStatusPhase;

    public PerformanceTestsWindow() : this(() => MacSensorSnapshot.Off, () => false, () => false) { }
    internal PerformanceTestsWindow(Func<MacSensorSnapshot> sensorSnapshot, Func<bool> sensorsEnabled, Func<bool> fahrenheit,
        IPerformanceRunCoordinator? coordinator = null, PerformanceTestSettings? settings = null, Func<PerformanceDevice[]>? devices = null)
    {
        _coordinator = coordinator ?? new PerformanceRunCoordinator();
        _sensorSnapshot = sensorSnapshot; _sensorsEnabled = sensorsEnabled; _fahrenheit = fahrenheit;
        _devices = devices ?? PerformanceNative.Devices;
        InitializeComponent();
        settings = (settings ?? new()).Normalized();
        Width = settings.Width; Height = settings.Height;
        foreach (var kind in Enum.GetValues<PerformanceTestKind>())
        {
            _updates[kind] = [];
            _configurations[kind] = new(kind, Mode: settings.Mode, Seconds: settings.Minutes * 60, Device: settings.Device,
                Directory: kind == PerformanceTestKind.Disk ? DefaultDiskFolder : null, FileBytes: settings.FileBytes,
                Passes: settings.Passes, Provider: settings.Provider, GpuWorkload: settings.GpuWorkload);
        }
        _names = Enum.GetValues<PerformanceTestKind>().Select(PerformancePresentation.Kind).ToArray();
        Navigation.ItemsSource = _names; NarrowNavigation.ItemsSource = _names;
        Navigation.SelectionChanged += (_, _) => Select(Navigation.SelectedIndex);
        NarrowNavigation.SelectionChanged += (_, _) => Select(NarrowNavigation.SelectedIndex);
        ChartUnits.SelectionChanged += (_, _) =>
        {
            if (_updatingChartChoices || ChartUnits.SelectedItem is not string unit) return;
            _chosenUnits[_selected] = unit; ShowMeasurements();
        };
        ChartPass.SelectionChanged += (_, _) => { if (!_updatingChartChoices) ShowMeasurements(); };
        RunTest.Click += (_, _) => ActionTask = RunOrStop();
        CopyResult.Click += async (_, _) =>
        {
            if (Clipboard is { } clipboard && CopySnapshot() is { } report)
            {
                try { await clipboard.SetTextAsync(report.CopyText()); }
                catch (Exception ex) when (ex is IOException or InvalidOperationException) { RunStatus.Text = UiText.Get("Could not copy result."); }
            }
        };
        RevealCleanup.Click += (_, _) =>
        {
            if (!_reports.TryGetValue(_selected, out var report) || report.CleanupPath is not { } path) return;
            try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("/usr/bin/open")
                { UseShellExecute = false, ArgumentList = { "-R", path } })?.Dispose(); }
            catch (Exception ex) when (ex is IOException or System.ComponentModel.Win32Exception)
            { RunStatus.Text = UiText.Get("Could not reveal the temporary test file."); }
        };
        _coordinator.Updated += (id, update) => Dispatcher.UIThread.Post(() => Observe(id, update));
        ResourcesChanged += (_, _) => _chartDirty = true;
        Activated += (_, _) => RefreshPresentation();
        SizeChanged += (_, _) =>
        {
            var narrow = Bounds.Width < 780;
            Sidebar.IsVisible = !narrow; NarrowNavigation.IsVisible = narrow;
            PageLayout.ColumnDefinitions[0].Width = new GridLength(narrow ? 0 : 210);
            ConfigurePageLayout();
            PublishSettings();
        };
        KeyDown += async (_, e) =>
        {
            if (e.Key == Key.F5 && e.KeyModifiers == KeyModifiers.None) { e.Handled = true; await RunOrStop(); }
            if (e.Key == Key.W && e.KeyModifiers == KeyModifiers.Meta) { e.Handled = true; Close(); }
        };
        Closing += (_, e) =>
        {
            if (_allowClose || _coordinator.Active is null) return;
            e.Cancel = true;
            if (_confirming) return;
            ClosingTask = ConfirmClose();
        };
        _chartRefresh.Tick += (_, _) => { if (_chartDirty) { _chartDirty = false; ShowMeasurements(); } };
        Opened += (_, _) => { _chartRefresh.Start(); _ = ReadEnvironment(); };
        Closed += (_, _) => { _closed = true; _chartRefresh.Stop(); _previewBitmap?.Dispose(); };
        Select(settings.Page);
    }

    internal async Task StopForShutdown() { await _coordinator.Stop(); }
    internal bool IsRunning => _coordinator.Active is not null;
    private async Task ConfirmClose()
    {
        _confirming = true;
        try
        {
            var confirmed = ConfirmStopAndClose is { } confirm ? await confirm() : await new ProcessDialog("Performance tests",
                UiText.Get("Stop the running test and close this window?"), true, "Stop and close").ShowDialog<bool>(this);
            if (confirmed) { await StopForShutdown(); _allowClose = true; Close(); }
        }
        finally { _confirming = false; }
    }
    internal PerformanceReport? CopySnapshot()
    {
        if (_coordinator.Active is not { } active) return _reports.GetValueOrDefault(_selected);
        var updates = _updates[active.Kind];
        return updates.Any(u => u.Readings.Length > 0) ? new(_coordinator.ActiveRunId, _coordinator.StartedAt, active,
            _coordinator.State, "Partial result: the test is still running.", updates.ToArray(),
            $"MacMon {typeof(Program).Assembly.GetName().Version}; {System.Runtime.InteropServices.RuntimeInformation.OSDescription}") : null;
    }
    private bool CanCopy() => _coordinator.Active is { } active
        ? _updates[active.Kind].Any(u => u.Readings.Length > 0) : _reports.ContainsKey(_selected);
    internal void RefreshPresentation()
    {
        if (_closed) return;
        _names = Enum.GetValues<PerformanceTestKind>().Select(PerformancePresentation.Kind).ToArray();
        Select((int)_selected);
        if (_environment is { } environment) ShowEnvironment(environment);
    }
    private void Select(int index)
    {
        if (_selecting || index < 0) return;
        _selecting = true;
        _selected = (PerformanceTestKind)index; Navigation.SelectedIndex = index; NarrowNavigation.SelectedIndex = index;
        _selecting = false;
        PageHeading.Text = _names[index];
        Purpose.Text = UiText.Get(index switch { 0 => "Apply a sustained workload and observe performance over time.",
            1 => "Measure single-worker memory bandwidth and access latency.", 2 => "Measure sequential file read and write speed on a selected volume.",
            _ => "Measure Internet throughput through the Mac's current route." });
        BuildFields(); ShowMeasurements(); UpdateFooter();
        PublishSettings();
    }

    private void BuildFields()
    {
        _targetReadVersion++;
        TargetContext.Text = "";
        ConfigurationFields.Children.Clear();
        _fieldTarget = ConfigurationFields;
        _serverUsed = null; _diskFreeSpace = null;
        ConfigurePageLayout();
        var config = _configurations[_selected];
        switch (_selected)
        {
            case PerformanceTestKind.CpuGpu:
                config = config with { Sensors = _sensorsEnabled() };
                _configurations[_selected] = config;
                var devices = _devices();
                if (devices.Length == 0) { config = config with { Mode = "CPU", Device = null }; _configurations[_selected] = config; }
                var settingsPanel = new StackPanel { Spacing = 4, Width = 280 };
                ConfigurationFields.Children.Add(settingsPanel); _fieldTarget = settingsPanel;
                settingsPanel.Children.Add(SectionHeading("Configuration"));
                AddWorkloadSegments(devices.Length > 0, config.Mode);
                var current = devices.FirstOrDefault(d => d.Id == config.Device) ?? devices.FirstOrDefault();
                if (current is not null && config.Mode != "CPU")
                { _configurations[_selected] = config with { Device = current.Id }; Choice("GPU", devices, current, value => Save(config => config with { Device = value.Id })); }
                if (devices.Length > 0 && config.Mode != "CPU")
                {
                    var advanced = new StackPanel(); _fieldTarget = advanced;
                    Choice("GPU workload", new[] { "Automatic", "Shader", "Geometry", "Texture" }, config.GpuWorkload, value => Save(c => c with { GpuWorkload = value }));
                    settingsPanel.Children.Add(new Expander { Header = UiText.Get("Advanced GPU options"), Content = advanced, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch });
                }
                _fieldTarget = settingsPanel;
                Choice("Duration (minutes)", new[] { 1, 3, 5, 10, 15, 30 }, config.Seconds / 60, value => Save(config => config with { Seconds = value * 60 }));
                var limits = new StackPanel(); _fieldTarget = limits;
                Context.Text = UiText.Get(devices.Length > 0 ? "Metal workloads. Automatic cycles Shader, Geometry and Texture every 10 measured seconds. Warmup excluded; stops at Serious thermal state." : "GPU unavailable. Choose CPU to run a CPU-only test.");
                var snapshot = _sensorSnapshot();
                if (config.Mode != "GPU" && (snapshot.Cpu is not null || config.CpuTemperatureLimit is not null))
                    TemperatureLimit("CPU temperature limit", config.CpuTemperatureLimit, value => Save(c => c with { CpuTemperatureLimit = value }), snapshot.Cpu is not null);
                if (config.Mode != "CPU" && (snapshot.Gpu is not null || config.GpuTemperatureLimit is not null))
                    TemperatureLimit("GPU temperature limit", config.GpuTemperatureLimit, value => Save(c => c with { GpuTemperatureLimit = value }), snapshot.Gpu is not null);
                if (!config.Sensors) limits.Children.Add(WrappedText("Enable hardware sensors in Preferences for temperature limits."));
                settingsPanel.Children.Add(new Expander { Header = UiText.Get("Temperature limits"), Content = limits,
                    IsExpanded = config.CpuTemperatureLimit is not null || config.GpuTemperatureLimit is not null,
                    HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch });
                _fieldTarget = ConfigurationFields;
                break;
            case PerformanceTestKind.Memory:
                Context.Text = UiText.Get("256 MiB buffers · 512 MiB allocation · 10 passes. Copy counts bytes read and written."); break;
            case PerformanceTestKind.Disk:
                var folder = new Button { Content = config.Directory ?? UiText.Get("Choose test folder…"), MaxWidth = 430 };
                ToolTip.SetTip(folder, config.Directory);
                folder.Click += async (_, _) =>
                {
                    var selection = await StorageProvider.OpenFolderPickerAsync(new() { Title = UiText.Get("Choose test folder…"), AllowMultiple = false });
                    if (selection.FirstOrDefault()?.TryGetLocalPath() is { } path) { Save(c => c with { Directory = path }); BuildFields(); UpdateFooter(); }
                };
                ButtonIcon.SetKind(folder, "Folder");
                var folderField = new StackPanel { Spacing = 6, Margin = new Thickness(0, 0, 12, 12), MaxWidth = 360 };
                folderField.Children.Add(UiText.Label("Test folder")); folderField.Children.Add(folder);
                ConfigurationFields.Children.Add(folderField);
                var freeField = new StackPanel { Spacing = 6, Width = 110, Margin = new Thickness(0, 0, 12, 12) };
                freeField.Children.Add(UiText.Label("Free space"));
                _diskFreeSpace = new TextBlock { Text = "—", TextWrapping = Avalonia.Media.TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) };
                Avalonia.Automation.AutomationProperties.SetName(_diskFreeSpace, UiText.Get("Free space"));
                freeField.Children.Add(_diskFreeSpace); ConfigurationFields.Children.Add(freeField);
                Choice("File size (MiB)", new[] { 256, 1024, 2048 }, (int)(config.FileBytes >> 20), value => { Save(c => c with { FileBytes = (long)value << 20 }); _ = ReadDiskTarget(_configurations[_selected], ++_targetReadVersion); });
                Choice("Passes", new[] { 1, 3, 5 }, config.Passes, value => { Save(c => c with { Passes = value }); _ = ReadDiskTarget(_configurations[_selected], ++_targetReadVersion); });
                Context.Text = UiText.Get("Local writable folders only. Temporary file is unlinked immediately; caching disabled; timed fsync. Results are filesystem throughput."); break;
            case PerformanceTestKind.Network:
                var networkPanel = new StackPanel { Spacing = 8, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch };
                ConfigurationFields.Children.Add(networkPanel); _fieldTarget = networkPanel;
                var serverRow = new Grid { ColumnDefinitions = new ColumnDefinitions("220,*") };
                networkPanel.Children.Add(serverRow);
                var providerField = new StackPanel(); serverRow.Children.Add(providerField); _fieldTarget = providerField;
                Choice("Provider", new[] { "MLab", "Cloudflare" }, config.Provider, value => { Save(c => c with { Provider = value, Consent = false }); BuildFields(); UpdateFooter(); });
                var serverField = new StackPanel { Spacing = 6, Margin = new Thickness(0, 0, 0, 12) };
                Grid.SetColumn(serverField, 1); serverRow.Children.Add(serverField);
                serverField.Children.Add(UiText.Label("Server used"));
                _serverUsed = new TextBlock { Text = UiText.Get("Not selected"), TextWrapping = Avalonia.Media.TextWrapping.Wrap };
                serverField.Children.Add(_serverUsed);
                _fieldTarget = networkPanel;
                networkPanel.Children.Add(WrappedText(config.Provider == "MLab" ? "M-Lab selects a nearby server and publishes measurement data including your public IP. Uses the current route and may transfer substantial data. No provider fallback." :
                    "Cloudflare receives your IP and test requests. Uses the current route and may transfer substantial data. HTTP latency differs from transport RTT. No provider fallback."));
                var consent = new CheckBox { Content = new TextBlock { Text = UiText.Get("I agree to this provider's test and data collection terms."),
                    TextWrapping = Avalonia.Media.TextWrapping.Wrap, MaxWidth = 420 }, IsChecked = config.Consent };
                consent.IsCheckedChanged += (_, _) => { Save(c => c with { Consent = consent.IsChecked == true }); UpdateFooter(); };
                networkPanel.Children.Add(consent);
                var policies = new WrapPanel(); networkPanel.Children.Add(policies);
                foreach (var policy in new[] { ("Privacy", config.Provider == "MLab" ? "https://www.measurementlab.net/privacy/" : "https://www.cloudflare.com/privacypolicy/"),
                    ("Terms", config.Provider == "MLab" ? "https://www.measurementlab.net/aup/" : "https://www.cloudflare.com/website-terms/") })
                {
                    var button = new Button { Content = new TextBlock { Text = UiText.Get(policy.Item1), TextDecorations = Avalonia.Media.TextDecorations.Underline },
                        ContentTemplate = null, Background = Avalonia.Media.Brushes.Transparent, BorderThickness = new Thickness(0),
                        MinHeight = 0, Padding = new Thickness(0, 2), Margin = new Thickness(20, 0, 0, 0) };
                    button.Click += async (_, _) => await Launcher.LaunchUriAsync(new Uri(policy.Item2));
                    policies.Children.Add(button);
                }
                Context.Text = UiText.Get(config.Provider == "MLab" ? "M-Lab selects a nearby server and publishes measurement data including your public IP. Uses the current route and may transfer substantial data. No provider fallback." :
                    "Cloudflare receives your IP and test requests. Uses the current route and may transfer substantial data. HTTP latency differs from transport RTT. No provider fallback."); break;
        }
        if (_selected == PerformanceTestKind.Disk) _ = ReadDiskTarget(config, _targetReadVersion);
        ConfigurationFields.IsEnabled = _coordinator.Active?.Kind != _selected;
    }

    private async Task ReadEnvironment()
    {
        var environment = await Task.Run(PerformanceNative.EnvironmentInfo);
        if (!_closed && environment is not null) ShowEnvironment(environment);
    }
    private void ShowEnvironment(PerformanceEnvironment environment)
    {
        _environment = environment;
        EnvironmentContext.Text = UiText.Format("Model: {0} · Power: {1} · Low Power Mode: {2} · Thermal state: {3}", environment.Model,
            UiText.Get(environment.PowerSource), UiText.Get(environment.LowPowerMode ? "On" : "Off"), UiText.Get(environment.ThermalState switch { 0 => "Nominal", 1 => "Fair", 2 => "Serious", 3 => "Critical", _ => "Unavailable" }));
    }
    private async Task ReadDiskTarget(PerformanceConfiguration config, int version)
    {
        try
        {
            var info = await Task.Run(() =>
            {
                var path = new DirectoryInfo(config.Directory!);
                while (!path.Exists && path.Parent is { } parent) path = parent;
                return PerformanceNative.DiskInfo(path.FullName);
            });
            if (_closed || version != _targetReadVersion) return;
            var plan = UiText.Format("Planned transfers: {0:G3} GiB written and {0:G3} GiB read.", config.FileBytes * (double)config.Passes / (1L << 30));
            if (_diskFreeSpace is not null) _diskFreeSpace.Text = info is { AvailableBytes: >= 0 }
                ? $"{info.AvailableBytes / (double)(1L << 30):G4} GiB" : "—";
            TargetContext.Text = info is null ? plan : info.Name + " · " + info.FileSystem + "\n" + plan;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        { if (!_closed && version == _targetReadVersion) TargetContext.Text = UiText.Get("Volume information is unavailable. The folder will be checked before the test."); }
    }

    private void Save(Func<PerformanceConfiguration, PerformanceConfiguration> update)
    { _configurations[_selected] = update(_configurations[_selected]); PublishSettings(); }
    private void PublishSettings()
    {
        if (!_configurations.TryGetValue(PerformanceTestKind.CpuGpu, out var cpu)) return;
        var disk = _configurations[PerformanceTestKind.Disk]; var network = _configurations[PerformanceTestKind.Network];
        SettingsChanged?.Invoke(new PerformanceTestSettings { Mode = cpu.Mode, Minutes = cpu.Seconds / 60, Device = cpu.Device,
            GpuWorkload = cpu.GpuWorkload, FileBytes = disk.FileBytes, Passes = disk.Passes, Provider = network.Provider,
            Page = (int)_selected, Width = Bounds.Width > 0 ? Bounds.Width : Width, Height = Bounds.Height > 0 ? Bounds.Height : Height }.Normalized());
    }
    private void TemperatureLimit(string label, double? celsius, Action<double?> changed, bool readable)
    {
        var fahrenheit = _fahrenheit();
        decimal Display(double c) => (decimal)(fahrenheit ? c * 9 / 5 + 32 : c);
        var enabled = new CheckBox { Content = UiText.Get(label), IsChecked = celsius is not null };
        var value = new NumericUpDown { Minimum = Display(20), Maximum = Display(120), Increment = 1,
            Value = Display(celsius ?? 90), FormatString = "F0", MinWidth = 100, IsEnabled = celsius is not null };
        Avalonia.Automation.AutomationProperties.SetName(value, UiText.Get(label) + (fahrenheit ? " °F" : " °C"));
        enabled.IsEnabled = readable || celsius is not null;
        enabled.IsCheckedChanged += (_, _) => { value.IsEnabled = enabled.IsChecked == true; Apply(); };
        value.ValueChanged += (_, _) => Apply();
        var panel = new StackPanel { Spacing = 6, Margin = new Thickness(0, 0, 12, 12) };
        panel.Children.Add(enabled); panel.Children.Add(value); panel.Children.Add(new TextBlock { Text = fahrenheit ? "°F" : "°C" });
        _fieldTarget.Children.Add(panel);
        void Apply()
        {
            var temperature = (double)(value.Value ?? Display(90));
            changed(enabled.IsChecked == true ? fahrenheit ? (temperature - 32) * 5 / 9 : temperature : null);
        }
    }
    private void Choice<T>(string label, T[] values, T selected, Action<T> changed)
    {
        var choices = values.Select(value => new FieldChoice<T>(value, value is string id ? UiText.Get(id switch { "MLab" => "Automatic (M-Lab)", "Both" => "CPU + GPU", _ => id }) : value?.ToString() ?? "")).ToArray();
        var combo = new ComboBox { ItemsSource = choices, SelectedItem = choices.FirstOrDefault(c => EqualityComparer<T>.Default.Equals(c.Value, selected)), MinWidth = 110, MaxWidth = 400 };
        combo.SelectionChanged += (_, _) => { if (combo.SelectedItem is FieldChoice<T> value) { changed(value.Value); UpdateFooter(); } };
        Avalonia.Automation.AutomationProperties.SetName(combo, UiText.Get(label));
        var panel = new StackPanel { Spacing = 6, Margin = new Thickness(0, 0, 12, 12) };
        panel.Children.Add(UiText.Label(label)); panel.Children.Add(combo); _fieldTarget.Children.Add(panel);
    }
    private sealed record FieldChoice<T>(T Value, string Label) { public override string ToString() => Label; }

    private async Task RunOrStop()
    {
        if (_confirming) return;
        if (_coordinator.Active is not null) { var stop = _coordinator.Stop(); UpdateFooter(); await stop; return; }
        var kind = _selected;
        try
        {
            if (kind == PerformanceTestKind.Disk && _configurations[kind].Directory == DefaultDiskFolder)
                Directory.CreateDirectory(DefaultDiskFolder);
            _updates[kind].Clear(); _reports.Remove(kind);
            if (kind == PerformanceTestKind.CpuGpu) { _preview = null; _drawnPreview = null; _drawnCores = null; }
            _lastStatusSecond = -1; _lastStatusPhase = null;
            var task = _coordinator.Start(_configurations[kind]);
            BuildFields(); UpdateFooter(); ShowMeasurements();
            _reports[kind] = await task;
            _updates[kind] = _reports[kind].Updates.ToList();
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            _reports[kind] = new(Guid.NewGuid(), DateTimeOffset.UtcNow, _configurations[kind], PerformanceRunState.Failed, ex.Message, [], "Preparation");
        }
        finally { BuildFields(); UpdateFooter(); ShowMeasurements(); }
    }

    private void Observe(Guid id, PerformanceUpdate update)
    {
        if (_closed || _coordinator.Active is not { } active || _coordinator.ActiveRunId != id) return;
        if (update.Preview is { Valid: true } preview) _preview = preview;
        _updates[active.Kind].Add(update with { Preview = null }); _chartDirty = true;
        CopyResult.IsEnabled = CanCopy();
        if (update.Phase == "Environment" && update.Context is { } environment)
        {
            try { if (JsonSerializer.Deserialize<PerformanceEnvironment>(environment) is { } value) ShowEnvironment(value); }
            catch (JsonException) { }
        }
        else if (active.Kind == PerformanceTestKind.Network && _selected == active.Kind && update.Context is { Length: > 0 } server)
            TargetContext.Text = UiText.Format("Server: {0}", server);
        if (update.ThermalState is { } state && _environment is { } environmentState) ShowEnvironment(environmentState with { ThermalState = state });
        if ((int)update.Seconds != _lastStatusSecond || update.Phase != _lastStatusPhase)
        {
            _lastStatusSecond = (int)update.Seconds; _lastStatusPhase = update.Phase;
            RunStatus.Text = $"{_names[(int)active.Kind]} · {UiText.Get(update.Phase)} · {TimeSpan.FromSeconds(update.Seconds):mm\\:ss}";
        }
    }
    private void ShowMeasurements()
    {
        var updates = _updates[_selected];
        PerformanceReading Display(PerformanceReading reading) => reading.Unit == "°C" && _fahrenheit()
            ? reading with { Value = reading.Value * 9 / 5 + 32, Unit = "°F" } : reading;
        var latest = updates.SelectMany(u => u.Readings).GroupBy(r => r.Name).Select(g => Display(g.Last())).ToArray();
        ShowPageResults(latest);
        RefreshPreview();
        if (_serverUsed is not null && _selected == PerformanceTestKind.Network)
            _serverUsed.Text = updates.LastOrDefault(u => u.Context is not null && u.Phase is "Download" or "Upload")?.Context ?? UiText.Get("Not selected");
        var traces = updates.Where(u => u.Phase is not ("Result" or "Median" or "Completed pass" or "Partial result" or "Completed Download" or "Completed Upload"))
            .Select(u => u with { Readings = u.Readings.Select(Display).ToArray() }).ToArray();
        var units = traces.SelectMany(u => u.Readings).Select(r => r.Unit).Distinct().ToArray();
        _updatingChartChoices = true;
        try
        {
            var selected = _chosenUnits.GetValueOrDefault(_selected);
            ChartUnits.ItemsSource = units;
            ChartUnits.IsVisible = units.Length > 1;
            ChartUnits.SelectedItem = units.Contains(selected) ? selected : units.Contains("%") ? "%" : units.FirstOrDefault();
            var pass = ChartPass.SelectedIndex;
            var passes = traces.Select(u => u.Pass).Where(p => p > 0).Distinct().Order().ToArray();
            ChartPass.IsVisible = _selected == PerformanceTestKind.Disk && passes.Length > 0;
            ChartPass.ItemsSource = new[] { UiText.Get("All passes") }.Concat(passes.Select(p => UiText.Format("Pass {0}", p))).ToArray();
            ChartPass.SelectedIndex = pass >= 0 && pass <= passes.Length ? pass : 0;
            if (ChartPass.IsVisible && ChartPass.SelectedIndex > 0) traces = traces.Where(u => u.Pass == passes[ChartPass.SelectedIndex - 1]).ToArray();
        }
        finally { _updatingChartChoices = false; }
        Chart.Updates = traces; Chart.Unit = ChartUnits.SelectedItem as string ?? "";
        Chart.PassAxis = _selected == PerformanceTestKind.Memory;
        ChartLegend.Children.Clear();
        foreach (var name in traces.SelectMany(u => u.Readings).Where(r => r.Unit == Chart.Unit).Select(r => r.Name).Distinct())
            ChartLegend.Children.Add(new TextBlock { Text = UiText.Get(name), Foreground = Chart.SeriesBrush(name), Margin = new Thickness(0, 0, 18, 4) });
        Avalonia.Automation.AutomationProperties.SetHelpText(Chart, string.Join("; ", latest.Select(r => $"{UiText.Get(r.Name)} {r.Value:G4} {r.Unit}")));
        Chart.InvalidateVisual();
        ResultDetails.Text = string.Join("\n", updates.Where(u => u.Phase is "Completed pass" or "Median" or "Result" or "Partial result" or "Completed Download" or "Completed Upload")
            .Select(u => $"{UiText.Get(u.Phase)} {u.Pass}: " + string.Join(" · ", u.Readings.Select(r => $"{UiText.Get(r.Name)} {r.Value:G4} {r.Unit}"))));
        if (_reports.TryGetValue(_selected, out var report)) ResultDetails.Text += $"\n{report.StartedAt.ToLocalTime():g} · {UiText.Get(report.State.ToString())} · {UiText.Get(report.Reason)}\n{PerformancePresentation.Configuration(report.Configuration)}";
        RevealCleanup.IsVisible = _reports.TryGetValue(_selected, out var cleanupReport) && cleanupReport.CleanupPath is not null;
        if (RevealCleanup.IsVisible) ResultDetails.Text += "\n" + UiText.Format("Remaining test file: {0}", cleanupReport!.CleanupPath);
    }
    private void UpdateFooter()
    {
        var active = _coordinator.Active;
        var items = _names.Select((name, index) => new PerformanceNavigationItem(name,
            ButtonIcon.GeometryFor(new[] { "PerformanceStress", "PerformanceMemory", "PerformanceDisk", "PerformanceNetwork" }[index]),
            active?.Kind == (PerformanceTestKind)index ? UiText.Get("Running") :
                _reports.TryGetValue((PerformanceTestKind)index, out var previous) ? UiText.Get(previous.State.ToString()) : "")).ToArray();
        _selecting = true;
        Navigation.ItemsSource = items; Navigation.SelectedIndex = (int)_selected;
        NarrowNavigation.ItemsSource = items.Select(item => item.Label + (item.HasState ? " · " + item.State : "")).ToArray();
        NarrowNavigation.SelectedIndex = (int)_selected;
        _selecting = false;
        ButtonIcon.SetKind(RunTest, active is null ? "Start" : "Stop");
        RunTest.Content = active is null ? UiText.Get("Start test") : UiText.Format("Stop {0}", _names[(int)active.Kind]);
        RunHeading.IsVisible = active is not null;
        RunHeading.Text = active is not null ? _names[(int)active.Kind] : "";
        RunTest.IsEnabled = _coordinator.State != PerformanceRunState.Stopping && (active is not null ||
            (_selected != PerformanceTestKind.Network || _configurations[_selected].Consent) && (_selected != PerformanceTestKind.Disk || _configurations[_selected].Directory is not null));
        CopyResult.IsEnabled = CanCopy();
        RunStatus.Text = active is not null ? $"{_names[(int)active.Kind]} · {UiText.Get(_coordinator.State.ToString())}" :
            _reports.TryGetValue(_selected, out var report) ? UiText.Get(report.State.ToString()) + " · " + UiText.Get(report.Reason) : UiText.Get("Ready");
        ConfigurationFields.IsEnabled = active?.Kind != _selected;
    }
}

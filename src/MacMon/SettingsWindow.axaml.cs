using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Styling;
using Avalonia.Platform;
using Avalonia.VisualTree;
using MonCore.Monitoring;
using MonCore.MacOS;

namespace MacMon;

public sealed partial class SettingsWindow : Window
{
    public static Avalonia.Data.Converters.FuncValueConverter<double, double> HalfPanelWidth { get; } = new(width => width < 440 ? width : width / 2);
    private readonly Func<SettingsValues, Task<string?>> _save;
    private bool _saving;
    private IReadOnlyList<MonitorSample> _previewSamples = [];
    private bool _resetCharts;
    private readonly ILoginItemService _loginItems;
    private readonly bool _initialAutomaticUpdateChecks;
    private readonly bool _initialAlwaysOnTop;
    public int Section => Sections.SelectedIndex;
    public SettingsWindow() : this(new MacPreferences(), [], 0, false, _ => Task.FromResult<string?>(null)) { }
    public SettingsWindow(MacPreferences preferences, IReadOnlyList<MacNetworkChoice> networks, int section,
        bool canSave, Func<SettingsValues, Task<string?>> save, IReadOnlyList<MacDiskChoice>? disks = null, ILoginItemService? loginItems = null, Func<MacSensorSnapshot>? sensors = null, Action? retrySensors = null, Func<Task>? clearResourceTrends = null, IReadOnlyList<MacGpuChoice>? gpus = null, string? activeGpuId = null, Func<MacDiskSensorSnapshot>? diskSensors = null)
    {
        preferences = preferences.Normalized(preferences.BootId);
        _save = save;
        _loginItems = loginItems ?? new NativeLoginItemService();
        InitializeComponent();
        InitializeResponsiveFields();
        InitializeDeviceSelections(preferences, gpus ?? [], activeGpuId, sensors);
        _initialAutomaticUpdateChecks = MacUpdater.AutomaticChecks;
        InitializeUpdates();
        InitializeStartup(preferences);
        MenuBarSetting.IsChecked = preferences.MenuBarEnabled; CloseToMenuBarSetting.IsChecked = preferences.CloseToMenuBar; MinimizeToMenuBarSetting.IsChecked = preferences.MinimizeToMenuBar;
        _initialAlwaysOnTop = preferences.AlwaysOnTop;
        InitializeRetention(preferences, clearResourceTrends);
        InitializeMonitoring(preferences, sensors, retrySensors, diskSensors);
        InitializeAppearanceChoices(preferences);
        InitializeStorageChoices(preferences, networks, disks);
        CaptureEditor.Load(preferences.Captures);
        InitializeAppearanceEvents();
        Sections.SelectedIndex = Math.Clamp(section, 0, SettingsSection.Count - 1);
        ShowSection();
        SaveSettings.IsEnabled = canSave;
        if (!canSave) SettingsStatus.Text = UiText.Get("Preferences cannot be saved because the existing file could not be safely loaded. The original file is preserved.");
        CancelSettings.Click += (_, _) => { if (!_saving) Close(); };
        SaveSettings.Click += async (_, _) => await Save();
        Closing += (_, args) => { if (_saving || _paletteBusy && args.CloseReason == WindowCloseReason.WindowClosing && !args.IsProgrammatic) args.Cancel = true; };
        InitializePreview();
    }

    public void PrepareCaptureRule(CaptureRuleTarget target)
    {
        Sections.SelectedIndex = SettingsSection.AutomaticCaptures;
        SettingsStatus.Text = UiText.Get("Add, update, or discard the open rule before saving Preferences.");
        if (IsVisible) CaptureEditor.PrepareTarget(target);
        else Opened += (_, _) => CaptureEditor.PrepareTarget(target);
    }

    private void ShowSection()
    {
        Control[] pages = [GeneralPage, AppearancePage, DevicesPage, HistoryPage, SensorsPage, ProcessTrafficPage, CapturesPage, UpdatesPage];
        for (var index = 0; index < pages.Length; index++) pages[index].IsVisible = Section == index;
        PageScroll.Offset = default;
    }
    private void PlatformColorsChanged(object? sender, PlatformColorValues values) => UpdatePreview();
    private void UpdatePreview()
    {
        if (PreviewScope is null) return;
        var theme = ThemeChoice.SelectedItem as string ?? "Dark";
        var variant = theme == "System" ? this.GetPlatformSettings()?.GetColorValues().ThemeVariant == PlatformThemeVariant.Dark
            ? ThemeVariant.Dark : ThemeVariant.Light : Appearance.Variant(theme);
        PreviewScope.RequestedThemeVariant = variant;
        var dark = variant == ThemeVariant.Dark;
        var palette = PaletteChoice.SelectedItem as string ?? "Classic";
        Appearance.SetThemeResources(PreviewScope.Resources, theme, dark);
        Appearance.SetPaletteResources(PreviewScope.Resources, palette, dark, theme, SelectedCustom?.Colors);
        PaletteChoice.ItemTemplate = new FuncDataTemplate<string>((choice, _) => choice is null ? null : PalettePreview(choice, theme, dark));
        PreviewChart.Mode = PreviewCpuFocus.IsChecked == true ? ResourceChartMode.Focus : ResourceChartMode.Overlay;
        PreviewChart.FocusMetric = 0;
        PreviewChart.VisibleMetrics = PreviewCpuFocus.IsChecked == true ? 1 : 63;
        PreviewChart.SensorsEnabled = PreviewCpuFocus.IsChecked == true;
        PreviewActivity.IsVisible = PreviewCpuFocus.IsChecked != true;
        PreviewChart.Fahrenheit = PreviewActivity.Fahrenheit = TemperatureUnitChoice.SelectedIndex == 1;
        if (_previewSamples.Count > 0) PreviewChart.Update(_previewSamples);
        PreviewChart.InvalidateVisual(); PreviewActivity.InvalidateVisual();
        GaugePreviewGrid.IsVisible = AppearanceTabs.SelectedIndex == 1;
        ChartPreviewGrid.IsVisible = AppearanceTabs.SelectedIndex != 1;
        RefreshPaletteRows(theme, dark);
        PreviewScope.Resources["ResourceGaugeStyle"] = GaugeChoice.SelectedItem as string ?? "Bowl";
    }
    private Control PalettePreview(string palette, string theme, bool dark)
    {
        var row = new Grid { ColumnDefinitions = new("*,Auto"), ColumnSpacing = 10 };
        var custom = NamedChartPalette.Find(_customPalettes, palette);
        var label = new TextBlock { Text = custom is null ? UiText.Get(Appearance.PaletteLabel(palette)) : UiText.Format("{0} (custom)", custom.Name) }; label.TextTrimming = Avalonia.Media.TextTrimming.CharacterEllipsis;
        ToolTip.SetTip(label, label.Text);
        label.VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center; row.Children.Add(label);
        var original = custom?.Colors ?? WinMonAppearanceCatalog.Copy(palette, !dark);
        var colors = original.Resources.Append(original.Temperature).Select(Avalonia.Media.Color.Parse).ToArray();
        var swatches = new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 3 };
        foreach (var i in new[] { 0, 1, 2, 5, 3, 4, 6 })
        {
            var swatch = new Border { Width = 12, Height = 12, CornerRadius = new(2), Background = new Avalonia.Media.SolidColorBrush(colors[i]) };
            ToolTip.SetTip(swatch, UiText.Get(new[] { "CPU", "Memory", "Disk", "Network", "GPU", "Disk 2", "Temperature" }[i])); swatches.Children.Add(swatch);
        }
        Grid.SetColumn(swatches, 1); row.Children.Add(swatches); return row;
    }

    private void RefreshLoginStatus()
    {
        var status = _loginItems.Status;
        OpenAtLogin.IsEnabled = status is LoginItemStatus.NotRegistered or LoginItemStatus.Enabled or LoginItemStatus.RequiresApproval or LoginItemStatus.NotFound;
        OpenAtLogin.IsChecked = status == LoginItemStatus.Enabled;
        StartupStatus.Text = UiText.Get(status switch
        {
            LoginItemStatus.Enabled => "On",
            LoginItemStatus.NotRegistered => "Off",
            LoginItemStatus.RequiresApproval => "Approval required. Allow MacMon in Login Items in System Settings.",
            LoginItemStatus.NotFound => "Login item not found. Turn on to register MacMon.",
            _ => "Available in the packaged MacMon app."
        });
        StartupError.IsVisible = false;
        LoginItems.IsVisible = status is LoginItemStatus.RequiresApproval or LoginItemStatus.NotFound;
    }

    private void Reject(int section, Control input, string error)
    {
        Sections.SelectedIndex = section;
        SettingsStatus.Text = UiText.Get(error);
        input.BringIntoView(); input.Focus();
    }

    private async Task Save()
    {
        if (_saving || !SaveSettings.IsEnabled) return;
        var probeTargets = ValidateSave();
        if (probeTargets is null) return;
        _saving = true; SaveSettings.IsEnabled = CancelSettings.IsEnabled = false;
        SettingsStatus.Text = UiText.Get("Saving preferences…");
        try
        {
            var values = ReadSettings(probeTargets);
            var error = await _save(values);
            if (error is not null) { SettingsStatus.Text = UiText.Get(error); return; }
            if (AutomaticUpdateChecks.IsEnabled && (AutomaticUpdateChecks.IsChecked == true) != _initialAutomaticUpdateChecks)
                MacUpdater.SetAutomaticChecks(AutomaticUpdateChecks.IsChecked == true);
            _saving = false;
            Close();
        }
        finally
        {
            _saving = false; SaveSettings.IsEnabled = CancelSettings.IsEnabled = true;
        }
    }

    private void InitializeUpdates()
    {
        InstalledVersion.Text = typeof(SettingsWindow).Assembly.GetName().Version?.ToString(3);
        AutomaticUpdateChecks.IsEnabled = CheckForUpdates.IsEnabled = MacUpdater.Available;
        AutomaticUpdateChecks.IsChecked = _initialAutomaticUpdateChecks;
        UpdateStatus.Text = UiText.Get(MacUpdater.Available
            ? "Updates are verified before installation. MacMon will ask before installing."
            : "Updates are available in release builds of MacMon.");
        CheckForUpdates.Click += (_, _) => MacUpdater.Check();
    }

    private void InitializeStartup(MacPreferences preferences)
    {
        LanguageChoice.ItemsSource = UiText.Languages;
        // Avalonia passes null while clearing/recycling dropdown containers.
        LanguageChoice.ItemTemplate = new FuncDataTemplate<LanguageChoice>((choice, _) => choice is null ? null : UiText.Label(choice.Label));
        LanguageChoice.SelectedItem = UiText.Languages.First(c => c.Id == preferences.Language);
        StartupViewChoice.ItemsSource = new[] { "Last view", "Full view", "Compact view" };
        StartupViewChoice.ItemTemplate = new FuncDataTemplate<string>((value, _) => value is null ? null : UiText.Label(value));
        StartupViewChoice.SelectedIndex = preferences.StartupView switch { "Full" => 1, "Compact" => 2, _ => 0 };
        InitializeShortcutRecorder(preferences.ShowShortcut);
        RefreshLoginStatus();
        OpenAtLogin.Click += (_, _) =>
        {
            var error = _loginItems.SetEnabled(OpenAtLogin.IsChecked == true);
            RefreshLoginStatus();
            StartupError.Text = error is null ? null : UiText.Get(error);
            StartupError.IsVisible = error is not null;
            if (error is not null) LoginItems.IsVisible = OpenAtLogin.IsEnabled;
        };
        Activated += (_, _) => RefreshLoginStatus();
        LoginItems.Click += (_, _) => _loginItems.OpenSettings();
    }

    private void InitializeRetention(MacPreferences preferences, Func<Task>? clearResourceTrends)
    {
        KeepHistorySetting.IsChecked = preferences.KeepHistory;
        KeepTrendsSetting.IsChecked = preferences.KeepResourceTrends;
        ClearResourceTrends.IsEnabled = clearResourceTrends is not null;
        ClearResourceTrends.Click += async (_, _) =>
        {
            if (clearResourceTrends is null || _saving || _paletteBusy) return;
            await PaletteOperation(async () =>
            {
                if (!await ConfirmChange("Clear resource trends…", "Delete all saved resource trends from this device? This cannot be undone.")) return;
                ClearResourceTrends.IsEnabled = false;
                try { await clearResourceTrends(); TrendsStatus.Text = UiText.Get("Resource trends cleared."); }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException)
                { TrendsStatus.Text = UiText.Get("Resource trends could not be cleared."); }
                finally { ClearResourceTrends.IsEnabled = true; }
            });
        };
    }

    private void InitializeMonitoring(MacPreferences preferences, Func<MacSensorSnapshot>? sensors, Action? retrySensors, Func<MacDiskSensorSnapshot>? diskSensors)
    {
        NetworkProbesSetting.IsChecked = preferences.NetworkProbesEnabled;
        ProbeTargetsSetting.Text = string.Join(", ", preferences.NetworkProbeTargets);
        PerAppTrafficSetting.IsChecked = preferences.PerAppTrafficEnabled;
        TrafficNavigationStatus.Text = UiText.Get(preferences.PerAppTrafficEnabled ? "On" : "Off");
        CaptureNavigationStatus.Text = UiText.Get(preferences.Captures.Enabled ? "On" : "Off");
        HardwareSensorsSetting.IsChecked = preferences.HardwareSensorsEnabled;
        TemperatureUnitChoice.ItemsSource = new[] { UiText.Get("Celsius"), UiText.Get("Fahrenheit") };
        TemperatureUnitChoice.SelectedIndex = preferences.Fahrenheit ? 1 : 0;
        void RefreshSensors() => RefreshSensorStatus(preferences, sensors, retrySensors, diskSensors);
        var sensorTimer = new Avalonia.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        sensorTimer.Tick += (_, _) => RefreshSensors();
        Opened += (_, _) => sensorTimer.Start();
        Closed += (_, _) => sensorTimer.Stop();
        RetrySensors.Click += (_, _) => { retrySensors?.Invoke(); RefreshSensors(); };
        RefreshSensors();
    }

    private void RefreshSensorStatus(MacPreferences preferences, Func<MacSensorSnapshot>? sensors, Action? retrySensors, Func<MacDiskSensorSnapshot>? diskSensors)
    {
        var snapshot = sensors?.Invoke() ?? MacSensorSnapshot.Off;
        SensorStatus.Text = SensorPresentation.Status(snapshot);
        if (diskSensors?.Invoke() is { } disksState)
        {
            DiskSensorStatus.Text = UiText.Get("Disk temperature") + " · " + SensorPresentation.DiskStatus(disksState.Primary, preferences.PrimaryDiskId is null);
            SecondDiskSensorStatus.Text = UiText.Get("Disk 2 temperature") + " · " + SensorPresentation.DiskStatus(disksState.Secondary);
            SecondDiskSensorStatus.IsVisible = preferences.SecondaryDiskId is not null;
        }
        else DiskSensorStatus.IsVisible = SecondDiskSensorStatus.IsVisible = false;
        SensorNavigationStatus.Text = UiText.Get(!preferences.HardwareSensorsEnabled ? "Off" :
            snapshot.Status is MacSensorStatus.Monitoring or MacSensorStatus.Partial ? "On" : "Unavailable");
        RetrySensors.IsEnabled = retrySensors is not null && snapshot.Status != MacSensorStatus.Off;
    }

    private void InitializeAppearanceChoices(MacPreferences preferences)
    {
        RangeChoice.SelectedIndex = Array.IndexOf(new[] { 120, 600, 1800, 3600 }, preferences.RetentionSeconds);
        PeakWindowChoice.SelectedIndex = Array.IndexOf(new[] { 60, 120, 300, 600 }, preferences.GaugePeakWindowSeconds);
        ResetCharts.Click += (_, _) => { _resetCharts = true; ResetCharts.IsEnabled = false; };
        ThemeChoice.ItemTemplate = new FuncDataTemplate<string>((theme, _) => theme is null ? null : UiText.Label(Appearance.ThemeLabel(theme)));
        ThemeChoice.ItemsSource = Appearance.Themes; ThemeChoice.SelectedItem = preferences.Theme;
        InitializePaletteLibrary(preferences);
        GaugeChoice.ItemTemplate = new FuncDataTemplate<string>((style, _) => style is null ? null : UiText.Label(ResourceGauge.StyleLabel(style)));
        GaugeChoice.ItemsSource = ResourceGauge.GaugeStyles; GaugeChoice.SelectedItem = preferences.GaugeStyle;
    }

    private void InitializeStorageChoices(MacPreferences preferences, IReadOnlyList<MacNetworkChoice> networks, IReadOnlyList<MacDiskChoice>? disks)
    {
        NetworkChoice.ItemTemplate = new FuncDataTemplate<MacNetworkChoice>((choice, _) => choice is null ? null : UiText.Label(choice.Name));
        PrimaryDiskChoice.ItemTemplate = SecondaryDiskChoice.ItemTemplate = new FuncDataTemplate<MacDiskChoice>((choice, _) => choice is null ? null : UiText.Label(choice.Name));
        NetworkChoice.ItemsSource = networks;
        NetworkChoice.SelectedItem = networks.FirstOrDefault(network => network.Id == (preferences.NetworkId ?? ""));
        var availableDisks = disks ?? [];
        MacDiskChoice[] Choices(string? selected, string fallback) => [new("", fallback), .. availableDisks,
            .. selected is { Length: > 0 } && availableDisks.All(d => d.Id != selected) ? new[] { new MacDiskChoice(selected, UiText.Interpolate($"{selected} · disconnected")) } : []];
        PrimaryDiskChoice.ItemsSource = Choices(preferences.PrimaryDiskId, "All block-storage drivers");
        SecondaryDiskChoice.ItemsSource = Choices(preferences.SecondaryDiskId, "Off");
        PrimaryDiskChoice.SelectedItem = PrimaryDiskChoice.Items.OfType<MacDiskChoice>().First(d => d.Id == (preferences.PrimaryDiskId ?? ""));
        SecondaryDiskChoice.SelectedItem = SecondaryDiskChoice.Items.OfType<MacDiskChoice>().First(d => d.Id == (preferences.SecondaryDiskId ?? ""));
    }

    private void InitializeAppearanceEvents()
    {
        AppearanceTabs.SelectionChanged += (_, args) =>
        {
            if (args.Source != AppearanceTabs) return;
            if (AppearanceTabs.SelectedIndex != 2)
            {
                ChartPreviewHost.Child = GaugePreviewHost.Child = null;
                (AppearanceTabs.SelectedIndex == 1 ? GaugePreviewHost : ChartPreviewHost).Child = PreviewScope;
                UpdatePreview();
            }
            PageScroll.Offset = default;
        };
        Sections.SelectionChanged += (_, _) => ShowSection();
        var previousTheme = ThemeChoice.SelectedItem as string;
        ThemeChoice.SelectionChanged += (_, _) =>
        {
            var theme = ThemeChoice.SelectedItem as string ?? "Dark";
            if (PaletteChoice.SelectedItem is "Classic" ||
                PaletteChoice.SelectedItem as string == Appearance.DefaultPalette(previousTheme))
                PaletteChoice.SelectedItem = Appearance.DefaultPalette(theme);
            previousTheme = theme;
            UpdatePreview();
        };
        PaletteChoice.SelectionChanged += (_, _) => { UpdatePaletteButtons(); UpdatePreview(); };
        GaugeChoice.SelectionChanged += (_, _) => UpdatePreview();
        TemperatureUnitChoice.SelectionChanged += (_, _) => UpdatePreview();
        PreviewCpuFocus.IsCheckedChanged += (_, _) => UpdatePreview();
        ActualThemeVariantChanged += (_, _) => UpdatePreview();
        if (this.GetPlatformSettings() is { } platform)
        {
            platform.ColorValuesChanged += PlatformColorsChanged;
            Closed += (_, _) => platform.ColorValuesChanged -= PlatformColorsChanged;
        }
    }

    private void InitializePreview()
    {
        var now = DateTimeOffset.Now;
        var moment = Stopwatch.GetTimestamp();
        var samples = Enumerable.Range(0, 25).Select(index => new MonitorSample(now.AddSeconds(index - 24),
            24 + 14 * Math.Sin((index - 24) * 0.6), [], 0, false, moment + (index - 24L) * Stopwatch.Frequency)
        {
            Resources = new ResourceSample { TotalMemoryBytes = 100, UsedMemoryBytes = (ulong)(62 + 4 * Math.Sin((index - 24) * 0.3)),
                CpuTemperature = new(Guid.Empty, "Preview/CPU", "CPU", "preview", "CPU", 54 + 8 * Math.Sin(index * 0.3), "Preview"),
                GpuPercent = 32 + 10 * Math.Sin(index * 0.5), DiskWriteBytesPerSecond = 1000000, DiskReadBytesPerSecond = 18 * 1048576 + Math.Sin(index * 0.8) * 5000000,
                ReceiveBytesPerSecond = 4.2 * 1048576 - 100000 + Math.Sin((index - 24) * 0.4) * 1000000, SendBytesPerSecond = 100000,
                SecondaryDiskReadBytesPerSecond = 18 * 1048576 - 1000000 + (index % 7 - 3) * 3000000, SecondaryDiskWriteBytesPerSecond = 1000000 }
        }).ToArray();
        PreviewGpu.Update(new(32, 67, 100, "32.0%", "0–100%"), UiText.Get("Device utilization"));
        PreviewCpu.Update(new(24, 67, 100, "24.0%", "0–100%"), UiText.Get("Speed unavailable"));
        PreviewMemory.Update(new(62, 72, 100, "62.0%", "0–100%"), "9.9 / 16.0 GiB");
        PreviewNetwork.Update(new(4.2 * 1048576, 8 * 1048576, 16 * 1048576, ResourceGaugeHistory.NetworkRate(4.2 * 1048576), "0–" + ResourceGaugeHistory.NetworkRate(16 * 1048576)), "↑ 800.0 Kbps");
        PreviewSecondDisk.Update(new(36, 58, 100, "36.0%", "0–100%"), "36.0 MiB/s");
        PreviewStorage.Update(new(18, 32, 100, "18.0%", "0–100%"), "18.0 MiB/s");
        PreviewChart.RangeSeconds = PreviewActivity.RangeSeconds = 24;
        _previewSamples = samples;
        PreviewChart.Update(samples); PreviewActivity.Update(samples);
        UpdatePreview();
    }

    private string[]? ValidateSave()
    {
        var primaryId = (PrimaryDiskChoice.SelectedItem as MacDiskChoice)?.Id;
        var secondaryId = (SecondaryDiskChoice.SelectedItem as MacDiskChoice)?.Id;
        if (!string.IsNullOrEmpty(primaryId) && primaryId == secondaryId)
        { Reject(SettingsSection.Devices, SecondaryDiskChoice, "Choose a different second disk, or turn it off."); return null; }
        if (CaptureEditor.ValidationError is { } captureError)
        { Reject(SettingsSection.AutomaticCaptures, CaptureEditor, captureError); return null; }
        var probeTargets = (ProbeTargetsSetting.Text ?? "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (probeTargets.Length > MonCore.Monitoring.NetworkProbeReading.MaximumTargets ||
            probeTargets.Any(t => !MonCore.Monitoring.NetworkProbeReading.IsValidTarget(t)) ||
            probeTargets.Distinct(StringComparer.OrdinalIgnoreCase).Count() != probeTargets.Length ||
            NetworkProbesSetting.IsChecked == true && probeTargets.Length == 0)
        { Reject(SettingsSection.Devices, ProbeTargetsSetting, "Enter one to three distinct host names or IP addresses for latency probes."); return null; }
        return probeTargets;
    }

    private SettingsValues ReadSettings(string[] probeTargets)
    {
        var values = new SettingsValues(ThemeChoice.SelectedItem as string ?? "Dark",
            PaletteChoice.SelectedItem as string ?? "Classic", _initialAlwaysOnTop,
            KeepHistorySetting.IsChecked == true, RangeChoice.SelectedIndex,
            (NetworkChoice.SelectedItem as MacNetworkChoice)?.Id, CaptureEditor.Value,
            GaugeChoice.SelectedItem as string ?? "Bowl")
        {
            PrimaryDiskId = SelectedDiskId(PrimaryDiskChoice), SecondaryDiskId = SelectedDiskId(SecondaryDiskChoice),
            Language = (LanguageChoice.SelectedItem as LanguageChoice)?.Id ?? "System",
            StartupView = StartupViewChoice.SelectedIndex switch { 1 => "Full", 2 => "Compact", _ => "Last" },
            ShowShortcut = (ShortcutChoice.SelectedItem as ShortcutChoice)?.Id ?? "Off",
            RetentionSeconds = new[] { 120, 600, 1800, 3600 }[Math.Clamp(RangeChoice.SelectedIndex, 0, 3)],
            GaugePeakWindowSeconds = new[] { 60, 120, 300, 600 }[Math.Clamp(PeakWindowChoice.SelectedIndex, 0, 3)],
            ResetChartPreferences = _resetCharts, CustomPalettes = _customPalettes.ToArray()
        };
        return ReadMonitoringSettings(values, probeTargets);
    }
    private static string? SelectedDiskId(ComboBox choice) =>
        (choice.SelectedItem as MacDiskChoice)?.Id is { Length: > 0 } id ? id : null;

    private SettingsValues ReadMonitoringSettings(SettingsValues values, string[] probeTargets) => values with
    {
        PerAppTrafficEnabled = PerAppTrafficSetting.IsChecked == true,
        MenuBarEnabled = MenuBarSetting.IsChecked == true, CloseToMenuBar = CloseToMenuBarSetting.IsChecked == true,
        MinimizeToMenuBar = MinimizeToMenuBarSetting.IsChecked == true, KeepResourceTrends = KeepTrendsSetting.IsChecked == true,
        NetworkProbesEnabled = NetworkProbesSetting.IsChecked == true, NetworkProbeTargets = probeTargets,
        HardwareSensorsEnabled = HardwareSensorsSetting.IsChecked == true, Fahrenheit = TemperatureUnitChoice.SelectedIndex == 1,
        GpuId = (GpuChoice.SelectedItem as MacGpuChoice)?.Id, CpuFanId = (CpuFanChoice.SelectedItem as FanChannelChoice)?.Id,
        GpuFanChannels = SelectedGpuFanChannels()
    };
}

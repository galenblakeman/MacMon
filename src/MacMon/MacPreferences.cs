using System.Text.Json;
using MonCore.MacOS;
using MonCore.Monitoring;

namespace MacMon;

public sealed record MacPreferences
{
    public int Version { get; init; } = 1;
    public string? BootId { get; init; }
    public bool Grouped { get; init; }
    public bool PinnedOnly { get; init; }
    public int ProcessSort { get; init; }
    public int UsageSort { get; init; }
    public bool ProcessAscending { get; init; }
    public bool UsageAscending { get; init; }
    public int ProcessLimit { get; init; }
    public int UsageLimit { get; init; }
    public bool ProcessAppsOnly { get; init; }
    public bool UsageAppsOnly { get; init; }
    public bool ProcessActionsHidden { get; init; }
    public bool? ActionsHidden { get; init; }
    public int TabOrderVersion { get; init; } = 2;
    public int JobLimit { get; init; }
    public int DataTab { get; init; }
    public int ConnectionLimit { get; init; } = 10;
    public int ConnectionSort { get; init; } = 3;
    public int ConnectionTrafficDisplay { get; init; }
    public int ConnectionTrafficLayoutVersion { get; init; }
    public bool ConnectionAscending { get; init; }
    public bool ConnectionAppsOnly { get; init; }
    public bool ConnectionPinnedOnly { get; init; }
    public string[] ConnectionPins { get; init; } = [];
    public bool JobIncludeWorkers { get; init; }
    public bool JobPinnedOnly { get; init; }
    public SavedLaunchdPin[] JobPins { get; init; } = [];
    public int JobSort { get; init; }
    public bool? JobAscending { get; init; }
    public int JobFilter { get; init; }
    public ResourceChartMode ChartMode { get; init; }
    public ResourceChartMode LastStandardChartMode { get; init; }
    public int VisibleMetrics { get; init; } = 31;
    public int FocusMetric { get; init; }
    public int HistoryRange { get; init; } = 2;
    public int RetentionSeconds { get; init; } = 1800;
    public int GaugePeakWindowSeconds { get; init; } = 120;
    public bool ChartControlsCollapsed { get; init; } = true;
    public bool ChartPanelCollapsed { get; init; }
    public bool HistoryEventsCollapsed { get; init; } = true;
    public double HistoryEventsRatio { get; init; } = .5;
    public bool ActivityPanelCollapsed { get; init; }
    public ChartConfiguration[] ChartConfigurations { get; init; } = [];

    public MacPreferences RememberChart() => this with
    {
        ChartConfigurations = Enum.GetValues<ResourceChartMode>()
            .SelectMany(mode => mode == ResourceChartMode.Focus ? Enumerable.Range(0, 6).Select(focus => (Mode: mode, Focus: focus)) : [(Mode: mode, Focus: 0)])
            .Select(key => key.Mode == ChartMode && (key.Mode != ResourceChartMode.Focus || key.Focus == FocusMetric)
                ? new ChartConfiguration { Mode = key.Mode, VisibleMetrics = VisibleMetrics, HistoryRange = HistoryRange,
                    FocusMetric = FocusMetric, ControlsCollapsed = ChartControlsCollapsed }.Normalized()
                : (ChartConfigurations?.FirstOrDefault(item => item is not null && item.Mode == key.Mode &&
                        (key.Mode != ResourceChartMode.Focus || item.FocusMetric == key.Focus))
                    ?? new ChartConfiguration { Mode = key.Mode, FocusMetric = key.Focus,
                        VisibleMetrics = key.Mode == ResourceChartMode.Focus ? 1 << key.Focus : 63 }).Normalized()).ToArray()
    };
    public MacPreferences SelectChart(ResourceChartMode mode, int? focus = null)
    {
        var remembered = RememberChart();
        var selectedFocus = Math.Clamp(focus ?? FocusMetric, 0, 5);
        var chart = remembered.ChartConfigurations.Single(item => item.Mode == mode &&
            (mode != ResourceChartMode.Focus || item.FocusMetric == selectedFocus));
        var mask = chart.VisibleMetrics;
        if (mode == ResourceChartMode.LogicalProcessors) mask |= 1;
        if (mode == ResourceChartMode.Focus) mask |= 1 << selectedFocus;
        var lastStandard = ChartMode == ResourceChartMode.Temperatures ? LastStandardChartMode : ChartMode;
        return remembered with { LastStandardChartMode = mode == ResourceChartMode.Temperatures ? lastStandard : mode,
            ChartMode = mode, VisibleMetrics = mask, HistoryRange = chart.HistoryRange,
            FocusMetric = selectedFocus, ChartControlsCollapsed = chart.ControlsCollapsed };
    }
    public MacPreferences ResetCharts() => (this with { ChartMode = ResourceChartMode.Overlay, LastStandardChartMode = ResourceChartMode.Overlay,
        VisibleMetrics = 63, HistoryRange = 2, FocusMetric = 0, ChartControlsCollapsed = true,
        ChartConfigurations = [] }).RememberChart();
    public string? GpuId { get; init; }
    public string? CpuFanId { get; init; }
    public Dictionary<string, string> GpuFanChannels { get; init; } = new(StringComparer.Ordinal);
    internal static string? ChannelId(string? id) => string.IsNullOrWhiteSpace(id) || id.Length > 1024 || id.Any(char.IsControl) ? null : id;
    internal static Dictionary<string, string> FanChannels(Dictionary<string, string>? channels) => (channels ?? [])
        .Where(pair => ChannelId(pair.Key) is not null && ChannelId(pair.Value) is not null).Take(32)
        .ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);
    public string? NetworkId { get; init; }
    public bool PerAppTrafficEnabled { get; init; }
    public bool HardwareSensorsEnabled { get; init; }
    public bool Fahrenheit { get; init; }
    public bool NetworkProbesEnabled { get; init; }
    public string[] NetworkProbeTargets { get; init; } = [];
    public string? PrimaryDiskId { get; init; }
    public string? SecondaryDiskId { get; init; }
    public bool CompactMode { get; init; }
    public double CompactWidth { get; init; } = 1000;
    public bool MenuBarEnabled { get; init; }
    public bool MinimizeToMenuBar { get; init; }
    public bool CloseToMenuBar { get; init; }
    public SavedWindowPosition? FullPosition { get; init; }
    public SavedWindowPosition? CompactPosition { get; init; }
    public bool AlwaysOnTop { get; init; }
    public string Theme { get; init; } = "Dark";
    public string Language { get; init; } = "System";
    public string StartupView { get; init; } = "Last";
    public string ShowShortcut { get; init; } = "Off";
    public string GaugeStyle { get; init; } = "Bowl";
    public string Palette { get; init; } = "Classic";
    [System.Text.Json.Serialization.JsonConverter(typeof(PaletteCollectionConverter))]
    public NamedChartPalette[] CustomPalettes { get; init; } = [];
    public double Width { get; init; } = 836;
    public double Height { get; init; } = 840;
    public double DashboardRatio { get; init; } = 1.15;
    public bool KeepHistory { get; init; }
    public bool KeepResourceTrends { get; init; } = true;
    public SavedProcessPin[] Pins { get; init; } = [];
    public MacCaptureOptions Captures { get; init; } = MacCaptureOptions.Default;
    public PerformanceTestSettings PerformanceTests { get; init; } = new();

    public MacPreferences Normalized(string? bootId) => NormalizeIdentity(bootId)
        .NormalizeAppearance().NormalizeDesktop().NormalizeCharts().NormalizeRetention()
        .NormalizeDevices().NormalizeTables().NormalizeConnectionLayout().NormalizeWindowSize();

    // Boot identity and saved pins must use the same pre-migration profile.
    // Each phase keeps dependent fields together so every RHS reads the original phase values.
    private MacPreferences NormalizeIdentity(string? bootId) => this with
    {
        BootId = bootId,
        Pins = ProcessPins.Normalize((Pins ?? []).Where(pin => pin is not null &&
            (pin.Grouped || bootId is not null && BootId == bootId)).Take(512), MacFrameSource.IdentityPolicy),
    };

    private MacPreferences NormalizeAppearance() => this with
    {
        Theme = Appearance.NormalizeTheme(Theme),
        Palette = Appearance.NormalizePalette(Palette, NamedChartPalette.Normalize(CustomPalettes)),
        CustomPalettes = NamedChartPalette.Normalize(CustomPalettes),
        GaugeStyle = ResourceGauge.NormalizeStyle(GaugeStyle),
        Language = UiText.NormalizeLanguage(Language),
        StartupView = StartupView is "Full" or "Compact" ? StartupView : "Last",
        ShowShortcut = MacDesktopIntegration.NormalizeShortcut(ShowShortcut),
    };

    private MacPreferences NormalizeDesktop() => this with
    {
        PerformanceTests = (PerformanceTests ?? new()).Normalized(),
        ActionsHidden = ActionsHidden ?? ProcessActionsHidden,
        ProcessActionsHidden = ActionsHidden ?? ProcessActionsHidden,
        CloseToMenuBar = MenuBarEnabled && CloseToMenuBar,
        MinimizeToMenuBar = MenuBarEnabled && MinimizeToMenuBar,
        FullPosition = FullPosition is { Valid: true } ? FullPosition : null,
        CompactPosition = CompactPosition is { Valid: true } ? CompactPosition : null,
    };

    private MacPreferences NormalizeCharts() => this with
    {
        HistoryEventsRatio = double.IsFinite(HistoryEventsRatio) ? Math.Clamp(HistoryEventsRatio, .25, .6) : .5,
        ChartConfigurations = (ChartConfigurations ?? []).Where(item => item is not null && Enum.IsDefined(item.Mode))
            .Select(item => item.Normalized()).GroupBy(item => (item.Mode, item.FocusMetric)).Select(group => group.First()).ToArray(),
        LastStandardChartMode = Enum.IsDefined(LastStandardChartMode) && LastStandardChartMode != ResourceChartMode.Temperatures ? LastStandardChartMode : ResourceChartMode.Overlay,
        ChartMode = Enum.IsDefined(ChartMode) ? ChartMode : ResourceChartMode.Overlay,
        VisibleMetrics = (VisibleMetrics & 63) | (ChartMode == ResourceChartMode.Focus ? 1 << Math.Clamp(FocusMetric, 0, 5) : 0),
        FocusMetric = ChartMode is ResourceChartMode.Focus or ResourceChartMode.Temperatures
            ? Math.Clamp(FocusMetric, 0, 5) : ResourceCharts.Focus(VisibleMetrics & 63, FocusMetric),
    };

    private MacPreferences NormalizeRetention() => this with
    {
        RetentionSeconds = RetentionSeconds is 120 or 600 or 1800 or 3600 ? RetentionSeconds : 1800,
        GaugePeakWindowSeconds = GaugePeakWindowSeconds is 60 or 120 or 300 or 600 ? GaugePeakWindowSeconds : 120,
        Captures = (Captures ?? MacCaptureOptions.Default).Normalized(),
    };

    private MacPreferences NormalizeDevices() => this with
    {
        NetworkId = string.IsNullOrWhiteSpace(NetworkId) || NetworkId.Length > 256 ? null : NetworkId,
        GpuId = ChannelId(GpuId),
        CpuFanId = ChannelId(CpuFanId),
        GpuFanChannels = FanChannels(GpuFanChannels),
        PrimaryDiskId = NormalizeDiskId(PrimaryDiskId),
        SecondaryDiskId = SecondaryDiskId == PrimaryDiskId ? null : NormalizeDiskId(SecondaryDiskId),
        NetworkProbeTargets = (NetworkProbeTargets ?? []).Where(MonCore.Monitoring.NetworkProbeReading.IsValidTarget)
            .Distinct(StringComparer.OrdinalIgnoreCase).Take(MonCore.Monitoring.NetworkProbeReading.MaximumTargets).ToArray(),
    };

    private MacPreferences NormalizeTables() => this with
    {
        ProcessSort = Math.Clamp(ProcessSort, 0, 6),
        UsageSort = Math.Clamp(UsageSort, 0, 6),
        JobPins = SavedLaunchdPin.Normalize(JobPins),
        JobLimit = TablePresentation.NormalizeLimit(JobLimit),
        TabOrderVersion = 2,
        ProcessLimit = TablePresentation.NormalizeLimit(ProcessLimit),
        UsageLimit = TablePresentation.NormalizeLimit(UsageLimit),
        ConnectionPins = NormalizeConnectionPins(ConnectionPins),
        DataTab = Math.Clamp(DataTab, 0, 4),
        JobSort = Math.Clamp(JobSort, 0, 5),
        JobFilter = Math.Clamp(JobFilter, 0, 2),
        HistoryRange = Math.Clamp(HistoryRange, 0, 3),
    };

    private MacPreferences NormalizeConnectionLayout() => this with
    {
        ConnectionLimit = TablePresentation.NormalizeLimit(ConnectionLimit),
        ConnectionSort = ConnectionTrafficLayoutVersion == 0 && ConnectionTrafficDisplay != 0 && ConnectionSort is 3 or 4 ? ConnectionSort + 2 : Math.Clamp(ConnectionSort, 0, 6),
        ConnectionTrafficDisplay = ConnectionTrafficLayoutVersion switch
        {
            0 => ConnectionTrafficDisplay switch { 1 => 3, 2 => 0, _ => 1 },
            1 => ConnectionTrafficDisplay switch { 0 => 0, 3 => 2, 4 => 3, _ => 1 },
            _ => Math.Clamp(ConnectionTrafficDisplay, 0, 3)
        },
        ConnectionTrafficLayoutVersion = 2,
    };

    private MacPreferences NormalizeWindowSize() => this with
    {
        CompactWidth = double.IsFinite(CompactWidth) ? Math.Clamp(CompactWidth, WindowViewState.CompactMinimumWidth, 2400) : 1000,
        Width = double.IsFinite(Width) ? Math.Clamp(Width, 800, 2400) : 836,
        Height = double.IsFinite(Height) ? Math.Clamp(Height, WindowViewState.FullMinimumHeight(ChartPanelCollapsed, ActivityPanelCollapsed), 1800) : 840,
        DashboardRatio = double.IsFinite(DashboardRatio) ? Math.Clamp(DashboardRatio, 0.25, 5) : 1.15,
    };

    internal static string[] NormalizeConnectionPins(IEnumerable<string>? paths) => (paths ?? [])
        .Where(path => !string.IsNullOrEmpty(path) && path.Length <= 4096 && path.StartsWith('/') && !path.Any(char.IsControl))
        .Take(256).Distinct(StringComparer.Ordinal).ToArray();
    // Apple names its built-in SSD media "APPLE SSD <model>". Require one
    // unambiguous device; never pick an arbitrary disk or a disk image.
    internal static string? DefaultDisk(IEnumerable<MacDiskChoice> disks)
    {
        var candidates = disks.Where(d => d.Name.Contains(" · APPLE SSD ", StringComparison.OrdinalIgnoreCase))
            .Take(2).ToArray();
        return candidates.Length == 1 ? candidates[0].Id : null;
    }

    internal static string? NormalizeDiskId(string? value) => string.IsNullOrWhiteSpace(value) || value.Length > 512 || value.Any(char.IsControl) ? null : value;
}

public sealed record PreferenceLoadResult(MacPreferences Preferences, string? Error = null, bool CanSave = true, bool DefaultPrimaryDisk = true);

public static class MacPreferenceStore
{
    public static PreferenceLoadResult Load(string path, string? bootId)
    {
        if (!File.Exists(path)) return new(new MacPreferences().Normalized(bootId));
        try
        {
            if (new FileInfo(path).Length > 1_048_576) throw new JsonException("Settings file exceeds the size limit.");
            var json = File.ReadAllText(path);
            var settings = JsonSerializer.Deserialize<MacPreferences>(json) ?? throw new JsonException("Empty settings.");
            using var document = JsonDocument.Parse(json);
            settings = Migrate(settings, document.RootElement);
            if (settings.Version != 1) return new(new MacPreferences().Normalized(bootId), "Settings use an unsupported version; the original file will be preserved.", false);
            return new(settings.Normalized(bootId), DefaultPrimaryDisk: !document.RootElement.TryGetProperty(nameof(MacPreferences.PrimaryDiskId), out _));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            var preserved = path + $".invalid-{DateTime.UtcNow:yyyyMMddHHmmss}-{Guid.NewGuid():N}";
            try { File.Move(path, preserved); }
            catch (Exception moveError) when (moveError is IOException or UnauthorizedAccessException)
            { return new(new MacPreferences().Normalized(bootId), $"Could not read or preserve settings: {ex.Message}", false); }
            return new(new MacPreferences().Normalized(bootId), $"Using defaults; unreadable settings preserved at {preserved}");
        }
    }

    public static void Save(string path, MacPreferences preferences)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            { JsonSerializer.Serialize(stream, preferences); stream.Flush(true); }
            File.Move(temporary, path, true);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }
    private static MacPreferences Migrate(MacPreferences settings, JsonElement root)
    {
        if (!root.TryGetProperty(nameof(MacPreferences.TabOrderVersion), out _))
            settings = settings with
            {
                DataTab = settings.DataTab switch { 1 => 2, 2 => 1, _ => settings.DataTab },
                DashboardRatio = settings.DashboardRatio == 2 ? 1.15 : settings.DashboardRatio
            };
        if (!root.TryGetProperty(nameof(MacPreferences.TabOrderVersion), out var tabOrder) || tabOrder.GetInt32() < 2)
            settings = settings with { DataTab = settings.DataTab switch { 2 => 3, 3 => 2, _ => settings.DataTab }, TabOrderVersion = 2 };
        if (!root.TryGetProperty(nameof(MacPreferences.RetentionSeconds), out _))
            settings = settings with { RetentionSeconds = settings.HistoryRange switch { 1 => 600, 2 => 1800, 3 => 3600, _ => 120 } };
        return settings;
    }
}

// A display preference, never a control identity. Every action still revalidates the reader context.
public sealed record SavedLaunchdPin(uint UserId, string Manager, string Label)
{
    public static SavedLaunchdPin From(LaunchdJobId id) => new(id.Context.UserId, id.Context.Manager, id.Label);
    public static SavedLaunchdPin[] Normalize(IEnumerable<SavedLaunchdPin>? pins) => (pins ?? [])
        .Where(pin => pin is not null && pin.UserId > 0 && Valid(pin.Manager, 128) && Valid(pin.Label, 4096))
        .Take(256).Distinct().ToArray();
    private static bool Valid(string? value, int maximum) => !string.IsNullOrWhiteSpace(value) &&
        value.Length <= maximum && !value.Any(char.IsControl);
}

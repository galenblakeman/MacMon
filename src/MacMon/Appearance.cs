using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;

namespace MacMon;

public sealed record PaletteColors(Color Cpu, Color Memory, Color Network, Color Storage, Color Gpu, Color SecondDisk)
{
    public Color[] All => [Cpu, Memory, Network, Storage, Gpu, SecondDisk];
}

public static class Appearance
{
    public static IReadOnlyList<string> Themes { get; } = Array.AsReadOnly(new[] { "System", "Light", "Dark" }.Concat(WinMonAppearanceCatalog.Finishes.Keys.OrderBy(ThemeLabel, StringComparer.OrdinalIgnoreCase)).ToArray());
    public static IReadOnlyList<string> Palettes { get; } = WinMonAppearanceCatalog.Palettes;
    public static string NormalizeTheme(string? theme) => Themes.Contains(theme) ? theme! : "Dark";
    public static string NormalizePalette(string? palette, IEnumerable<NamedChartPalette>? custom = null) => NamedChartPalette.Find(custom, palette)?.Selection ?? (palette == "High contrast" ? "High-Contrast & Inclusive" : Palettes.Contains(palette) ? palette! : "Classic");
    public static ThemeVariant Variant(string? theme) => NormalizeTheme(theme) switch
    { "Light" => ThemeVariant.Light, "Dark" => ThemeVariant.Dark, var name when WinMonAppearanceCatalog.Finishes.TryGetValue(name, out var finish) => finish.Light ? ThemeVariant.Light : ThemeVariant.Dark, _ => ThemeVariant.Default };

    public static Color Card(bool dark) => Color.Parse(dark ? "#20262D" : "#FFFFFF");
    public static PaletteColors Colors(string? palette, bool dark, bool text = false, string? theme = null, CustomChartPalette? custom = null)
    {
        var source = custom?.Normalize()?.Resources ?? WinMonAppearanceCatalog.Colors(palette, !dark);
        var hues = new[] { source[0], source[1], source[3], source[2], source[4], source[5] };
        var finish = theme is not null ? WinMonAppearanceCatalog.Finishes.GetValueOrDefault(theme) : null;
        var surface = Color.Parse(finish?.Surface ?? (dark ? "#15191E" : "#F0F5FA"));
        var plot = Color.Parse(finish?.Plot ?? (dark ? "#15191E" : "#FFFFFF"));
        var colors = hues.Select(hue => EnsureContrast(Color.Parse(hue), text ? surface : plot, plot,
            !dark, text ? 4.75 : 3.5, 3.5)).ToArray();
        return new(colors[0], colors[1], colors[2], colors[3], colors[4], colors[5]);
    }

    public static string DefaultPalette(string? theme) => WinMonAppearanceCatalog.PaletteForTheme(theme);
    public static string ThemeLabel(string theme) => theme switch
    {
        "MidnightInk" => "Midnight", "EvergreenInstrument" => "Evergreen",
        "FrostedPorcelain" => "Frost", "SmokedSapphire" => "Sapphire", _ => theme
    };
    public static string PaletteLabel(string palette) => palette switch
    {
        "High-Contrast & Inclusive" => "High-Contrast", "Sophisticated Pastel" => "Sophisticated",
        "Vibrant Monochromatic Shift" => "Vibrant", "Warm Earth Tones" => "Earth Tones", _ => palette
    };
    private static readonly string[] ThemeResourceKeys = ["MacWindowBrush", "MacCardBrush", "MacChromeBrush", "MacHeaderBrush",
        "MacPlotBrush", "MacTextBrush", "MacMutedBrush", "MacGridBrush", "MacGaugeTrackBrush", "MacMarkerBrush", "MacSearchBrush"];

    public static void SetThemeResources(IResourceDictionary resources, string theme, bool dark)
    {
        var finish = WinMonAppearanceCatalog.Finishes.GetValueOrDefault(theme);
        var colors = finish is null ? DefaultThemeColors(dark) : FinishThemeColors(finish);
        for (var index = 0; index < colors.Length; index++)
            resources[ThemeResourceKeys[index]] = new SolidColorBrush(Color.Parse(colors[index]));
        SetThemeSurfaces(resources, finish);
        var inactive = finish is null ? colors[6] : WinMonThemeFinishes.InactiveTabText(theme, finish);
        resources["MacInactiveTabBrush"] = new SolidColorBrush(Color.Parse(inactive));
    }

    private static string[] DefaultThemeColors(bool dark) => dark
        ? ["#15191E", "#20262D", "#30343B", "#252A31", "#15191E", "#EDF2F6", "#B3BDC8", "#35404B", "#35404B", "#EDF2F6", "#15191E"]
        : ["#F0F5FA", "#FFFFFF", "#DCE7F1", "#E5EEF7", "#FFFFFF", "#20334A", "#465D78", "#CCD9E5", "#CCD9E5", "#20334A", "#FFFFFF"];

    private static string[] FinishThemeColors(WinMonThemeFinishes.Finish finish) =>
        [finish.Surface, finish.Raised, finish.Chrome, finish.Header, finish.Plot, finish.Text, finish.Muted,
         finish.Line, finish.GaugeTrack, finish.Text, finish.Search];

    private static void SetThemeSurfaces(IResourceDictionary resources, WinMonThemeFinishes.Finish? finish)
    {
        resources["MacPanelBrush"] = finish is { Brushed: true } ? WinMonThemeFinishes.PanelBrush(finish) : resources["MacWindowBrush"];
        resources["MacChromeSurfaceBrush"] = finish is { Brushed: true } ? WinMonThemeFinishes.ChromeBrush(finish, false) : resources["MacChromeBrush"];
        resources["MacHeaderSurfaceBrush"] = finish is { Brushed: true } ? WinMonThemeFinishes.ChromeBrush(finish, true)
            : finish is { GlassSheen: true } ? WinMonThemeFinishes.GlassHeaderBrush(finish, 255) : resources["MacHeaderBrush"];
    }

    public static double Contrast(Color left, Color right)
    {
        static double Luminance(Color color)
        {
            static double Linear(byte value) => value / 255d <= 0.04045 ? value / 255d / 12.92 : Math.Pow((value / 255d + 0.055) / 1.055, 2.4);
            return 0.2126 * Linear(color.R) + 0.7152 * Linear(color.G) + 0.0722 * Linear(color.B);
        }
        var a = Luminance(left); var b = Luminance(right);
        return (Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05);
    }

    // Ported from WinMon 5.8.3 ChartPalettes.cs; retained MIT license in dependencies/winmon-ui.
    private static Color EnsureContrast(Color color, Color surface, Color plot, bool light,
        double readoutMinimum, double traceMinimum)
    {
        bool Passes(Color candidate)
        {
            return Contrast(candidate, surface) >= readoutMinimum &&
                   Contrast(candidate, plot) >= traceMinimum;
        }

        if (Passes(color)) return color;

        // Move along the original hue and saturation, changing lightness only.
        var r = color.R / 255d;
        var g = color.G / 255d;
        var b = color.B / 255d;
        var maximum = Math.Max(r, Math.Max(g, b));
        var minimum = Math.Min(r, Math.Min(g, b));
        var delta = maximum - minimum;
        var originalLightness = (maximum + minimum) / 2;
        var saturation = delta == 0 ? 0 : delta / (1 - Math.Abs(2 * originalLightness - 1));
        var hue = delta == 0 ? 0
            : maximum == r ? ((g - b) / delta + 6) % 6
            : maximum == g ? (b - r) / delta + 2 : (r - g) / delta + 4;

        Color At(double value)
        {
            var chroma = (1 - Math.Abs(2 * value - 1)) * saturation;
            // Darkened yellow reads as olive, so turn yellows toward amber as they darken; limes stay green.
            var shifted = light && hue is > 0.65 and < 1.1
                ? hue - (hue - 0.65) * Math.Min(1, (originalLightness - value) / 0.25)
                : hue;
            var x = chroma * (1 - Math.Abs(shifted % 2 - 1));
            var offset = value - chroma / 2;
            var (red, green, blue) = shifted switch
            {
                < 1 => (chroma, x, 0d),
                < 2 => (x, chroma, 0d),
                < 3 => (0d, chroma, x),
                < 4 => (0d, x, chroma),
                < 5 => (x, 0d, chroma),
                _ => (chroma, 0d, x)
            };
            return Color.FromRgb((byte)Math.Round((red + offset) * 255),
                (byte)Math.Round((green + offset) * 255), (byte)Math.Round((blue + offset) * 255));
        }

        var low = light ? 0d : originalLightness;
        var high = light ? originalLightness : 1d;
        for (var i = 0; i < 20; i++)
        {
            var middle = (low + high) / 2;
            if (Passes(At(middle)) == light) low = middle;
            else high = middle;
        }

        var adjusted = At(light ? low : high);
        return adjusted;
    }

    public static Color TemperatureColor(string? palette, bool dark, string? theme = null, CustomChartPalette? custom = null)
    {
        var finish = theme is null ? null : WinMonAppearanceCatalog.Finishes.GetValueOrDefault(theme);
        var plot = Color.Parse(finish?.Plot ?? (dark ? "#15191E" : "#FFFFFF"));
        var color = Color.Parse(custom?.Temperature ?? WinMonAppearanceCatalog.Temperature(palette, !dark));
        return EnsureContrast(color, plot, plot, !dark, 4.75, 3.5);
    }

    public static void SetPaletteResources(IResourceDictionary resources, string palette, bool dark, string? theme = null, CustomChartPalette? custom = null)
    {
        resources["MacSeriesPatterns"] = palette is "Colorblind" or "High-Contrast & Inclusive";
        var temperature = TemperatureColor(palette, dark, theme, custom);
        resources["TemperatureStroke"] = new SolidColorBrush(temperature);
        var strokes = Colors(palette, dark, false, theme, custom).All;
        var labels = Colors(palette, dark, true, theme, custom).All;
        SetControlPaletteResources(resources, labels, dark, theme, custom);
        var names = new[] { "Cpu", "Memory", "Network", "Storage", "Gpu", "SecondDisk" };
        for (var i = 0; i < names.Length; i++)
        {
            resources[names[i] + "Stroke"] = new SolidColorBrush(strokes[i]);
            resources[names[i] + "Text"] = new SolidColorBrush(labels[i]);
        }
    }
    private static void SetControlPaletteResources(IResourceDictionary resources, Color[] labels, bool dark, string? theme, CustomChartPalette? custom)
    {
        var finish = theme is null ? null : WinMonAppearanceCatalog.Finishes.GetValueOrDefault(theme);
        resources["MacAccentBrush"] = new SolidColorBrush(Color.Parse(finish?.UiAccent ?? (dark ? (custom is null ? labels[0] : Colors("Classic", true, true).Cpu).ToString() : "#1469B5")));
        resources["MacButtonSelectedBrush"] = new SolidColorBrush(Color.Parse(finish?.Selected ?? (dark ? "#20262D" : "#1469B5")));
        resources["MacButtonSelectedTextBrush"] = new SolidColorBrush(Color.Parse(finish?.SelectedText ?? (dark ? "#EDF2F6" : "#FFFFFF")));
        SetSegmentPaletteResources(resources, dark, theme);
    }

    private static void SetSegmentPaletteResources(IResourceDictionary resources, bool dark, string? theme)
    {
        var finish = theme is null ? null : WinMonAppearanceCatalog.Finishes.GetValueOrDefault(theme);
        var segment = Color.Parse(finish?.SegmentSelected ?? (dark ? "#3D4855" : "#1469B5"));
        var chipText = Color.Parse(finish is null ? (dark ? "#EDF2F6" : "#FFFFFF")
            : finish.ChipSelectedText ?? (finish.Light ? finish.Text : finish.SelectedText!));
        resources["MacSegmentSelectedBrush"] = new SolidColorBrush(segment);
        resources["MacChipSelectedTextBrush"] = new SolidColorBrush(chipText);
    }
}

/// <summary>Only fields edited in Settings are merged; live view, window and pin state stay current.</summary>
public sealed record SettingsValues(string Theme, string Palette, bool AlwaysOnTop, bool KeepHistory,
    int HistoryRange, string? NetworkId, MacCaptureOptions Captures, string GaugeStyle = "Bowl", string? PrimaryDiskId = null, string? SecondaryDiskId = null,
    string Language = "System", string StartupView = "Last", string ShowShortcut = "Off", int RetentionSeconds = 1800, int GaugePeakWindowSeconds = 120, bool ResetChartPreferences = false, bool PerAppTrafficEnabled = false, bool MenuBarEnabled = false, bool CloseToMenuBar = false, bool MinimizeToMenuBar = false, bool KeepResourceTrends = true, bool NetworkProbesEnabled = false, string[]? NetworkProbeTargets = null, NamedChartPalette[]? CustomPalettes = null, bool HardwareSensorsEnabled = false, bool Fahrenheit = false, string? GpuId = null, string? CpuFanId = null, Dictionary<string, string>? GpuFanChannels = null)
{
    public static SettingsValues From(MacPreferences preferences) => new(preferences.Theme, preferences.Palette,
        preferences.AlwaysOnTop, preferences.KeepHistory, preferences.HistoryRange, preferences.NetworkId, preferences.Captures, preferences.GaugeStyle, preferences.PrimaryDiskId, preferences.SecondaryDiskId,
        preferences.Language, preferences.StartupView, preferences.ShowShortcut, preferences.RetentionSeconds, preferences.GaugePeakWindowSeconds, PerAppTrafficEnabled: preferences.PerAppTrafficEnabled, MenuBarEnabled: preferences.MenuBarEnabled, CloseToMenuBar: preferences.CloseToMenuBar, MinimizeToMenuBar: preferences.MinimizeToMenuBar, KeepResourceTrends: preferences.KeepResourceTrends, NetworkProbesEnabled: preferences.NetworkProbesEnabled, NetworkProbeTargets: preferences.NetworkProbeTargets, CustomPalettes: preferences.CustomPalettes, HardwareSensorsEnabled: preferences.HardwareSensorsEnabled, Fahrenheit: preferences.Fahrenheit, GpuId: preferences.GpuId, CpuFanId: preferences.CpuFanId, GpuFanChannels: MacPreferences.FanChannels(preferences.GpuFanChannels));
    public MacPreferences ApplyTo(MacPreferences current, string? bootId)
    {
        if (!HardwareSensorsEnabled && current.ChartMode == ResourceChartMode.Temperatures)
            current = current.SelectChart(current.LastStandardChartMode);
        return ((ResetChartPreferences ? current.ResetCharts() : current) with
        {
            HardwareSensorsEnabled = HardwareSensorsEnabled, Fahrenheit = Fahrenheit,
            GpuId = GpuId, CpuFanId = CpuFanId, GpuFanChannels = GpuFanChannels ?? current.GpuFanChannels,
            Theme = Theme, Palette = Palette, CustomPalettes = CustomPalettes ?? current.CustomPalettes, GaugeStyle = GaugeStyle, AlwaysOnTop = AlwaysOnTop, KeepHistory = KeepHistory, KeepResourceTrends = KeepResourceTrends, NetworkProbesEnabled = NetworkProbesEnabled, NetworkProbeTargets = NetworkProbeTargets ?? [],
            RetentionSeconds = RetentionSeconds, GaugePeakWindowSeconds = GaugePeakWindowSeconds, NetworkId = NetworkId, Captures = Captures, PrimaryDiskId = PrimaryDiskId, SecondaryDiskId = SecondaryDiskId,
            Language = Language, StartupView = StartupView, ShowShortcut = ShowShortcut, PerAppTrafficEnabled = PerAppTrafficEnabled, MenuBarEnabled = MenuBarEnabled, CloseToMenuBar = CloseToMenuBar, MinimizeToMenuBar = MinimizeToMenuBar
        }).Normalized(bootId);
    }
}

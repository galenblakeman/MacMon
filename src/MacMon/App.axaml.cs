using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Styling;
using Avalonia.Media;
using Avalonia.Themes.Fluent;

namespace MacMon;

public sealed partial class App : Application
{
    private string _palette = "Classic";
    private CustomChartPalette? _customPalette;
    private string _theme = "Dark";
    private void OnNativeAbout(object? sender, EventArgs args)
    { if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime { MainWindow: MainWindow main }) main.ExecuteDesktopMenu(DesktopMenuAction.Info, true); }
    private void OnNativeSettings(object? sender, EventArgs args) => RunNativeAction(DesktopMenuAction.Settings);
    private void RunNativeAction(DesktopMenuAction action)
    { if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime { MainWindow: MainWindow main }) main.ExecuteDesktopMenu(action, false); }
    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
        if (NativeMenu.GetMenu(this) is { } menu)
        {
            menu.NeedsUpdate += (_, _) => LocalizeNativeSystemMenu(menu);
            // AppKit rewrites Preferences to Settings after launch without changing
            // NativeMenuItem.Header. Restore the actual native title before display.
            menu.Opening += (_, _) => MacDesktopIntegration.RefreshPreferencesMenuTitle(UiText.Get("Preferences…"));
        }
        ActualThemeVariantChanged += (_, _) => RefreshPalette();
        ApplyAppearance("Dark", "Classic");
    }
    private static readonly IReadOnlyDictionary<string, string> NativeSystemMenuKeys = new Dictionary<string, string>
    {
        ["Settings"] = "Preferences…", ["Settings..."] = "Preferences…", ["Settings…"] = "Preferences…",
        ["Services"] = "Services", ["Hide MacMon"] = "Hide MacMon", ["Hide Others"] = "Hide Others",
        ["Show All"] = "Show All", ["Quit"] = "Quit MacMon"
    };
    internal static void LocalizeNativeSystemMenu(NativeMenu menu)
    {
        // Avalonia appends these standard commands after loading App.axaml. Keep their native actions.
        foreach (var item in menu.Items.OfType<NativeMenuItem>())
            if (item.Header is { } header && NativeSystemMenuKeys.TryGetValue(header, out var key))
                item.Bind(NativeMenuItem.HeaderProperty, UiText.Bind(key));
    }
    public void ApplyAppearance(string theme, string palette, string gaugeStyle = "Bowl", IReadOnlyList<NamedChartPalette>? customPalettes = null)
    {
        _theme = Appearance.NormalizeTheme(theme);
        _palette = Appearance.NormalizePalette(palette, customPalettes);
        _customPalette = NamedChartPalette.Find(customPalettes, _palette)?.Colors.Normalize();
        Resources["ResourceGaugeStyle"] = ResourceGauge.NormalizeStyle(gaugeStyle);
        RequestedThemeVariant = Appearance.Variant(theme);
        RefreshPalette();
    }
    private void RefreshPalette()
    {
        var dark = ActualThemeVariant != ThemeVariant.Light;
        Appearance.SetThemeResources(Resources, _theme, dark);
        Appearance.SetPaletteResources(Resources, _palette, dark, _theme, _customPalette);
        if (Styles.OfType<FluentTheme>().FirstOrDefault() is { } fluent)
        {
            // Standard controls (tab underline, checkbox, focus ring) share the theme accent.
            var accent = ((ISolidColorBrush)Resources["MacAccentBrush"]!).Color;
            foreach (var variant in new[] { ThemeVariant.Light, ThemeVariant.Dark })
            {
                if (!fluent.Palettes.TryGetValue(variant, out var palette))
                    fluent.Palettes[variant] = palette = new ColorPaletteResources();
                palette.Accent = accent;
            }
        }
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop) InitializeDesktopLifetime(desktop);
        base.OnFrameworkInitializationCompleted();
    }

    private void InitializeDesktopLifetime(IClassicDesktopStyleApplicationLifetime desktop)
    {
        desktop.MainWindow = new MainWindow();
        var stoppingPerformanceTest = false;
        desktop.ShutdownRequested += async (_, args) =>
        {
            if (desktop.MainWindow is not MainWindow { HasRunningPerformanceTest: true } main) return;
            args.Cancel = true;
            if (stoppingPerformanceTest) return;
            stoppingPerformanceTest = true;
            try { await main.StopPerformanceTestsForShutdown(); }
            finally { stoppingPerformanceTest = false; }
            desktop.TryShutdown();
        };
        AttachReopen(desktop);
        AttachWindowStartup(desktop);
    }

    private void AttachReopen(IClassicDesktopStyleApplicationLifetime desktop)
    {
        if (TryGetFeature(typeof(IActivatableLifetime)) is IActivatableLifetime activation)
            activation.Activated += (_, args) => RevealOnReopen(desktop, args);
    }

    private static void RevealOnReopen(IClassicDesktopStyleApplicationLifetime desktop, ActivatedEventArgs args)
    {
        if (args.Kind == ActivationKind.Reopen && desktop.MainWindow is MainWindow main) main.RevealFromDesktop();
    }

    private static void AttachWindowStartup(IClassicDesktopStyleApplicationLifetime desktop)
    {
        var firstOpen = true;
        desktop.MainWindow!.Opened += (_, _) =>
        {
            if (!firstOpen) return;
            firstOpen = false;
            StartWindow(desktop.MainWindow!);
        };
    }

    private static void StartWindow(Window window)
    {
        if (DiagnosticSession.Active) DiagnosticSession.Attach((MainWindow)window);
        else MacUpdater.Start(window);
    }
}

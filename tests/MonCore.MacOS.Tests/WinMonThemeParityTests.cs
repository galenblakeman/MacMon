using System.Reflection;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.NUnit;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.Threading;
using MacMon;
using NUnit.Framework;

namespace MonCore.MacOS.Tests;

public sealed class WinMonThemeParityTests
{
    // Expected outputs were evaluated by WinMon 5.8.3's unmodified contrast methods,
    // independently of MacMon. The fixture records the upstream commit and source hashes.
    private static JsonDocument Reference()
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(
            "MonCore.MacOS.Tests.Fixtures.winmon-theme-colors.json")!;
        return JsonDocument.Parse(stream);
    }

    [Test]
    public void EveryThemeAndPaletteMatchesWinMonIncludingCustomAndTemperatureColors()
    {
        using var reference = Reference();
        var themes = reference.RootElement.GetProperty("Themes");
        Assert.That(themes.EnumerateObject().Select(t => t.Name),
            Is.EquivalentTo(Appearance.Themes.Where(t => t != "System")));
        foreach (var theme in themes.EnumerateObject())
        {
            var resources = new ResourceDictionary();
            var dark = Appearance.Variant(theme.Name) == ThemeVariant.Dark;
            Appearance.SetThemeResources(resources, theme.Name, dark);
            Appearance.SetPaletteResources(resources, "Classic", dark, theme.Name);
            foreach (var expected in theme.Value.EnumerateObject())
                Assert.That(((ISolidColorBrush)resources[expected.Name]!).Color,
                    Is.EqualTo(Color.Parse(expected.Value.GetString()!)), theme.Name + "/" + expected.Name);
        }
        foreach (var row in reference.RootElement.GetProperty("Cases").EnumerateArray())
        {
            var theme = row.GetProperty("Theme").GetString()!;
            var palette = row.GetProperty("Palette").GetString()!;
            var dark = Appearance.Variant(theme) == ThemeVariant.Dark;
            var custom = palette == "Custom"
                ? new CustomChartPalette("#FFFFFF", "#000000", "#818181", "#FFF100", "#0000FF", "#FF00FF", "#777777") : null;
            // MacMon's public order places network before disk.
            int[] order = [0, 1, 3, 2, 4, 5];
            foreach (var text in new[] { false, true })
            {
                var expected = row.GetProperty(text ? "Readouts" : "Strokes").EnumerateArray()
                    .Select(v => Color.Parse(v.GetString()!)).ToArray();
                Assert.That(Appearance.Colors(palette, dark, text, theme, custom).All,
                    Is.EqualTo(order.Select(i => expected[i])), theme + "/" + palette + "/" + text);
            }
            var resources = new ResourceDictionary();
            Appearance.SetPaletteResources(resources, palette, dark, theme, custom);
            Assert.That(((ISolidColorBrush)resources["TemperatureStroke"]!).Color,
                Is.EqualTo(Color.Parse(row.GetProperty("Temperature").GetString()!)), theme + "/" + palette);
            Assert.That(((ISolidColorBrush)resources["MacAccentBrush"]!).Color,
                Is.EqualTo(Color.Parse(row.GetProperty("Accent").GetString()!)), theme + "/" + palette);
        }
        Assert.That(reference.RootElement.GetProperty("Cases").GetArrayLength(),
            Is.EqualTo((Appearance.Themes.Count - 1) * (Appearance.Palettes.Count + 1)));
    }

    [AvaloniaTest]
    public void FullAndCompactGaugesUseReadoutColorsAcrossEveryTheme()
    {
        var app = (App)Application.Current!;
        var main = new MainWindow();
        var shell = main.Content; main.Content = null;
        var window = new Window { Width = 1100, Height = 850, Content = shell };
        main.FindControl<Grid>("MainLayout")!.IsVisible = true;
        main.FindControl<CompactView>("CompactPanel")!.IsVisible = false;
        main.FindControl<CpuChart>("Chart")!.Update(ResourceChartTests.Samples());
        foreach (var metric in new[] { "Cpu", "Memory", "Storage", "SecondDisk", "Network", "Gpu" })
            main.FindControl<ResourceGauge>(metric + "Gauge")!.Update(new(50, 75, 100, "50%", "0–100%"), "Sample reading");
        var output = Environment.GetEnvironmentVariable("MACMON_RENDER_OUTPUT");
        if (output is not null) Directory.CreateDirectory(output);
        try
        {
            window.Show();
            foreach (var theme in Appearance.Themes.Where(t => t != "System"))
            {
                app.ApplyAppearance(theme, Appearance.DefaultPalette(theme));
                Dispatcher.UIThread.RunJobs();
                foreach (var metric in new[] { "Cpu", "Memory", "Storage", "SecondDisk", "Network", "Gpu" })
                {
                    var expected = ((ISolidColorBrush)app.Resources[metric + "Text"]!).Color;
                    Assert.That(((ISolidColorBrush)main.FindControl<ResourceGauge>(metric + "Gauge")!.Fill).Color,
                        Is.EqualTo(expected), theme + "/full/" + metric);
                    Assert.That(((ISolidColorBrush)main.FindControl<CompactView>("CompactPanel")!
                        .FindControl<ResourceGauge>(metric)!.Fill).Color, Is.EqualTo(expected), theme + "/compact/" + metric);
                }
                if (output is not null)
                {
                    using var frame = window.CaptureRenderedFrame();
                    Assert.That(frame, Is.Not.Null);
                    frame!.Save(Path.Combine(output, $"theme-parity-{theme}.png"), PngBitmapEncoderOptions.Default);
                }
            }
        }
        finally { window.Close(); app.ApplyAppearance("Dark", "Classic"); }
    }
    [AvaloniaTest]
    public void PreferencesGaugesUseTheSelectedThemesReadoutTrackAndMarkerColors()
    {
        var window = new SettingsWindow(new(), [], SettingsSection.Appearance, true, _ => Task.FromResult<string?>(null));
        try
        {
            window.Show();
            window.FindControl<TabControl>("AppearanceTabs")!.SelectedIndex = 1;
            foreach (var theme in Appearance.Themes)
            {
                window.FindControl<ComboBox>("ThemeChoice")!.SelectedItem = theme;
                Dispatcher.UIThread.RunJobs();
                var resources = window.FindControl<ThemeVariantScope>("PreviewScope")!.Resources;
                foreach (var metric in new[] { "Cpu", "Memory", "Storage", "SecondDisk", "Network", "Gpu" })
                {
                    var gauge = window.FindControl<ResourceGauge>("Preview" + metric)!;
                    Assert.That(gauge.Fill, Is.EqualTo(resources[metric + "Text"]), theme + "/" + metric);
                    Assert.That(gauge.Track, Is.EqualTo(resources["MacHeaderSurfaceBrush"]), theme + "/track");
                    Assert.That(gauge.Outline, Is.EqualTo(resources["MacGaugeTrackBrush"]), theme + "/outline");
                    Assert.That(gauge.Marker, Is.EqualTo(resources["MacMarkerBrush"]), theme + "/marker");
                }
            }
        }
        finally { window.Close(); }
    }

}

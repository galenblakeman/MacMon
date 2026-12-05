using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.NUnit;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using SkiaSharp;
using Avalonia.Threading;
using Avalonia.VisualTree;
using MacMon;
using MonCore.MacOS;
using NUnit.Framework;

namespace MonCore.MacOS.Tests;

public sealed class ChromeLayoutTests
{
    [AvaloniaTest]
    public void HeadersCoverTheWindowAndCollapsedBarsKeepOnlyTheIdentityRow()
    {
        var main = new MainWindow();
        main.FindControl<Grid>("MainLayout")!.IsVisible = true;
        main.FindControl<CompactView>("CompactPanel")!.IsVisible = false;
        var shell = (Control)main.Content!; main.Content = null;
        var window = new Window { Width = 1000, Height = 900, Content = shell };
        var output = Environment.GetEnvironmentVariable("MACMON_RENDER_OUTPUT");
        void SaveBar(int tab, int width, string state)
        {
            if (output is null) return;
            Directory.CreateDirectory(output);
            using var frame = window.CaptureRenderedFrame();
            frame!.Save(Path.Combine(output, $"bar-{tab}-{width}-{state}.png"), PngBitmapEncoderOptions.Default);
        }
        try
        {
            window.Show();
            foreach (var width in new[] { 800, 1200 })
            foreach (var tab in new[] { 0, 1, 2, 3 })
            {
                window.Width = width;
                main.FindControl<TabControl>("DataTabs")!.SelectedIndex = tab;
                Dispatcher.UIThread.RunJobs();
                var toggle = shell.GetVisualDescendants().OfType<ToggleButton>().Single(t =>
                    t.Name == new[] { "ShowProcessActions", "ShowJobActions", "ShowConnectionActions", "ShowUsageActions" }[tab]);
                var details = shell.GetVisualDescendants().OfType<TextBlock>().Single(t =>
                    t.Name == new[] { "SelectionLabel", "JobScope", "ConnectionSelectionPath", "UsageSelection" }[tab]);
                main.FindControl<Border>("ProcessSelectionStatus")!.IsVisible = true;
                main.FindControl<TextBlock>("ProcessSelectionStatusText")!.Text = "Live";
                toggle.IsChecked = false;
                // Exercise a retained multi-line identity and selected icon while collapsed.
                details.Text = "PID 42\n/Applications/Example.app/Contents/MacOS/Example";
                if (tab is 0 or 3) main.FindControl<Image>(tab == 0 ? "SelectionIcon" : "UsageSelectionIcon")!.IsVisible = true;
                Dispatcher.UIThread.RunJobs();
                foreach (var header in shell.GetVisualDescendants().OfType<Border>().Where(b => b.IsEffectivelyVisible && b.Classes.Contains("sectionHeader")))
                {
                    var left = header.TranslatePoint(default, window)!.Value.X;
                    Assert.That(left, Is.EqualTo(0).Within(1), $"tab {tab}, width {width}");
                    Assert.That(left + header.Bounds.Width, Is.EqualTo(width).Within(1));
                }
                var bar = shell.GetVisualDescendants().OfType<Border>().Single(b => b.IsEffectivelyVisible && b.Classes.Contains("actionBar"));
                Assert.That(details.IsEffectivelyVisible, Is.False);
                Assert.That(bar.Bounds.Height, Is.EqualTo(26).Within(1), $"tab {tab}, width {width}");
                SaveBar(tab, width, "collapsed");
                toggle.IsChecked = true; Dispatcher.UIThread.RunJobs();
                Assert.That(details.IsEffectivelyVisible, Is.True);
                var barLayout = bar.GetVisualDescendants().OfType<ActionBarLayout>().Single();
                if (Grid.GetRow(barLayout.Children[1]) == 0)
                    Assert.That(bar.Bounds.Height, Is.EqualTo(54).Within(1), $"tab {tab}, width {width}");
                else
                    Assert.That(bar.Bounds.Height, Is.InRange(54d, 90d), "Wrapped actions remain accessible at narrow widths.");
                SaveBar(tab, width, "expanded");
                var tabBackground = main.FindControl<Border>("TabBarBackground")!;
                var sectionHeaders = shell.GetVisualDescendants().OfType<Border>().Where(b => b.IsEffectivelyVisible && b.Classes.Contains("sectionHeader")).ToArray();
                Assert.That(tabBackground.Background, Is.EqualTo(sectionHeaders[0].Background), "Tabs share the table toolbar surface");
                if (tab == 3)
                {
                    var actions = main.FindControl<WrapPanel>("UsageActionsPanel")!;
                    var layout = (ActionBarLayout)actions.Parent!;
                    Assert.That(actions.Bounds.Right, Is.EqualTo(layout.Bounds.Width).Within(1));
                    foreach (var line in actions.Children.OfType<Button>().GroupBy(b => b.Bounds.Y))
                        Assert.That(line.Max(b => b.Bounds.Right + b.Margin.Right), Is.EqualTo(actions.Bounds.Width).Within(1), "Every Usage action row ends at the right edge");
                }
                // Connections owns a clipped toolbar; keep the existing shell-edge paint checks on the other tabs.
                if (tab == 2) continue;
                Border[] headers = [.. sectionHeaders, tabBackground, main.FindControl<Border>("ChartFooter")!];
                foreach (var header in headers) header.Background = Brushes.Magenta;
                Dispatcher.UIThread.RunJobs();
                AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                using var frame = window.CaptureRenderedFrame();
                using var stream = new MemoryStream(); frame!.Save(stream, PngBitmapEncoderOptions.Default); stream.Position = 0;
                using var pixels = SKBitmap.Decode(stream);
                foreach (var header in headers)
                {
                    var y = (int)header.TranslatePoint(new Point(0, header.Bounds.Height / 2), window)!.Value.Y;
                    Assert.That(pixels.GetPixel(1, y), Is.EqualTo(new SKColor(255, 0, 255)), $"Left edge: tab {tab}, header y {y}");
                    Assert.That(pixels.GetPixel(width - 2, y), Is.EqualTo(new SKColor(255, 0, 255)), $"Right edge: tab {tab}, header y {y}");
                }
            }
        }
        finally { window.Close(); }
    }

    [AvaloniaTest]
    public void SettingsDropdownsFitThePanelWhenResizedAndLocalized()
    {
        var window = new SettingsWindow(new MacPreferences(), [new("", "Automatic")], 0, true,
            _ => Task.FromResult<string?>(null));
        try
        {
            window.Show();
            foreach (var language in LocalizationTests.SupportedLanguages)
            foreach (var width in new[] { 800, 1100 })
            foreach (var section in new[] { SettingsSection.General, SettingsSection.Appearance, SettingsSection.Devices, SettingsSection.History })
            {
                UiText.Apply(language); window.Width = width;
                window.FindControl<ListBox>("Sections")!.SelectedIndex = section;
                Dispatcher.UIThread.RunJobs();
                var panel = window.FindControl<Grid>("SettingsPanel")!;
                var inputs = panel.GetVisualDescendants().OfType<ComboBox>().Where(c => c.IsEffectivelyVisible).ToArray();
                Assert.That(inputs, Is.Not.Empty);
                foreach (var input in inputs)
                {
                    Assert.That(input.Bounds.Width, Is.GreaterThan(70), input.Name);
                    Assert.That(input.Bounds.Width, Is.LessThanOrEqualTo(input.Name == "PaletteChoice" ? panel.Bounds.Width - 162 + 1 : panel.Bounds.Width / 2 + 1), input.Name);
                    var right = input.TranslatePoint(new Point(input.Bounds.Width, 0), panel)!.Value.X;
                    Assert.That(right, Is.LessThanOrEqualTo(panel.Bounds.Width + 1));
                }
            }
        }
        finally { window.Close(); UiText.Apply("en"); }
    }
}

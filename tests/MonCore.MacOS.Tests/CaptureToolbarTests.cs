using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.NUnit;
using Avalonia.Headless;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using MacMon;
using MonCore.Monitoring;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.VisualTree;
using NUnit.Framework;

namespace MonCore.MacOS.Tests;

public sealed class CaptureToolbarTests
{
    [AvaloniaTest]
    public void MenuListsNewestCapturesDirectlyAndKeepsFolderAndSettingsActionsAvailable()
    {
        var now = DateTimeOffset.Now;
        var old = new MacCaptureRecord(Guid.NewGuid(), new SampleKey(1, now.AddMinutes(-2)), CaptureMetric.Cpu, "CPU · peak 90.0 %", "old.txt");
        var recent = new MacCaptureRecord(Guid.NewGuid(), new SampleKey(2, now.AddMinutes(-1)), CaptureMetric.Network, "Network · peak 1.0 MB/s", "recent.txt")
            { PeakValue = 8, FiredAt = now.AddSeconds(-30) };
        var button = new Button { Content = "Auto captures" };
        var window = new Window { Width = 600, Height = 400, Content = button };
        try
        {
            window.Show();
            foreach (var language in LocalizationTests.SupportedLanguages)
            {
                UiText.Apply(language);
                MacCaptureRecord? selected = null; var folders = 0; var settings = 0;
                var options = MacCaptureOptions.Default with { Enabled = true };
                var menu = CaptureToolbar.CreateMenu(options, [old, recent], now, capture => selected = capture,
                    () => { folders++; return Task.CompletedTask; }, () => { settings++; return Task.CompletedTask; }, _ => Brushes.Red);
                Assert.That(menu.Items.Count, Is.EqualTo(6));
                var watching = (MenuItem)menu.Items[0]!;
                Assert.That(watching.IsEnabled, Is.False);
                Assert.That(watching.Header, Is.EqualTo(UiText.Format("Watching: {0}", string.Join(", ", options.Rules.Where(rule => rule.Enabled).Select(rule => MacCaptureReports.MetricLabel(rule.Metric))))));
                var latest = (MenuItem)menu.Items[1]!;
                var header = (StackPanel)latest.Header!;
                Assert.That(((TextBlock)header.Children[0]).Text, Is.EqualTo(MacCaptureReports.MetricLabel(CaptureMetric.Network)));
                Assert.That(((TextBlock)header.Children[1]).Text, Does.Contain("0:00:30"));
                Assert.That(((Avalonia.Controls.Shapes.Path)latest.Icon!).Fill, Is.EqualTo(Brushes.Red));
                latest.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                Assert.That(selected, Is.SameAs(recent));
                ((MenuItem)menu.Items[2]!).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                Assert.That(selected, Is.SameAs(old));
                ((MenuItem)menu.Items[4]!).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                ((MenuItem)menu.Items[5]!).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                Assert.That(folders, Is.EqualTo(1)); Assert.That(settings, Is.EqualTo(1));
                button.ContextMenu = menu; menu.Open(button); Dispatcher.UIThread.RunJobs();
                if (language == "en" && Environment.GetEnvironmentVariable("MACMON_RENDER_OUTPUT") is { } output)
                {
                    Directory.CreateDirectory(output);
                    using var frame = TopLevel.GetTopLevel(menu)!.CaptureRenderedFrame();
                    frame!.Save(Path.Combine(output, "auto-captures-menu.png"), PngBitmapEncoderOptions.Default);
                }
                menu.Close();
                var empty = CaptureToolbar.CreateMenu(MacCaptureOptions.Default, [], now, _ => Assert.Fail("Empty menu has no capture action"),
                    () => Task.CompletedTask, () => Task.CompletedTask, _ => Brushes.Red);
                Assert.That(empty.Items.Count, Is.EqualTo(5));
                Assert.That(((MenuItem)empty.Items[0]!).Header, Is.EqualTo(UiText.Format("Watching: {0}", UiText.Get("off"))));
                Assert.That(((MenuItem)empty.Items[1]!).Header, Is.EqualTo(UiText.Get("No captures in history yet")));
            }
        }
        finally { window.Close(); UiText.Apply("en"); }
    }

    [AvaloniaTest]
    public void CountsStatusAndChartHeaderPlacementRemainReadableInEveryLanguage()
    {
        var main = new MainWindow();
        main.FindControl<Grid>("MainLayout")!.IsVisible = true;
        main.FindControl<CompactView>("CompactPanel")!.IsVisible = false;
        var shell = main.Content; main.Content = null;
        var window = new Window { Width = 800, Height = 760, Content = shell };
        try
        {
            window.Show();
            var auto = main.FindControl<Button>("AutomaticCaptures")!;
            var choice = main.FindControl<ComboBox>("ChartModeBox")!;
            var live = main.FindControl<Button>("ChartViewButton")!;
            foreach (var language in LocalizationTests.SupportedLanguages)
            foreach (var width in new[] { 800, 1000 })
            foreach (var enabled in new[] { false, true })
            foreach (var count in new[] { 0, 2, 200 })
            {
                UiText.Apply(language); window.Width = width;
                live.Content = UiText.Get(enabled ? "Return to Live" : "Pause");
                var time = main.FindControl<TextBlock>("ChartPauseTime")!;
                time.IsVisible = enabled; time.Text = "12:34:56";
                main.FindControl<TextBlock>("ChartViewStatus")!.Text = UiText.Get(enabled ? "Collection continues" : "Live");
                CaptureToolbar.Update(auto, enabled, count); Dispatcher.UIThread.RunJobs();
                var shortLabel = UiText.Get("Auto captures");
                Assert.That(auto.Content, Is.EqualTo(shortLabel));
                var description = AutomationProperties.GetName(auto);
                Assert.That(description, Is.EqualTo(ToolTip.GetTip(auto)));
                Assert.That(description, Is.EqualTo(count == 0 ? UiText.Get("No automatic captures") : UiText.Format("Automatic captures: {0}", count)));
                Assert.That(auto.IsVisible, Is.EqualTo(enabled || count > 0));
                // Layout assertions exercise the toolbar with its capture control present.
                auto.IsVisible = true; Dispatcher.UIThread.RunJobs();
                var autoLeft = auto.TranslatePoint(default, window)!.Value;
                Assert.That(choice.Width, Is.EqualTo(150));
                var footer = main.FindControl<Border>("ChartFooter")!;
                var chart = main.FindControl<CpuChart>("Chart")!;
                var range = main.FindControl<RadioButton>("Range2")!;
                Assert.That(footer.TranslatePoint(default, window)!.Value.Y,
                    Is.GreaterThanOrEqualTo(chart.TranslatePoint(new(0, chart.Bounds.Height), window)!.Value.Y - 1));
                Assert.That(live.TranslatePoint(new(live.Bounds.Width, 0), window)!.Value.X,
                    Is.LessThan(range.TranslatePoint(default, window)!.Value.X));
                var history = main.FindControl<Button>("OpenHistory")!;
                var collapse = main.FindControl<Button>("ToggleChartPanel")!;
                Assert.That(auto.Parent, Is.SameAs(history.Parent));
                Assert.That(auto.Parent, Is.SameAs(main.FindControl<Grid>("ChartHeader")));
                Assert.That(auto.TranslatePoint(new(0, auto.Bounds.Height / 2), window)!.Value.Y,
                    Is.EqualTo(history.TranslatePoint(new(0, history.Bounds.Height / 2), window)!.Value.Y).Within(1));
                Assert.That(history.TranslatePoint(new(history.Bounds.Width, 0), window)!.Value.X, Is.LessThan(autoLeft.X));
                Assert.That(autoLeft.X + auto.Bounds.Width, Is.LessThan(collapse.TranslatePoint(default, window)!.Value.X));
                Assert.That(main.FindControl<Button>("ToggleChartControls")!.TranslatePoint(
                    new(main.FindControl<Button>("ToggleChartControls")!.Bounds.Width, 0), window)!.Value.X,
                    Is.LessThan(history.TranslatePoint(default, window)!.Value.X));
                var historyBorder = history.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "ButtonBody");
                Assert.That(historyBorder.BorderThickness, Is.EqualTo(new Thickness(1)));
                Assert.That(((ISolidColorBrush)historyBorder.BorderBrush!).Color.A, Is.GreaterThan(0));
                Assert.That(autoLeft.X, Is.GreaterThanOrEqualTo(0));
                Assert.That(autoLeft.X + auto.Bounds.Width, Is.LessThanOrEqualTo(window.Bounds.Width));
                var config = main.FindControl<Button>("ToggleChartControls")!;
                Assert.That(choice.TranslatePoint(new(0, choice.Bounds.Height / 2), window)!.Value.Y,
                    Is.EqualTo(config.TranslatePoint(new(0, config.Bounds.Height / 2), window)!.Value.Y).Within(1),
                    "Chart layout and configuration controls share a vertical center");
                Assert.That(config.Bounds.Width, Is.GreaterThanOrEqualTo(32));
                Assert.That(config.Bounds.Height, Is.GreaterThanOrEqualTo(32));
                if (Environment.GetEnvironmentVariable("MACMON_RENDER_OUTPUT") is { } output &&
                    width == 800 && count == 200 && language is "en" or "de" or "ja")
                {
                    Directory.CreateDirectory(output);
                    main.FindControl<CpuChart>("Chart")!.Update(ResourceChartTests.Samples());
                    ButtonIcon.SetKind(live, enabled ? "Start" : "Pause");
                    live.IsEnabled = true; live.Content = UiText.Get(enabled ? "Return to Live" : "Pause");
                    time.IsVisible = enabled; time.Text = "12:34:56";
                    main.FindControl<TextBlock>("ChartViewStatus")!.Text = UiText.Get(enabled ? "Collection continues" : "Live");
                    Dispatcher.UIThread.RunJobs();
                    using var frame = window.CaptureRenderedFrame();
                    frame!.Save(Path.Combine(output, $"chart-footer-{language}-{enabled}.png"), PngBitmapEncoderOptions.Default);
                }
            }
        }
        finally { window.Close(); UiText.Apply("en"); }
    }
}

using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.NUnit;
using Avalonia.Headless;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using MacMon;
using NUnit.Framework;

namespace MonCore.MacOS.Tests;

public sealed class CaptureToolbarTests
{
    [AvaloniaTest]
    public void CountsStatusAndToolbarPlacementRemainReadableInBothLanguages()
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
                var shortLabel = UiText.Get("Auto Capture");
                Assert.That(auto.Content, Is.EqualTo(count == 0 ? shortLabel : $"{shortLabel} {count}"));
                var description = AutomationProperties.GetName(auto);
                Assert.That(description, Is.EqualTo(ToolTip.GetTip(auto)));
                Assert.That(description, Does.Contain(count.ToString()));
                Assert.That(description, Does.StartWith(language switch
                {
                    "en" => enabled ? "Automatic captures enabled" : "Automatic captures disabled",
                    "es" => enabled ? "Capturas automáticas activadas" : "Capturas automáticas desactivadas",
                    "de" => enabled ? "Automatische Aufnahmen aktiviert" : "Automatische Aufnahmen deaktiviert",
                    "fr" => enabled ? "Captures automatiques activées" : "Captures automatiques désactivées",
                    "ja" => enabled ? "自動キャプチャは有効" : "自動キャプチャは無効",
                    "zh-Hans" => enabled ? "自动捕获已启用" : "自动捕获已禁用",
                    "ru" => enabled ? "Автоматические захваты включены" : "Автоматические захваты выключены",
                    "pt-BR" => enabled ? "Capturas automáticas ativadas" : "Capturas automáticas desativadas",
                    "pl" => enabled ? "Automatyczne przechwycenia włączone" : "Automatyczne przechwycenia wyłączone",
                    "ko" => enabled ? "자동 캡처 활성화" : "자동 캡처 비활성화",
                    _ => throw new InvalidOperationException("Add an expected localized capture status for " + language)
                }));
                var selectorRight = choice.TranslatePoint(new(choice.Bounds.Width, 0), window)!.Value;
                var autoLeft = auto.TranslatePoint(default, window)!.Value;
                Assert.That(choice.Width, Is.EqualTo(150));
                var footer = main.FindControl<Border>("ChartFooter")!;
                var chart = main.FindControl<CpuChart>("Chart")!;
                var range = main.FindControl<RadioButton>("Range2")!;
                Assert.That(footer.TranslatePoint(default, window)!.Value.Y,
                    Is.GreaterThanOrEqualTo(chart.TranslatePoint(new(0, chart.Bounds.Height), window)!.Value.Y - 1));
                Assert.That(live.TranslatePoint(new(live.Bounds.Width, 0), window)!.Value.X,
                    Is.LessThan(range.TranslatePoint(default, window)!.Value.X));
                Assert.That(selectorRight.X, Is.LessThanOrEqualTo(autoLeft.X));
                var history = main.FindControl<Button>("OpenHistory")!;
                Assert.That(history.TranslatePoint(new(history.Bounds.Width, 0), window)!.Value.X,
                    Is.LessThanOrEqualTo(autoLeft.X));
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

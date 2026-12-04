using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.NUnit;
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
            var live = main.FindControl<Button>("LiveMode")!;
            foreach (var language in LocalizationTests.SupportedLanguages)
            foreach (var width in new[] { 800, 1000 })
            foreach (var enabled in new[] { false, true })
            foreach (var count in new[] { 0, 2, 200 })
            {
                UiText.Apply(language); window.Width = width;
                CaptureToolbar.Update(auto, enabled, count); Dispatcher.UIThread.RunJobs();
                var shortLabel = language switch { "ja" => "自動", "ko" => "자동", "ru" => "Авто", "zh-Hans" => "自动", _ => "Auto" };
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
                var capture = main.FindControl<Button>("CaptureMode")!;
                var captureRight = capture.TranslatePoint(new(capture.Bounds.Width, 0), window)!.Value.X;
                Assert.That(autoLeft.X - captureRight, Is.EqualTo(8).Within(1));
                Assert.That((live.TranslatePoint(default, window)!.Value.X + captureRight) / 2, Is.EqualTo(width / 2.0).Within(1));
                Assert.That(selectorRight.X, Is.LessThanOrEqualTo(live.TranslatePoint(default, window)!.Value.X));
                Assert.That(auto.TranslatePoint(new(auto.Bounds.Width, 0), window)!.Value.X,
                    Is.LessThanOrEqualTo(main.FindControl<RadioButton>("Range2")!.TranslatePoint(default, window)!.Value.X));
            }
        }
        finally { window.Close(); UiText.Apply("en"); }
    }
}

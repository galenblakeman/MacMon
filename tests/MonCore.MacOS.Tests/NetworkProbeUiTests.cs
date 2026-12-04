using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.NUnit;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using MacMon;
using MonCore.MacOS;
using MonCore.Monitoring;
using NUnit.Framework;

namespace MonCore.MacOS.Tests;

public sealed class NetworkProbeUiTests
{
    [AvaloniaTest]
    public void SettingsRejectInvalidTargetsBeforeSavingAndValidTargetsRemainOptIn()
    {
        SettingsValues? saved = null;
        var window = new SettingsWindow(new(), [new("", "Automatic")], 2, true,
            value => { saved = value; return Task.FromResult<string?>(null); });
        window.Show(); Dispatcher.UIThread.RunJobs();
        try
        {
            window.FindControl<CheckBox>("NetworkProbesSetting")!.IsChecked = true;
            var text = window.FindControl<TextBox>("ProbeTargetsSetting")!;
            text.Text = "https://example.com";
            window.FindControl<Button>("SaveSettings")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.That(saved, Is.Null);
            Assert.That(window.FindControl<TextBlock>("SettingsStatus")!.Text, Does.Contain("one to three"));
            text.Text = "127.0.0.1, ::1";
            window.FindControl<Button>("SaveSettings")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.That(saved!.NetworkProbesEnabled, Is.True);
            Assert.That(saved.NetworkProbeTargets, Is.EqualTo(new[] { "127.0.0.1", "::1" }));
        }
        finally { window.Close(); }
    }

    [AvaloniaTest]
    public void ProbeSettingsAndFrozenInvestigationRenderAcrossLanguagesAndThemes()
    {
        var sample = new MonitorSample(DateTimeOffset.Now, 10, [], 0, MonotonicTimestamp: Stopwatch.GetTimestamp())
        { Resources = new() { NetworkProbe = new("127.0.0.1", NetworkProbeOutcome.Reply, 1), NetworkName = "Loopback", ReceiveBytesPerSecond = 1024, SendBytesPerSecond = 2048 } };
        var output = Environment.GetEnvironmentVariable("MACMON_RENDER_OUTPUT"); if (output is not null) Directory.CreateDirectory(output);
        void Render(Window window, string name)
        {
            if (output is null) return;
            using var bitmap = new RenderTargetBitmap(new PixelSize((int)window.Width, (int)window.Height)); bitmap.Render(window);
            bitmap.Save(Path.Combine(output, name + ".png"), PngBitmapEncoderOptions.Default);
        }
        try
        {
            foreach (var language in LocalizationTests.SupportedLanguages)
            foreach (var theme in new[] { "Light", "Dark" })
            {
                UiText.Apply(language); ((App)Application.Current!).ApplyAppearance(theme, "Classic");
                var settings = new SettingsWindow(new() { NetworkProbesEnabled = true, NetworkProbeTargets = ["127.0.0.1", "::1"] },
                    [new("", "Automatic")], 2, true, _ => Task.FromResult<string?>(null));
                settings.Show(); Dispatcher.UIThread.RunJobs();
                try
                {
                    var targets = settings.FindControl<TextBox>("ProbeTargetsSetting")!; settings.FindControl<TextBlock>("ProbeExplanation")!.BringIntoView(); Dispatcher.UIThread.RunJobs();
                    Assert.That(targets.Bounds.Width, Is.GreaterThan(200));
                    Render(settings, $"probe-settings-{language}-{theme}");
                }
                finally { settings.Close(); }
                var history = new HistoryWindow(IncidentWorkspace.Capture([sample], [], sample)) { Width = 800, Height = 640 };
                history.Show(); history.GetVisualDescendants().OfType<TabControl>().Single().SelectedIndex = 1; Dispatcher.UIThread.RunJobs();
                try
                {
                    Assert.That(history.FindControl<TextBox>("TrafficDetails")!.Text, Does.Contain("127.0.0.1"));
                    Render(history, $"probe-history-{language}-{theme}");
                }
                finally { history.Close(); }
            }
        }
        finally { UiText.Apply("en"); ((App)Application.Current!).ApplyAppearance("Dark", "Classic"); }
    }
}

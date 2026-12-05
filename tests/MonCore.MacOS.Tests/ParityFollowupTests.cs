using System.Diagnostics;
using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.NUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using MacMon;
using MonCore.MacOS;
using MonCore.Monitoring;
using NUnit.Framework;

namespace MonCore.MacOS.Tests;

public sealed class ParityFollowupTests
{
    private const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;
    [TestCase(false)] [TestCase(true)]
    public void DiskTemperatureRulesKeepUnitsAndResetAcrossDeviceAndSensorChanges(bool secondary)
    {
        var generation = Guid.NewGuid();
        MonitorSample Sample(int i, string device = "gpt:one", Guid? sensor = null) => new(DateTimeOffset.UnixEpoch.AddSeconds(i), 20, [], 0,
            MonotonicTimestamp: (i + 1L) * Stopwatch.Frequency)
        { Resources = new() { DiskName = "disk0", SecondaryDiskName = "disk1",
            DiskTemperature = new(sensor ?? generation, device, "composite", "NVMe SMART", 70), DiskTemperatureCelsius = 70,
            SecondaryDiskTemperature = new(sensor ?? generation, device, "composite", "NVMe SMART", 70), SecondaryDiskTemperatureCelsius = 70 } };
        var metric = secondary ? CaptureMetric.SecondaryDiskTemperature : CaptureMetric.PrimaryDiskTemperature;
        var options = new MacCaptureOptions(true, [new(metric, true, 60, 2)]).Normalized();
        Assert.That(options.Rules.Single(r => r.Metric == metric).Enabled, Is.True);
        var engine = new CaptureRules([new(metric, true, 60, 2)], TimeSpan.Zero, 8);
        engine.Observe(Sample(0));
        Assert.That(engine.Observe(Sample(1, "gpt:replacement")), Is.Empty);
        Assert.That(engine.Observe(Sample(2, "gpt:replacement", Guid.NewGuid())), Is.Empty);
        Assert.That(engine.Observe(Sample(3) with { IsGap = true }), Is.Empty);
        engine.Observe(Sample(4));
        var fired = engine.Observe(Sample(5)).Single();
        Assert.That(MacCaptureReports.AutomaticText(fired), Does.Contain("Unit: °C"));
        Assert.That(AutomaticIncidentRecorder.TimelineMetric(metric), Is.EqualTo(secondary ? CaptureMetric.SecondaryDisk : CaptureMetric.PrimaryDisk));
    }
    [Test]
    public void CustomShortcutValidationAndPhysicalLayoutRoundTrip()
    {
        var choice = CustomShortcut.FromKey(Key.K, KeyModifiers.Control | KeyModifiers.Alt | KeyModifiers.Shift)!;
        Assert.That(choice.Key, Is.EqualTo(40)); Assert.That(choice.Label, Is.EqualTo("⌃⌥⇧K"));
        Assert.That(new MacPreferences { ShowShortcut = choice.Id }.Normalized(null).ShowShortcut, Is.EqualTo(choice.Id));
        Assert.That(MacDesktopIntegration.ResolveShortcut(choice.Id), Is.EqualTo(choice));
        Assert.That(CustomShortcut.FromKey(Key.A, KeyModifiers.None), Is.Null);
        Assert.That(CustomShortcut.FromKey(Key.A, KeyModifiers.Shift), Is.Null);
        foreach (var invalid in new[] { "Custom:999:4096", "Custom:0:1", "Custom:0:512", "Custom:0:4294967295", "Custom:0:4096:!!!" })
            Assert.That(MacDesktopIntegration.NormalizeShortcut(invalid), Is.EqualTo("Off"));
        var french = CustomShortcut.FromEvent(new KeyEventArgs { Key = Key.A, PhysicalKey = PhysicalKey.Q, KeySymbol = "a", KeyModifiers = KeyModifiers.Control })!;
        Assert.That(french.Key, Is.EqualTo(12)); Assert.That(french.Label, Is.EqualTo("⌃A"));
        Assert.That(CustomShortcut.Parse(french.Id), Is.EqualTo(french));
        var controlCharacter = CustomShortcut.FromEvent(new KeyEventArgs { Key = Key.A, PhysicalKey = PhysicalKey.Q, KeySymbol = "\u0001", KeyModifiers = KeyModifiers.Control })!;
        Assert.That(controlCharacter.Label, Is.EqualTo("⌃A")); Assert.That(controlCharacter.Key, Is.EqualTo(12));
        Assert.That(new MacGpuChoice("long-path", "Apple GPU").ToString(), Is.EqualTo("Apple GPU"));
        Assert.That(new FanChannelChoice("F0Ac", "Fan 1").ToString(), Is.EqualTo("Fan 1"));
    }
    [AvaloniaTest]
    public void RecordingShortcutWaitsForSaveAndCancellationPreservesTheDraft()
    {
        var window = new SettingsWindow(new(), [], SettingsSection.General, true, _ => Task.FromResult<string?>(null));
        try
        {
            window.Show(); Dispatcher.UIThread.RunJobs();
            var record = window.FindControl<Button>("RecordShortcut")!;
            var choices = window.FindControl<ComboBox>("ShortcutChoice")!;
            record.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            record.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.K, PhysicalKey = PhysicalKey.K,
                KeyModifiers = KeyModifiers.Control | KeyModifiers.Alt });
            var selected = (ShortcutChoice)choices.SelectedItem!;
            Assert.That(selected.Label, Is.EqualTo("⌃⌥K"));
            record.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            record.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Escape });
            Assert.That(choices.SelectedItem, Is.EqualTo(selected));
            window.FindControl<Button>("DefaultShortcut")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.That(choices.SelectedItem, Is.EqualTo(MacDesktopIntegration.Shortcuts[1]));
        }
        finally { window.Close(); }
    }
    [AvaloniaTest]
    public void CollapsedWindowStaysUsableAndActionResultsRemainVisible()
    {
        var window = new MainWindow();
        foreach (var field in new[] { "_preferencesWritable", "_historyWritable" }) typeof(MainWindow).GetField(field, Private)!.SetValue(window, false);
        typeof(MainWindow).GetField("_preferences", Private)!.SetValue(window, new MacPreferences());
        void Collapse(bool chart, bool value) => typeof(MainWindow).GetMethod("SetPanelCollapsed", Private)!.Invoke(window, [chart, value]);
        try
        {
            window.Show(); Dispatcher.UIThread.RunJobs();
            Collapse(true, true); Collapse(false, true);
            Assert.That(window.MinHeight, Is.EqualTo(280 + window.FindControl<GaugeDetailsStrip>("FullGaugeDetails")!.DetailsHeight));
            window.Width = 800; window.Height = window.MinHeight; Dispatcher.UIThread.RunJobs();
            var toggle = window.FindControl<Button>("ToggleActivityPanel")!;
            Assert.That(toggle.TranslatePoint(default, window)!.Value.Y + toggle.Bounds.Height, Is.LessThanOrEqualTo(window.ClientSize.Height));
            typeof(MainWindow).GetField("_operationStatus", Private)!.SetValue(window, "macOS rejected the resume request.");
            typeof(MainWindow).GetMethod("Update", Private)!.Invoke(window, null); Dispatcher.UIThread.RunJobs();
            var status = window.FindControl<TextBlock>("StatusLabel")!;
            Assert.That(status.IsEffectivelyVisible, Is.True); Assert.That(status.Text, Does.Contain("resume"));
            var output = Environment.GetEnvironmentVariable("MACMON_RENDER_OUTPUT");
            if (output is not null) { Directory.CreateDirectory(output); using var frame = window.CaptureRenderedFrame(); frame!.Save(Path.Combine(output, "collapsed-action-result.png"), PngBitmapEncoderOptions.Default); }
            Collapse(true, false); Collapse(false, false);
            Assert.That(window.MinHeight, Is.GreaterThanOrEqualTo(760 + window.FindControl<GaugeDetailsStrip>("FullGaugeDetails")!.DetailsHeight));
            var row = new ProcessRow(new(12, 100, "Example", 0)) { SuspensionStatus = "Suspended" };
            Assert.That(row.ToString(), Does.Contain("Suspended"));
        }
        finally { window.Close(); }
        var preferences = new MacPreferences { Height = 300, ChartPanelCollapsed = true, ActivityPanelCollapsed = true }.Normalized(null);
        var state = new WindowViewState(preferences); state.ObserveSize(new(800, 300), true);
        Assert.That(state.ApplyTo(preferences).Normalized(null).Height, Is.EqualTo(300));
    }
}

using System.Diagnostics;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.NUnit;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using MacMon;
using MonCore.MacOS;
using MonCore.Monitoring;
using NUnit.Framework;

namespace MonCore.MacOS.Tests;

public sealed class RemainingParityTests
{
    private static readonly Guid SensorGeneration = Guid.NewGuid();
    private static MonitorSample Hot(int second, string disk = "disk0", Guid? generation = null) => new(
        DateTimeOffset.UnixEpoch.AddSeconds(second), 40, [], 0, MonotonicTimestamp: (second + 1L) * Stopwatch.Frequency)
    { Resources = new() { DiskName = disk, DiskResponseSeconds = .030,
        CpuTemperature = new(generation ?? SensorGeneration, "CPU", "CPU", "sensor", "CPU", 90, "fixture") } };

    [TestCase(CaptureMetric.CpuTemperature, 85, "°C")]
    [TestCase(CaptureMetric.PrimaryDiskLatency, 25, "ms")]
    public void NativeRulesFireWithCorrectUnitsAndRestartDurationAcrossGaps(CaptureMetric metric, double threshold, string unit)
    {
        var rule = new CaptureRuleSetting(metric, true, threshold, 2);
        var rules = new CaptureRules([rule], TimeSpan.Zero, 4);
        Assert.That(rules.Observe(Hot(0)), Is.Empty);
        Assert.That(rules.Observe(Hot(1) with { IsGap = true }), Is.Empty);
        Assert.That(rules.Observe(Hot(2)), Is.Empty);
        var fired = rules.Observe(Hot(3)).Single();
        var record = MacCaptureReports.Create(fired, Path.GetTempPath());
        Assert.That(record.Label, Does.Contain(unit));
        Assert.That(MacCaptureReports.AutomaticText(fired), Does.Contain("Unit: " + unit));
        Assert.That(AutomaticIncidentRecorder.TimelineMetric(metric), Is.EqualTo(metric == CaptureMetric.CpuTemperature ? CaptureMetric.Cpu : CaptureMetric.PrimaryDisk));
        var changed = new CaptureRules([rule], TimeSpan.Zero, 4);
        changed.Observe(Hot(0)); changed.Observe(Hot(1));
        var nextGeneration = Guid.NewGuid();
        Assert.That(changed.Observe(Hot(2, "replacement", nextGeneration)), Is.Empty, "Sources cannot share trigger duration");
    }

    [AvaloniaTest]
    public void RuleEditorRoundTripsAllNewThresholdsAndDoesNotChangeTheirStoredUnits()
    {
        var editor = new CaptureSettingsEditor();
        var rules = MacCaptureOptions.Default.Rules.Select(r => r.Metric switch {
            CaptureMetric.CpuTemperature => r with { Enabled = true, Threshold = 120 },
            CaptureMetric.PrimaryDiskLatency => r with { Enabled = true, Threshold = 5000 }, _ => r }).ToArray();
        editor.Load(new(true, rules));
        Assert.That(editor.FindControl<NumericUpDown>("CpuTemperatureThreshold")!.Maximum, Is.EqualTo(150));
        Assert.That(editor.FindControl<NumericUpDown>("DiskLatencyThreshold")!.Maximum, Is.EqualTo(60000));
        Assert.That(editor.Value.Rules.Single(r => r.Metric == CaptureMetric.CpuTemperature).Threshold, Is.EqualTo(120));
        Assert.That(editor.Value.Rules.Single(r => r.Metric == CaptureMetric.PrimaryDiskLatency).Threshold, Is.EqualTo(5000));
        Assert.That(MacCaptureOptions.SupportedMetrics, Does.Not.Contain(CaptureMetric.CpuPerformanceLimited));
        Assert.That(MacCaptureOptions.SupportedMetrics, Does.Contain(CaptureMetric.PrimaryDiskTemperature));
    }

    [AvaloniaTest]
    public void OffTrafficSortFallbackPreservesPreferenceAndHistoricalRates()
    {
        var view = new ConnectionsView();
        view.Restore(new() { ConnectionSort = 4, ConnectionTrafficLayoutVersion = 2 });
        var box = view.FindControl<ComboBox>("ConnectionSort")!;
        Assert.That(box.SelectedIndex, Is.Zero);
        Assert.That(view.SortIndex, Is.EqualTo(4), "Save the preferred sort, not the temporary fallback");
        view.TrafficMonitoringEnabled = true;
        Assert.That(box.SelectedIndex, Is.EqualTo(4));
        view.TrafficMonitoringEnabled = false;
        Assert.That(box.SelectedIndex, Is.Zero);
        var capture = TrafficIntegrationTests.Capture(1, 100);
        view.Update(capture, capture.Sample, true, [capture]);
        Assert.That(box.SelectedIndex, Is.EqualTo(4), "Recorded traffic remains sortable with live collection off");
        view.Update(null, null, false);
        Assert.That(box.SelectedIndex, Is.Zero);
        box.SelectedIndex = 2;
        view.TrafficMonitoringEnabled = true;
        Assert.That(view.SortIndex, Is.EqualTo(2), "A deliberate non-traffic choice replaces the old preference");
    }

    [AvaloniaTest]
    public void ConnectionTotalsIgnoreFiltersAndSelectedPeriodDoesNotReplaceSessionTotals()
    {
        var view = new ConnectionsView { TrafficMonitoringEnabled = true };
        view.Restore(new() { PerAppTrafficEnabled = true, ConnectionTrafficLayoutVersion = 2, ConnectionTrafficDisplay = 0, ConnectionLimit = 0 });
        var first = TrafficIntegrationTests.Capture(1, 100);
        var next = TrafficIntegrationTests.Capture(2, 300);
        string? summary = null; view.SummaryChanged += s => summary = s;
        view.Update(next, next.Sample, true, [first, next]);
        var before = summary;
        Assert.That(before, Does.Contain("History:"));
        var row = ((IEnumerable<ConnectionRow>)view.FindControl<ListBox>("ConnectionList")!.ItemsSource!).Single();
        view.FindControl<ListBox>("ConnectionList")!.SelectedItem = row;
        Assert.That(view.FindControl<TextBlock>("ConnectionSelectionPath")!.Text, Does.Contain("300.0 B"));
        view.FindControl<TextBox>("ConnectionSearch")!.Text = "no match"; Dispatcher.UIThread.RunJobs();
        Assert.That(summary, Is.EqualTo(before));
    }

    [Test]
    public void GpuSelectionKeepsMissingDevicesUnavailableAndCannotMisassignThermals()
    {
        MacGpuSnapshot[] devices = [new("one", "GPU one", 10, 100), new("two", "GPU two", 80, 200)];
        Assert.That(DarwinGpuReader.Select(devices, null).Id, Is.EqualTo("two"));
        Assert.That(DarwinGpuReader.Select(devices, "one").Percent, Is.EqualTo(10));
        var missing = DarwinGpuReader.Select(devices, "missing");
        Assert.That(missing.Id, Is.EqualTo("missing")); Assert.That(missing.Percent, Is.Null);
        Assert.That(missing.CanEstimatePower, Is.False);
        Assert.That(DarwinGpuReader.Select(devices, "one").CanUseSensorTemperature, Is.False);
        var snapshot = new MacSensorSnapshot(MacSensorStatus.Monitoring, Guid.NewGuid(), Stopwatch.GetTimestamp(), null,
            new("gpu", "GPU sensor", 50), 0, []);
        Assert.That(snapshot.Apply(new() { GpuId = "one" }, false).GpuThermals, Is.Empty);
        Assert.That(snapshot.Apply(new() { GpuId = "one" }, true).GpuThermals, Has.Count.EqualTo(1));
    }

    private static MacSensorSnapshot Fans() => new(MacSensorStatus.Monitoring, Guid.NewGuid(), Stopwatch.GetTimestamp(), null, null,
        2, [new("left", "Left fan", 1000), new("right", "Right fan", 2000)]);
    [AvaloniaTest]
    public void DeviceAndFanDraftsSaveWithoutLosingOtherGpuChannels()
    {
        SettingsValues? saved = null;
        var prefs = new MacPreferences { GpuId = "one", CpuFanId = "left", HardwareSensorsEnabled = true,
            GpuFanChannels = new() { ["one"] = "left", ["two"] = "right" } };
        var window = new SettingsWindow(prefs, [], SettingsSection.Sensors, true, v => { saved = v; return Task.FromResult<string?>(null); },
            sensors: Fans, gpus: [new("one", "First GPU"), new("two", "Second GPU")], activeGpuId: "one");
        try
        {
            window.Show(); Dispatcher.UIThread.RunJobs();
            var gpu = window.FindControl<ComboBox>("GpuChoice")!;
            var fan = window.FindControl<ComboBox>("GpuFanChoice")!;
            Assert.That(((FanChannelChoice)fan.SelectedItem!).Id, Is.EqualTo("left"));
            gpu.SelectedItem = gpu.Items.OfType<MacGpuChoice>().Single(g => g.Id == "two");
            Assert.That(((FanChannelChoice)fan.SelectedItem!).Id, Is.EqualTo("right"));
            window.FindControl<ComboBox>("CpuFanChoice")!.SelectedIndex = 0;
            window.FindControl<Button>("SaveSettings")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.That(saved?.GpuId, Is.EqualTo("two")); Assert.That(saved?.CpuFanId, Is.Null);
            var applied = saved!.ApplyTo(prefs, null);
            Assert.That(applied.GpuFanChannels, Has.Count.EqualTo(2));
            var restored = JsonSerializer.Deserialize<MacPreferences>(JsonSerializer.Serialize(applied))!.Normalized(null);
            Assert.That(restored.GpuFanChannels["two"], Is.EqualTo("right"));
        }
        finally { window.Close(); }
    }

    [Test]
    public void SelectedFanUsesExactChannelAndMissingChannelDoesNotFallbackToAnotherFan()
    {
        var fans = Fans();
        var sample = Hot(1) with { Resources = Hot(1).Resources with { HardwareFans = [
            new("Left fan", 1000, false) { SensorId = "left" }, new("Right fan", 2000, false) { SensorId = "right" }] } };
        var rows = GaugeDetailReadings.Create(sample, null, false, true, false, fans, cpuFanId: "left", gpuFanId: "right");
        Assert.That(rows[0].Value, Does.Contain("1,000"));
        Assert.That(rows[^3].Value, Does.Contain("2,000"));
        var missing = GaugeDetailReadings.Create(sample, null, false, true, false, fans, cpuFanId: "absent");
        Assert.That(missing[0].Value, Is.EqualTo("—"));
    }

    [AvaloniaTest]
    public void NewControlsAndShortDiskFocusRenderInBothAppearances()
    {
        var output = Environment.GetEnvironmentVariable("MACMON_RENDER_OUTPUT");
        foreach (var language in new[] { "en", "de", "ja" })
        foreach (var theme in new[] { "Dark", "Light" })
        {
            UiText.Apply(language); ((App)Application.Current!).ApplyAppearance(theme, "Classic", "Bowl");
            var window = new SettingsWindow(new(), [], SettingsSection.AutomaticCaptures, true, _ => Task.FromResult<string?>(null));
            try
            {
                window.Show(); Dispatcher.UIThread.RunJobs();
                if (output is not null)
                {
                    Directory.CreateDirectory(output);
                    using var frame = window.CaptureRenderedFrame(); frame!.Save(Path.Combine(output, $"rules-{language}-{theme}.png"), PngBitmapEncoderOptions.Default);
                }
                window.FindControl<ListBox>("Sections")!.SelectedIndex = SettingsSection.Appearance;
                window.FindControl<CheckBox>("PreviewCpuFocus")!.IsChecked = true; Dispatcher.UIThread.RunJobs();
                Assert.That(window.FindControl<CpuChart>("PreviewChart")!.Mode, Is.EqualTo(ResourceChartMode.Focus));
                Assert.That(window.FindControl<CpuChart>("PreviewChart")!.VisibleMetrics, Is.EqualTo(1));
            }
            finally { window.Close(); }
            var chart = new CpuChart { Mode = ResourceChartMode.Focus, FocusMetric = 3, VisibleMetrics = 63 };
            chart.Update(ResourceChartTests.Samples());
            var host = new Window { Width = 800, Height = 200, Content = chart };
            try
            {
                host.Show(); Dispatcher.UIThread.RunJobs();
                if (output is not null) { using var frame = host.CaptureRenderedFrame(); frame!.Save(Path.Combine(output, $"short-disk-{language}-{theme}.png"), PngBitmapEncoderOptions.Default); }
                Assert.That(FocusChartData.NiceMaximum(2100000, 100000), Is.EqualTo(5000000));
            }
            finally { host.Close(); }
        }
        UiText.Apply("en");
    }
}

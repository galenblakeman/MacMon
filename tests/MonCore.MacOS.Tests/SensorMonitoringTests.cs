using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.NUnit;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using MacMon;
using MonCore.MacOS;
using MonCore.Monitoring;
using NUnit.Framework;

namespace MonCore.MacOS.Tests;

public sealed class SensorMonitoringTests
{
    private const string Json = """{"Status":"Monitoring","Cpu":{"Id":"Tp01+Tp05","Name":"CPU core sensors average","Celsius":58},"Gpu":{"Id":"Tg0f","Name":"GPU sensors average","Celsius":52},"FanCount":1,"Fans":[{"Id":"F0Ac","Name":"Fan 1","Rpm":0}]}""";
    private static MonitorSample Sample(int second = 1, double temperature = 58) => new(DateTimeOffset.UnixEpoch.AddSeconds(second), 24, [], 0,
        MonotonicTimestamp: second * Stopwatch.Frequency)
    { Resources = MacSensorReader.Parse(Json, Guid.Parse("12345678-1234-1234-1234-123456789abc"), Stopwatch.GetTimestamp()).Apply(new ResourceSample { GpuId = "apple-gpu", GpuName = "Apple GPU", GpuPercent = 30, CpuClockMhz = 3200 }) with
        { CpuTemperature = new(Guid.Parse("12345678-1234-1234-1234-123456789abc"), "AppleSMC/CPU", "CPU", "Tp01+Tp05", "CPU core sensors average", temperature, "AppleSMC") } };

    [Test]
    public void FreshnessAndZeroRpmAreIndependentOfTemperatureAvailability()
    {
        var now = Stopwatch.GetTimestamp();
        var snapshot = MacSensorReader.Parse(Json, Guid.NewGuid(), now);
        Assert.That(snapshot.At(now + Stopwatch.Frequency * 4).Fans.Single().Rpm, Is.Zero);
        Assert.That(snapshot.At(now + Stopwatch.Frequency * 5).Fans, Is.Empty);
        Assert.That(snapshot.At(now + Stopwatch.Frequency * 5).Cpu, Is.Null);
        Assert.That(snapshot.At(now - 1).Status, Is.EqualTo(MacSensorStatus.Unavailable));
        var partial = MacSensorReader.Parse(Json.Replace("\"FanCount\":1", "\"FanCount\":2"), Guid.NewGuid(), now);
        Assert.That(partial.Status, Is.EqualTo(MacSensorStatus.Partial));
        Assert.That(partial.Fans.Single().Rpm, Is.Zero);
        Assert.That(snapshot.Apply(new ResourceSample()).GpuThermals, Is.Empty, "Unidentified adapters cannot borrow GPU temperatures");
    }

    [TestCase("\"Rpm\":0", "\"Rpm\":-1")]
    [TestCase("\"Celsius\":58", "\"Celsius\":151")]
    [TestCase("\"FanCount\":1", "\"FanCount\":0")]
    [TestCase("\"Status\":\"Monitoring\"", "\"Status\":\"Unsupported\"")]
    [TestCase("\"Fans\":[", "\"Fans\":null,\"Ignored\":[")]
    public void InvalidWireReadingsAreRejected(string before, string after) =>
        Assert.Throws<InvalidDataException>(() => MacSensorReader.Parse(Json.Replace(before, after), Guid.NewGuid(), Stopwatch.GetTimestamp()));

    [Test]
    public void SensorChangesBreakIdentityAndTemperatureScaleUsesCelsiusInBothUnits()
    {
        var a = Sample(); var b = Sample(2, 82);
        var scale = new TemperatureScale(); scale.Update([a, b], 120, 1);
        Assert.That(scale.Minimum, Is.EqualTo(50)); Assert.That(scale.Maximum, Is.EqualTo(90));
        Assert.That(SensorPresentation.Temperature(58, true), Does.Contain("136"));
        var next = b with { Resources = b.Resources with { CpuTemperature = b.Resources.CpuTemperature! with { Generation = Guid.NewGuid() } } };
        Assert.That(SensorPresentation.Identity(a, 0), Is.Not.EqualTo(SensorPresentation.Identity(next, 0)));
        var gpu = a.Resources.GpuThermals.Single();
        var changedGpu = a with { Resources = a.Resources with { GpuThermals = [gpu with { SensorGeneration = Guid.NewGuid() }] } };
        Assert.That(SensorPresentation.Identity(a, 4), Is.Not.EqualTo(SensorPresentation.Identity(changedGpu, 4)));
        Assert.That(SensorPresentation.Value(a with { IsGap = true }, 0), Is.Null);
    }

    [Test]
    public void SensorReadingsRoundTripThroughHistoryIncidentsTrendsAndCsv()
    {
        var directory = Path.Combine(Path.GetTempPath(), "macmon-sensors-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(directory);
        try
        {
            var sample = Sample() with { IntervalSeconds = 1 };
            var path = Path.Combine(directory, "history.gz");
            MacHistoryStore.Save(path, [new(sample, "boot")]);
            var restored = MacHistoryStore.Load(path, 120, sample.Timestamp.AddSeconds(1), Stopwatch.GetTimestamp()).Entries.Single().Sample;
            Assert.That(restored.Resources.CpuTemperature, Is.EqualTo(sample.Resources.CpuTemperature));
            Assert.That(restored.Resources.GpuThermals.Single(), Is.EqualTo(sample.Resources.GpuThermals.Single()));
            Assert.That(restored.Resources.HardwareFans, Is.Empty, "Fan readings are session-only in restart history");
            var workspace = IncidentWorkspace.Capture([sample], [], sample, CaptureMetric.CpuTemperature);
            var incident = Path.Combine(directory, "test.mmincident"); workspace.Snapshot().Save(incident);
            Assert.That(IncidentRecording.Load(incident).Observations.Single().Sample.Resources.CpuTemperature, Is.EqualTo(sample.Resources.CpuTemperature));
            var archive = new ResourceTrendArchive();
            archive.Add(sample); archive.Add(Sample(2, 82) with { IntervalSeconds = 1 });
            var temperature = archive.Snapshot(DateTimeOffset.UnixEpoch.AddSeconds(3)).Buckets.Single().Values[ResourceTrendMetric.CpuTemperature];
            Assert.That(temperature.Average, Is.EqualTo(82), "Temperature trend retains the minute maximum");
            Assert.That(temperature.Minimum, Is.EqualTo(58));
            var csv = Path.Combine(directory, "test.csv");
            // Embedded newlines and quotes in the existing columns must survive appending fields.
            sample = sample with { Resources = sample.Resources with { DiskName = "disk,\"name\"\nnext" } };
            MacResourceCsv.Write(csv, [sample, sample with { IsGap = true }]);
            var text = File.ReadAllText(csv);
            Assert.That(text, Does.Contain("cpu_temperature_celsius"));
            Assert.That(text, Does.Contain(",58,52,,,\"CPU core sensors average\",\"AppleSMC\""));
            Assert.That(text, Does.Contain("\"disk,\"\"name\"\"\nnext\""));
            Assert.That(text.TrimEnd().Split('\n').Last(), Does.EndWith(",,,,,,,"));
        }
        finally { Directory.Delete(directory, true); }
    }

    [AvaloniaTest]
    public void PreferencesStageSensorChangesUntilSaveAndPreserveChartChoices()
    {
        SettingsValues? saved = null;
        var preferences = new MacPreferences { ChartMode = ResourceChartMode.Focus, FocusMetric = 4 };
        var window = new SettingsWindow(preferences, [], SettingsSection.Sensors, true, values => { saved = values; return Task.FromResult<string?>(null); });
        try
        {
            window.Show();
            window.FindControl<CheckBox>("HardwareSensorsSetting")!.IsChecked = true;
            var units = window.FindControl<ComboBox>("TemperatureUnitChoice")!;
            Assert.That(window.FindControl<StackPanel>("SensorsPage")!.GetVisualDescendants(), Does.Not.Contain(units));
            window.FindControl<ListBox>("Sections")!.SelectedIndex = SettingsSection.Appearance;
            Dispatcher.UIThread.RunJobs();
            Assert.That(units.IsEffectivelyVisible, Is.True);
            units.SelectedIndex = 1;
            Assert.That(window.FindControl<CpuChart>("PreviewActivity")!.Fahrenheit, Is.True);
            Assert.That(saved, Is.Null);
            window.FindControl<Button>("SaveSettings")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            Assert.That(saved?.HardwareSensorsEnabled, Is.True); Assert.That(saved?.Fahrenheit, Is.True);
            var enabled = saved!.ApplyTo(preferences, null);
            Assert.That(enabled.ChartMode, Is.EqualTo(ResourceChartMode.Focus)); Assert.That(enabled.FocusMetric, Is.EqualTo(4));
            var temperatures = enabled.SelectChart(ResourceChartMode.Temperatures);
            temperatures = (temperatures with { VisibleMetrics = 1 }).Normalized(null);
            Assert.That(temperatures.FocusMetric, Is.EqualTo(4), "Hiding a temperature trace must not forget the previous Focus metric");
            var disabled = (SettingsValues.From(temperatures) with { HardwareSensorsEnabled = false }).ApplyTo(temperatures, null);
            Assert.That(disabled.ChartMode, Is.EqualTo(ResourceChartMode.Focus)); Assert.That(disabled.FocusMetric, Is.EqualTo(4));
            Assert.That(disabled.ChartConfigurations.Any(c => c.Mode == ResourceChartMode.Temperatures), Is.True);
        }
        finally { window.Close(); }
    }

    [AvaloniaTest]
    public void FocusTemperatureMarginFitsLabelsWithoutExcessSpace()
    {
        var chart = new CpuChart { Mode = ResourceChartMode.Focus, FocusMetric = 0, VisibleMetrics = 3, SensorsEnabled = true };
        var window = new Window { Width = 800, Height = 360, Content = chart };
        try
        {
            window.Show();
            foreach (var language in LocalizationTests.SupportedLanguages)
            foreach (var fahrenheit in new[] { false, true })
            foreach (var temperature in new[] { 58d, 98d })
            {
                UiText.Apply(language); chart.Fahrenheit = fahrenheit;
                var samples = new[] { Sample(1, temperature) };
                chart.Update([]); // Reset the temperature selection between independent ranges.
                chart.Update(samples); Dispatcher.UIThread.RunJobs();
                var scale = new TemperatureScale(); scale.Update(samples, 120, 1);
                var widest = Enumerable.Range(0, 3).Max(tick => new FormattedText(
                    SensorPresentation.TemperatureAxis(scale.Maximum - (scale.Maximum - scale.Minimum) * tick / 2, fahrenheit),
                    CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface("Inter, Arial"), 12, Brushes.White).Width);
                var plot = ResourceCharts.Plot(chart.Panels[0]);
                var trailingSpace = chart.Bounds.Width - (plot.Right + 8 + widest);
                Assert.That(trailingSpace, Is.InRange(5d, 6d), language + "/" + fahrenheit + "/" + temperature);
                Assert.That(ResourceCharts.Plot(chart.Panels[1]).Right, Is.EqualTo(chart.Bounds.Width - 2), "Context lanes keep their full width");
            }
            chart.SensorsEnabled = false;
            Assert.That(ResourceCharts.Plot(chart.Panels[0]).Right, Is.EqualTo(chart.Bounds.Width - 2));
        }
        finally { window.Close(); UiText.Apply("en"); }
    }

    [AvaloniaTest]
    public void TemperatureChartsRenderBothUnitsAndExplicitEmptyState()
    {
        var chart = new CpuChart { Mode = ResourceChartMode.Temperatures, VisibleMetrics = 17, SensorsEnabled = true };
        var window = new Window { Width = 800, Height = 360, Content = chart };
        try
        {
            window.Show();
            foreach (var fahrenheit in new[] { false, true })
            foreach (var mode in new[] { ResourceChartMode.Temperatures, ResourceChartMode.Focus })
            {
                chart.Mode = mode; chart.FocusMetric = 0; chart.Fahrenheit = fahrenheit;
                chart.Update(Enumerable.Range(1, 120).Select(i => Sample(i, 58 + i % 12)).ToArray());
                Dispatcher.UIThread.RunJobs();
                using var frame = window.CaptureRenderedFrame(); Assert.That(frame, Is.Not.Null);
                if (Environment.GetEnvironmentVariable("MACMON_RENDER_OUTPUT") is { } output)
                { Directory.CreateDirectory(output); frame!.Save(Path.Combine(output, $"sensors-{mode}-{fahrenheit}.png"), PngBitmapEncoderOptions.Default); }
            }
            chart.Mode = ResourceChartMode.Temperatures; chart.Update([Sample() with { Resources = new() }]);
            using var empty = window.CaptureRenderedFrame(); Assert.That(empty, Is.Not.Null);
        }
        finally { window.Close(); }
    }
}

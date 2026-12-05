using System.Diagnostics;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.NUnit;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using MacMon;
using MonCore.MacOS;
using MonCore.Monitoring;
using NUnit.Framework;

namespace MonCore.MacOS.Tests;

public sealed class DiskSensorTests
{
    private static readonly MacDiskSensorTarget Target = new("gpt:internal", 100, 200);
    private const string Wire = """{"DriverId":100,"MediaId":200,"Status":"Monitoring","Celsius":31.85}""";
    private static MacDiskSensorObservation Observation() => MacDiskSensorReader.Parse(Wire, Target, Guid.NewGuid(), Stopwatch.GetTimestamp(), DateTimeOffset.UtcNow);
    private static MonitorSample Sample(ResourceSample resource, int second = 1) => new(DateTimeOffset.UnixEpoch.AddSeconds(second), 25, [], 0,
        MonotonicTimestamp: second * Stopwatch.Frequency) { IntervalSeconds = 1, Resources = resource };

    [Test]
    public void ReadingsRequireExactPhysicalIdentityAndIndependentThirtySecondFreshness()
    {
        var observation = Observation();
        Assert.That(observation.IsFresh(observation.ObservedAt + 29 * Stopwatch.Frequency, observation.ObservedUtc.AddSeconds(29)), Is.True);
        Assert.That(observation.IsFresh(observation.ObservedAt + 30 * Stopwatch.Frequency, observation.ObservedUtc.AddSeconds(30)), Is.False);
        Assert.That(observation.IsFresh(observation.ObservedAt, observation.ObservedUtc.AddMinutes(2)), Is.False, "Sleep invalidates readings even if the monotonic clock paused");
        Assert.That(observation.IsFresh(observation.ObservedAt - 1, observation.ObservedUtc), Is.False);
        var snapshot = new MacDiskSensorSnapshot(observation, observation);
        var current = snapshot.Apply(new() { DiskName = "disk0 · Apple SSD" }, Target, null, observation.ObservedAt, observation.ObservedUtc);
        Assert.That(current.DiskTemperatureCelsius, Is.EqualTo(31.85)); Assert.That(current.SecondaryDiskTemperatureCelsius, Is.Null);
        foreach (var wrong in new MacDiskSensorTarget?[] { null, Target with { DeviceId = "replacement" }, Target with { MediaRegistryId = 201 }, Target with { DriverRegistryId = 101 } })
            Assert.That(snapshot.Apply(new(), wrong, null, observation.ObservedAt, observation.ObservedUtc).DiskTemperatureCelsius, Is.Null);
        Assert.That(observation.At(observation.ObservedAt, observation.ObservedUtc.AddSeconds(30)).Celsius, Is.Null);
    }

    [TestCase("\"DriverId\":100", "\"DriverId\":101")]
    [TestCase("\"MediaId\":200", "\"MediaId\":201")]
    [TestCase("31.85", "0")]
    [TestCase("31.85", "151")]
    [TestCase("\"Monitoring\"", "\"Unsupported\"")]
    public void InvalidOrMismatchedResponsesCannotSupplyTemperature(string before, string after) =>
        Assert.Throws<InvalidDataException>(() => MacDiskSensorReader.Parse(Wire.Replace(before, after), Target, Guid.NewGuid(), Stopwatch.GetTimestamp(), DateTimeOffset.UtcNow));

    [Test]
    public void UnsupportedIsDistinctFromDeniedAndAggregateNeverResolves()
    {
        foreach (var status in new[] { MacDiskSensorStatus.Unsupported, MacDiskSensorStatus.AccessDenied, MacDiskSensorStatus.Unavailable })
        {
            var json = Wire.Replace("Monitoring", status.ToString()).Replace("31.85", "null");
            Assert.That(MacDiskSensorReader.Parse(json, Target, Guid.NewGuid(), Stopwatch.GetTimestamp(), DateTimeOffset.UtcNow).Status, Is.EqualTo(status));
        }
        var disk = new MacDiskDevice(Target.DeviceId, "disk0 · SSD", "counter", 0, 0, 100) { DriverRegistryId = 100, MediaRegistryId = 200 };
        var activity = MacActivitySnapshot.Empty with { Disks = [disk] };
        Assert.That(MacDiskSensorTarget.Resolve(activity, null), Is.Null);
        Assert.That(MacDiskSensorTarget.Resolve(activity, "missing"), Is.Null);
        Assert.That(MacDiskSensorTarget.Resolve(activity with { Disks = [disk, disk] }, disk.Id), Is.Null);
        Assert.That(MacDiskSensorTarget.Resolve(activity, disk.Id), Is.EqualTo(Target));
    }

    [Test]
    public void DiskTemperatureIdentityRoundTripsAndFeedsChartsTrendsIncidentsAndCsv()
    {
        var observation = Observation();
        var resources = new MacDiskSensorSnapshot(observation, observation).Apply(new() { DiskName = "disk0 · Apple SSD", SecondaryDiskName = "disk1 · SSD" }, Target, Target, observation.ObservedAt, observation.ObservedUtc);
        var sample = Sample(resources);
        var folder = Path.Combine(Path.GetTempPath(), "macmon-disk-sensors-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(folder);
        try
        {
            var file = Path.Combine(folder, "history.gz"); MacHistoryStore.Save(file, [new(sample, "boot")]);
            var loaded = MacHistoryStore.Load(file, 120, sample.Timestamp.AddSeconds(1), Stopwatch.GetTimestamp()).Entries.Single().Sample;
            Assert.That(loaded.Resources.DiskTemperature, Is.EqualTo(resources.DiskTemperature));
            Assert.That(loaded.Resources.SecondaryDiskTemperature, Is.EqualTo(resources.SecondaryDiskTemperature));
            var originalBytes = File.ReadAllBytes(file);
            Assert.Throws<InvalidDataException>(() => MacHistoryStore.Save(file, [new(sample with { Resources = resources with { DiskTemperatureCelsius = 55 } }, "boot")]));
            Assert.That(File.ReadAllBytes(file), Is.EqualTo(originalBytes), "Invalid metadata must preserve an existing history file");
            var legacy = Path.Combine(folder, "scalar-only.gz");
            MacHistoryStore.Save(legacy, [new(sample with { Resources = resources with { DiskTemperature = null, SecondaryDiskTemperature = null } }, "boot")]);
            var scalarOnly = MacHistoryStore.Load(legacy, 120, sample.Timestamp.AddSeconds(1), Stopwatch.GetTimestamp()).Entries.Single().Sample;
            Assert.That(scalarOnly.Resources.DiskTemperature, Is.Null);
            Assert.That(scalarOnly.Resources.DiskTemperatureCelsius, Is.EqualTo(31.85));
            Assert.That(SensorPresentation.Identity(scalarOnly, 3), Is.EqualTo(resources.DiskName));
            Assert.That(SensorPresentation.Value(loaded, 3), Is.EqualTo(31.85)); Assert.That(SensorPresentation.Value(loaded, 5), Is.EqualTo(31.85));
            var replacement = sample with { Resources = resources with { DiskTemperature = resources.DiskTemperature! with { Generation = Guid.NewGuid() } } };
            Assert.That(SensorPresentation.Identity(replacement, 3), Is.Not.EqualTo(SensorPresentation.Identity(sample, 3)));
            var incident = Path.Combine(folder, "test.mmincident");
            IncidentWorkspace.Capture([sample], [], sample, CaptureMetric.PrimaryDiskTemperature).Snapshot().Save(incident);
            Assert.That(IncidentRecording.Load(incident).Observations.Single().Sample.Resources.DiskTemperature, Is.EqualTo(resources.DiskTemperature));
            var trends = new ResourceTrendArchive(); trends.Add(sample); trends.Add(Sample(resources, 2));
            Assert.That(trends.Snapshot(sample.Timestamp.AddSeconds(2)).Buckets.Single().Values[ResourceTrendMetric.PrimaryDiskTemperature].Maximum, Is.EqualTo(31.85));
            trends.Add(replacement with { Timestamp = sample.Timestamp.AddSeconds(2), MonotonicTimestamp = 3 * Stopwatch.Frequency });
            Assert.That(trends.Snapshot(sample.Timestamp.AddSeconds(3)).Buckets.Single().Values[ResourceTrendMetric.PrimaryDiskTemperature].Average, Is.Null,
                "A changed acquisition identity cannot form a continuous minute");
            var csv = Path.Combine(folder, "test.csv"); MacResourceCsv.Write(csv, [sample]);
            Assert.That(File.ReadAllText(csv), Does.Contain("31.850000000000001"));
        }
        finally { Directory.Delete(folder, true); }
    }

    [Test]
    public void DiskDetailsUseNvmeSourceAndAcquisitionTimestampRatherThanSmcStatus()
    {
        UiText.Apply("en");
        var observation = Observation(); var state = new MacDiskSensorSnapshot(observation, observation);
        var sample = Sample(state.Apply(new() { DiskName = "disk0 · Apple SSD" }, Target, null, observation.ObservedAt, observation.ObservedUtc));
        var rows = new List<ResourceDetailRow>();
        SensorPresentation.AddDetails(rows, ResourceMetric.Storage, sample, MacSensorSnapshot.Off, false, [sample], state);
        Assert.That(rows.Any(r => r.Value == "SSD composite temperature"), Is.True);
        Assert.That(rows.Any(r => r.Value == "NVMe SMART"), Is.True);
        Assert.That(rows.Any(r => r.Value == "Disk temperature available"), Is.True);
        Assert.That(rows.Any(r => r.Label == "Sensor observation"), Is.True);
    }

    [AvaloniaTest]
    public void SelectedDiskTemperatureRendersInFocusAndTemperatureChartsInBothUnits()
    {
        var observation = Observation();
        var resources = new MacDiskSensorSnapshot(observation, observation).Apply(new() { DiskName = "disk0 · Apple SSD", DiskReadBytesPerSecond = 1024, DiskWriteBytesPerSecond = 0 }, Target, null, observation.ObservedAt, observation.ObservedUtc);
        var chart = new CpuChart { SensorsEnabled = true, FocusMetric = 3, VisibleMetrics = 1 << 3 };
        var window = new Window { Width = 800, Height = 360, Content = chart };
        try
        {
            window.Show();
            foreach (var mode in new[] { ResourceChartMode.Temperatures, ResourceChartMode.Focus })
            foreach (var fahrenheit in new[] { false, true })
            {
                chart.Mode = mode; chart.Fahrenheit = fahrenheit;
                chart.Update(Enumerable.Range(1, 120).Select(i => Sample(resources, i)).ToArray());
                Dispatcher.UIThread.RunJobs(); using var frame = window.CaptureRenderedFrame(); Assert.That(frame, Is.Not.Null);
                if (Environment.GetEnvironmentVariable("MACMON_RENDER_OUTPUT") is { } path)
                { Directory.CreateDirectory(path); frame!.Save(Path.Combine(path, $"disk-temperature-{mode}-{fahrenheit}.png"), PngBitmapEncoderOptions.Default); }
            }
        }
        finally { window.Close(); }
    }
}

using System.Diagnostics;
using System.Text.Json;
using MacMon.Cli;
using MacMon.Mcp;
using MacMon.Runtime;
using MonCore.MacOS;
using MonCore.Monitoring;
using NUnit.Framework;

namespace MacMon.Hosts.Tests;

[TestFixture]
public sealed class MonitoringTests
{
    [Test]
    public void StartupOptionsAreValidatedAndAutomaticValuesAreExplicit()
    {
        Assert.That(MacMonitorOptions.Parse(["--disk", "auto", "--disk2", "none", "--interface", "auto", "--gpu", "auto"]), Is.EqualTo(new MacMonitorOptions()));
        Assert.That(MacMonitorOptions.Parse(["--disk", "disk-a", "--disk2", "disk-b", "--sensors", "--traffic"]),
            Is.EqualTo(new MacMonitorOptions("disk-a", "disk-b", Sensors: true, Traffic: true)));
        foreach (var invalid in new[] { new[] { "--disk", "a", "--disk2", "a" }, new[] { "--gpu" },
                     new[] { "--sensors", "--sensors" }, new[] { "--disk", "bad\nID" } })
            Assert.That(() => MacMonitorOptions.Parse(invalid), Throws.ArgumentException);
    }

    [Test]
    public async Task DisabledFeaturesDoNotStartACollector()
    {
        var created = 0;
        await using var monitor = Create(() => { created++; return new Source(); });
        var tools = new MacTools(monitor);
        var sensors = await tools.GetHardwareSensors();
        var traffic = await tools.GetProcessNetworkTraffic();
        Assert.Multiple(() =>
        {
            Assert.That(created, Is.Zero);
            Assert.That(sensors.StructuredContent!.Value.GetProperty("status").GetString(), Is.EqualTo("disabled"));
            Assert.That(traffic.StructuredContent!.Value.GetProperty("status").GetString(), Is.EqualTo("disabled"));
        });
    }

    [Test]
    public async Task ConfigurationIsAppliedOnceAndFrozenAfterSamplingStarts()
    {
        var source = new Source();
        await using var monitor = Create(() => source);
        monitor.Configure(new("missing-disk", InterfaceId: "missing-interface", GpuId: "missing-gpu"));
        var result = await monitor.DevicesAsync(default);
        var devices = (MacDevices)result.Data!;
        Assert.Multiple(() =>
        {
            Assert.That(source.Options, Is.EqualTo(monitor.Options));
            Assert.That(devices.PrimaryPresent, Is.False);
            Assert.That(devices.InterfacePresent, Is.False);
            Assert.That(devices.GpuPresent, Is.False);
            Assert.That(devices.ObservedGpuId, Is.Null);
            Assert.That(devices.ObservedInterfaceId, Is.Null);
            Assert.That(devices.Requested.DiskId, Is.EqualTo("missing-disk"));
            Assert.That(() => monitor.Configure(new()), Throws.InvalidOperationException);
        });
    }

    [Test]
    public async Task CliSelectorsAndFeatureOptInsReachTheCollector()
    {
        var source = new Source();
        MacMonitor Monitor() => Create(() => source);
        var output = new StringWriter();
        var exit = await CliCommand.Create(Monitor, output, new StringWriter()).Parse([
            "devices", "--disk", "disk-a", "--disk2", "disk-b", "--interface", "if-a", "--gpu", "gpu-a", "--sensors", "--traffic", "--format", "json"]).InvokeAsync();
        Assert.That(exit, Is.Zero);
        Assert.That(source.Options, Is.EqualTo(new MacMonitorOptions("disk-a", "disk-b", "if-a", "gpu-a", true, true)));
        using var document = JsonDocument.Parse(output.ToString());
        Assert.That(document.RootElement.GetProperty("data").GetProperty("disks").GetArrayLength(), Is.EqualTo(2));
    }

    [Test]
    public async Task SensorsPreserveZeroRpmAndDoNotAssociateAmbiguousGpuTemperature()
    {
        var source = new Source();
        await using var monitor = Create(() => source);
        monitor.Configure(new("disk-a", Sensors: true));
        var sensors = (MacSensors)(await monitor.SensorsAsync(0, default)).Data!;
        Assert.Multiple(() =>
        {
            Assert.That(sensors.Cpu!.Name, Is.EqualTo("CPU core average"));
            Assert.That(sensors.Fans.Single().Rpm, Is.Zero);
            Assert.That(sensors.Fanless, Is.False);
            Assert.That(sensors.Gpu, Is.Null);
            Assert.That(sensors.GpuAssociation, Is.EqualTo("notAssociated"));
            Assert.That(sensors.PrimaryDisk.Celsius, Is.EqualTo(40));
            Assert.That(sensors.SecondaryDisk.Celsius, Is.Null);
            Assert.That(sensors.SecondaryDisk.Status, Is.EqualTo("NotSelected"));
        });
    }

    [Test]
    public async Task SensorsExpireCpuFansAndDisksWithoutInventingFanlessState()
    {
        var source = new Source { Stale = true };
        await using var monitor = Create(() => source);
        monitor.Configure(new("disk-a", Sensors: true));
        var sensors = (MacSensors)(await monitor.SensorsAsync(0, default)).Data!;
        Assert.Multiple(() =>
        {
            Assert.That(sensors.Fresh, Is.False);
            Assert.That(sensors.Cpu, Is.Null);
            Assert.That(sensors.Fans, Is.Empty);
            Assert.That(sensors.FanCount, Is.Null);
            Assert.That(sensors.Fanless, Is.Null);
            Assert.That(sensors.PrimaryDisk.Celsius, Is.Null);
            Assert.That(sensors.PrimaryDisk.Status, Is.EqualTo("stale"));
        });
    }

    [Test]
    public async Task MatchedGpuAndConfirmedFanlessAreReturnedExplicitly()
    {
        var source = new Source { MatchedGpu = true, Fanless = true };
        await using var monitor = Create(() => source);
        monitor.Configure(new(GpuId: "gpu-a", Sensors: true));
        var sensors = (MacSensors)(await monitor.SensorsAsync(0, default)).Data!;
        Assert.That(sensors.Gpu!.Celsius, Is.EqualTo(60));
        Assert.That(sensors.GpuAssociation, Is.EqualTo("matched"));
        Assert.That(sensors.Fanless, Is.True);
    }

    [Test]
    public async Task TrafficPreservesNativeSessionTotalsAndDistinctExecSegmentsWithoutPaths()
    {
        var source = new Source();
        await using var monitor = Create(() => source);
        monitor.Configure(new(Traffic: true));
        var result = await monitor.TrafficAsync("received", "", 20, 0, null, null, null, default);
        var traffic = (MacTraffic)result.Data!;
        Assert.Multiple(() =>
        {
            Assert.That(traffic.SessionId, Is.EqualTo(source.Session));
            Assert.That(traffic.Processes, Has.Count.EqualTo(2));
            Assert.That(traffic.Processes.Select(row => row.SegmentId).Distinct().Count(), Is.EqualTo(2));
            Assert.That(traffic.Processes[0].ReceivedBytes, Is.EqualTo(200));
            Assert.That(traffic.Processes[0].ReceiveBytesPerSecond, Is.EqualTo(7));
            Assert.That(traffic.Processes[1].Name, Is.EqualTo("old"));
            Assert.That(traffic.Processes[1].IsCurrent, Is.False);
            Assert.That(traffic.Processes[1].ReceiveBytesPerSecond, Is.Null);
            Assert.That(traffic.Quality, Does.Contain("Incomplete"));
            Assert.That(traffic.Scope, Does.Contain("all interfaces"));
            Assert.That(JsonSerializer.Serialize(traffic), Does.Not.Contain("private/path"));
        });
        var filtered = (MacTraffic)(await monitor.TrafficAsync("received", "private/path", 20, 0, null, null, null, default)).Data!;
        Assert.That(filtered.Processes, Is.Empty);
    }

    [Test]
    public async Task HistoricalTrafficEvaluatesFreshnessAtAcquisitionAndSurvivesSubscriptionDisable()
    {
        var source = new Source(); source.Configure(new(Traffic: true));
        await using var monitor = Create(() => source); monitor.Configure(new(Traffic: true));
        var frame = source.Capture(new()); var network = frame.ObservedNetwork!;
        var shift = 10 * Stopwatch.Frequency;
        frame = frame with { Full = frame.Full with { MonotonicTimestamp = frame.Full.MonotonicTimestamp - shift, Timestamp = frame.Full.Timestamp.AddSeconds(-10) },
            ObservedNetwork = network with { TimestampQpc = network.TimestampQpc - shift } };
        var publication = new MonCore.Headless.PublishedFrame(1, frame, frame.Full.MonotonicTimestamp);
        var live = (MacTraffic)monitor.ProjectTraffic(publication, "receive", "", 20).Data!;
        Assert.That(live.Fresh, Is.False); Assert.That(live.Processes.All(row => row.ReceiveBytesPerSecond is null), Is.True);
        monitor.SetTrafficEnabled(false);
        var history = (MacTraffic)monitor.ProjectTraffic(publication, "receive", "", 20, historical: true).Data!;
        Assert.That(history.Fresh, Is.True); Assert.That(history.AgeSeconds, Is.EqualTo(0));
        Assert.That(history.Processes.Single(row => row.IsCurrent).ReceiveBytesPerSecond, Is.EqualTo(7));
        var expired = publication with { Frame = frame with { ObservedNetwork = frame.ObservedNetwork! with { TimestampQpc = frame.Full.MonotonicTimestamp - 4 * Stopwatch.Frequency } } };
        Assert.That(((MacTraffic)monitor.ProjectTraffic(expired, "receive", "", 20, historical: true).Data!).Fresh, Is.False);
    }

    [Test]
    public async Task TrafficUnavailableQualitySuppressesRatesButPreservesObservedTotals()
    {
        var source = new Source { Quality = ProcessNetworkQuality.Unavailable | ProcessNetworkQuality.Incomplete };
        await using var monitor = Create(() => source);
        monitor.Configure(new(Traffic: true));
        var result = await monitor.TrafficAsync("received", "", 20, 0, null, null, null, default);
        Assert.That(result.Status, Is.EqualTo("unavailable"));
        var traffic = (MacTraffic)result.Data!;
        Assert.That(traffic.Processes[0].ReceivedBytes, Is.EqualTo(200));
        Assert.That(traffic.Processes.All(row => row.ReceiveBytesPerSecond is null && row.SendBytesPerSecond is null), Is.True);
    }

    [Test]
    public async Task TrafficIdentityMismatchDoesNotFollowReusedPid()
    {
        var source = new Source { StartToken = 200 };
        await using var monitor = Create(() => source);
        monitor.Configure(new(Traffic: true));
        var result = await monitor.TrafficAsync("receive", "", 20, 0, 42, "123", "UnixMicroseconds", default);
        Assert.That(result.Status, Is.EqualTo("identityMismatch"));
        Assert.That(result.Data, Is.Null);
    }

    [Test]
    public async Task IdleRestartCreatesANewNativeTrafficSessionWithoutSecondBaseline()
    {
        var sources = new List<Source>();
        await using var monitor = Create(() => { var source = new Source(); sources.Add(source); return source; }, TimeSpan.FromMilliseconds(20));
        monitor.Configure(new(Traffic: true));
        var first = (MacTraffic)(await monitor.TrafficAsync("received", "", 20, 0, null, null, null, default)).Data!;
        var timeout = Stopwatch.StartNew();
        while (!sources[0].Disposed && timeout.Elapsed < TimeSpan.FromSeconds(5)) await Task.Delay(10);
        Assert.That(sources[0].Disposed, Is.True, "Idle sampler did not stop within five seconds.");
        var next = (MacTraffic)(await monitor.TrafficAsync("received", "", 20, 0, null, null, null, default)).Data!;
        Assert.Multiple(() =>
        {
            Assert.That(sources, Has.Count.EqualTo(2));
            Assert.That(sources[0].Disposed, Is.True);
            Assert.That(next.SessionId, Is.Not.EqualTo(first.SessionId));
            Assert.That(next.Processes[0].ReceivedBytes, Is.EqualTo(200));
        });
    }

    [Test]
    public async Task LongTrafficObservationsShareTheBoundedSamplingSlots()
    {
        await using var monitor = Create(() => new Source());
        monitor.Configure(new(Traffic: true));
        var observations = Enumerable.Range(0, 4).Select(_ => monitor.TrafficAsync("receive", "", 20, 1,
            null, null, null, default)).ToArray();
        var extra = await monitor.TrafficAsync("receive", "", 20, 1, null, null, null, default);
        try { Assert.That(extra.Status, Is.EqualTo("busy")); }
        finally { await Task.WhenAll(observations); }
    }

    [Test]
    public async Task WatchConnectionsIncludesTrafficByDefaultAndCyclesAllSorts()
    {
        WatchOptions? captured = null;
        var exit = await CliCommand.Create(output: new StringWriter(), error: new StringWriter(),
            runWatch: (options, _) => { captured = options; return Task.FromResult(0); })
            .Parse(["watch", "--no-settings", "--tab", "connections", "--sort", "sent", "--sensors", "--disk", "disk-a"]).InvokeAsync();
        Assert.That(exit, Is.Zero);
        Assert.That(captured!.Monitoring!.Traffic, Is.True);
        Assert.That(captured.Monitoring.Sensors, Is.True);
        var state = new WatchState(captured);
        state.Handle(new('s', ConsoleKey.S, false, false, false), 10);
        Assert.That(state.ConnectionSort, Is.EqualTo("tcp"));
    }

    private static MacMonitor Create(Func<IFrameSource> source, TimeSpan? idleTimeout = null) => new(source,
        _ => throw new NotSupportedException(), _ => throw new NotSupportedException(), TimeSpan.FromMilliseconds(10), idleTimeout: idleTimeout);

    private sealed class Source : IMacHostSource
    {
        internal MacMonitorOptions Options = new();
        internal readonly Guid Session = Guid.NewGuid(), Generation = Guid.NewGuid();
        internal bool Stale, MatchedGpu, Fanless, Disposed;
        internal long StartToken = 123;
        internal ProcessNetworkQuality Quality = ProcessNetworkQuality.Provisional | ProcessNetworkQuality.Incomplete;
        public void Configure(MacMonitorOptions options) => Options = options;
        public MacCollectorMetadata Metadata
        {
            get
            {
                var now = Stopwatch.GetTimestamp(); var utc = DateTimeOffset.UtcNow;
                return new([new("disk-a", "Disk A"), new("disk-b", "Disk B")], [new("if-a", "en0")], [new("gpu-a", "GPU")],
                    new(MacSensorStatus.Monitoring, Generation, now - (Stale ? 6 * Stopwatch.Frequency : 0),
                        new("cpu", "CPU core average", 50), new("gpu", "GPU", 60), Fanless ? 0 : 1,
                        Fanless ? [] : [new("fan", "Fan", 0)]) { ObservedUtc = utc.AddSeconds(Stale ? -6 : 0) },
                    new(new(new("disk-a", 1, 2), Generation, MacDiskSensorStatus.Monitoring, 40,
                        now - (Stale ? 31 * Stopwatch.Frequency : 0), utc.AddSeconds(Stale ? -31 : 0)),
                        new(null, Guid.Empty, MacDiskSensorStatus.NotSelected, null, 0, default)));
            }
        }
        public CapturedFrame Capture(SamplingOptions options)
        {
            var now = Stopwatch.GetTimestamp();
            var current = new ProcessUsage(42, StartToken, "current", 10, 4096)
                { LifetimeDomain = ProcessLifetimeDomain.UnixMicroseconds, ImagePath = "/private/path/new" };
            var old = current with { Name = "old", ImagePath = "/private/path/old" };
            var network = new ProcessNetworkFrame(now, Stopwatch.Frequency, Quality,
                [new(42, StartToken, 100, 50, 99, 99) { LifetimeDomain = current.LifetimeDomain, ImagePath = old.ImagePath,
                    ExecutableUuid = Guid.Parse("11111111-1111-1111-1111-111111111111"), IsCurrent = false },
                 new(42, StartToken, 200, 100, 7, 8) { LifetimeDomain = current.LifetimeDomain, ImagePath = current.ImagePath,
                    ExecutableUuid = Guid.Parse("22222222-2222-2222-2222-222222222222"), IsCurrent = true }])
                { ObservationSessionId = Session, Owners = [old, current], IncompleteReasons = ProcessNetworkIncompleteReason.OwnershipUnavailable };
            return new CapturedFrame(new MonitorSample(DateTimeOffset.UtcNow, 20, [current], 0, MonotonicTimestamp: now)
            {
                IntervalSeconds = 0.01, IntervalCpuTicks = 100000,
                Resources = new() { NetworkId = "if-a", GpuId = "gpu-a", GpuName = "GPU", GpuEngine = "Device",
                    GpuThermals = MatchedGpu ? [new("gpu-a", "GPU", 60, null, null, null, null) { SensorGeneration = Generation, SensorId = "gpu" }] : [] }
            }) { ObservedNetwork = Options.Traffic ? network : null };
        }
        public void Reset() { }
        public void Dispose() => Disposed = true;
    }
}

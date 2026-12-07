using System.Diagnostics;
using System.Text.Json;
using MacMon.Mcp;
using MacMon.Runtime;
using MonCore.Headless;
using MonCore.MacOS;
using MonCore.Monitoring;
using NUnit.Framework;

namespace MacMon.Hosts.Tests;

[TestFixture]
public sealed class TargetedCaptureTests
{
    private string _folder = null!;
    private static readonly DateTimeOffset Start = new(2026, 12, 6, 12, 0, 0, TimeSpan.Zero);
    private static readonly Guid Context = Guid.NewGuid();
    private const string App = "/Applications/Runner.app/Contents/MacOS/Runner";
    private const string Job = "com.example.runner";
    [SetUp] public void Setup() { _folder = Path.Combine(Path.GetTempPath(), "MacMon scoped capture " + Guid.NewGuid()); Directory.CreateDirectory(_folder); }
    [TearDown] public void Cleanup() => Directory.Delete(_folder, true);
    private string PathFor(string name = "capture") => Path.Combine(_folder, name + ".mmincident");
    private MacRecordingOptions Options(string metric, string target) => new(PathFor(), 3, metric, 10, 1, 0, 0) { Target = target };

    [Test]
    public void ProcessPinNeverFollowsPidReuseOrAProcessMissingAtStart()
    {
        var target = new MacCaptureTarget(Options("ProcessCpu", "42").Validated());
        Assert.That(target.Evaluate(Frame(1, Process()), null).Value, Is.EqualTo(25));
        Assert.That(target.Evaluate(Frame(2, Process(token: 124)), null).Value, Is.Null);
        Assert.That(target.SelectedProcess!.Value.StartToken, Is.EqualTo(123));
        var missing = new MacCaptureTarget(Options("ProcessCpu", "42").Validated());
        missing.Evaluate(Frame(1), null);
        Assert.That(missing.Evaluate(Frame(2, Process()), null).Value, Is.Null);
        Assert.That(missing.Status, Is.EqualTo("notObserved"));
        var expected = new MacCaptureTarget((Options("ProcessCpu", "42") with
            { ExpectedStartToken = "124", ExpectedDomain = "UnixMicroseconds" }).Validated());
        Assert.That(expected.Evaluate(Frame(1, Process()), null).Value, Is.Null);
        Assert.That(expected.Status, Is.EqualTo("identityMismatch"));
    }

    [Test]
    public void AppNamesResolveToOneExactPathAndBundlesDoNotMatchSiblings()
    {
        var ambiguous = new MacCaptureTarget(Options("ApplicationCpu", "Runner").Validated());
        Assert.That(ambiguous.Evaluate(Frame(1, Process(), Process(43, path: "/other/Runner")), null).Value, Is.Null);
        var target = new MacCaptureTarget(Options("ApplicationCpu", "Runner").Validated());
        Assert.That(target.Evaluate(Frame(1, Process()), null).Value, Is.EqualTo(25));
        Assert.That(target.CapturedTarget, Is.EqualTo(App));
        Assert.That(target.Evaluate(Frame(2, Process(path: "/other/Runner")), null).Value, Is.Null);
        var bundle = new MacCaptureTarget(Options("ApplicationCpu", "/Applications/Runner.app").Validated());
        Assert.That(bundle.Evaluate(Frame(1, Process(), Process(43, path: "/Applications/Runner.app/Contents/MacOS/Helper"),
            Process(44, path: "/Applications/runner.app/Contents/MacOS/Runner"), Process(45, path: "/Applications/Runner.app.other/Contents/MacOS/Runner")), null).Value,
            Is.EqualTo(50));
    }

    [Test]
    public void ScopedMemoryIsResidentMiBAndMissingOrDuplicateMembersStayUnavailable()
    {
        var target = new MacCaptureTarget(Options("ApplicationMemory", App).Validated());
        Assert.That(target.Evaluate(Frame(1, Process(), Process(43)), null).Value, Is.EqualTo(4));
        Assert.That(target.Evaluate(Frame(2, Process(), Process(43) with { WorkingSetBytes = null }), null).Value, Is.Null);
        Assert.That(target.Evaluate(Frame(3, Process(), Process()), null).Value, Is.Null);
        Assert.That(target.Evaluate(Frame(4, Process() with { LifetimeDomain = ProcessLifetimeDomain.WindowsFileTime }), null).Value, Is.Null);
    }

    [Test]
    public void NetworkRulesJoinFullLifetimeAndExecPathAndNeverSubstituteMissingRates()
    {
        var process = Process(); var target = new MacCaptureTarget(Options("ApplicationNetwork", App).Validated());
        var frame = Frame(1, process);
        PublishedFrame With(ProcessNetworkFrame network) => frame with { Frame = frame.Frame with { ObservedNetwork = network } };
        var network = Traffic(process);
        Assert.That(target.Evaluate(With(network), null).Value, Is.EqualTo(4));
        var reading = network.Processes[0];
        foreach (var invalid in new[] { reading with { CreationTicks = 124 }, reading with { LifetimeDomain = ProcessLifetimeDomain.WindowsFileTime },
            reading with { ImagePath = "/other/Runner" }, reading with { IsCurrent = false }, reading with { ReceiveBytesPerSecond = null } })
            Assert.That(target.Evaluate(With(network with { Processes = [invalid] }), null).Value, Is.Null);
        Assert.That(target.Evaluate(With(network with { Quality = ProcessNetworkQuality.Unavailable }), null).Value, Is.Null);
        Assert.That(target.Evaluate(With(network with { ObservationSessionId = Guid.Empty }), null).Value, Is.Null);
        Assert.That(target.Evaluate(With(network with { Processes = [reading with { ReceiveBytesPerSecond = 0, SendBytesPerSecond = 0 }] }), null).Value, Is.Zero);
    }

    [Test]
    public void TrafficSessionChangesAndMissingCoverageBreakTheSustainedRun()
    {
        var options = Options("ApplicationNetwork", App) with { Threshold = 1, HoldSeconds = 2 };
        var target = new MacCaptureTarget(options); var buffer = new MacIncidentBuffer(options);
        var session = Guid.NewGuid();
        void Observe(int second, Guid id)
        {
            var frame = Frame(second + 1, Process());
            frame = frame with { Frame = frame.Frame with { ObservedNetwork = Traffic(Process()) with { ObservationSessionId = id } } };
            var reading = target.Evaluate(frame, null);
            buffer.Observe(frame, reading.Value, reading.Identity, target.SelectedProcess, target.CapturedTarget);
        }
        Observe(0, Context); Assert.That(buffer.Triggered, Is.False);
        Observe(1, session); Assert.That(buffer.Triggered, Is.False);
        Observe(2, session); Assert.That(buffer.Triggered, Is.True);
        var compacted = Frame(4, Process()); compacted = compacted with { Frame = compacted.Frame with { Full = compacted.Frame.Full with { CompactedProcesses = 1 } } };
        Assert.That(target.Evaluate(compacted, null).Value, Is.Null);
    }

    [Test]
    public void JobsRequireUniqueVerifiedHostFreshInventoryAndTheSameBootstrapContext()
    {
        var target = new MacCaptureTarget(Options("JobCpu", Job).Validated());
        var frame = Frame(1, Process(), Process(43) with { CpuPercent = 90 });
        var inventory = Jobs();
        Assert.That(target.Evaluate(frame, inventory).Value, Is.EqualTo(25), "Workers are excluded");
        var host = inventory.Jobs[0];
        foreach (var invalid in new[] { inventory with { Available = false }, inventory with { Truncated = true },
            inventory with { ContextToken = null }, inventory with { ContextToken = Guid.NewGuid() },
            inventory with { ObservedAtUtc = Start.AddSeconds(-15) }, inventory with { ObservedAtUtc = Start.AddSeconds(1) },
            inventory with { Jobs = [host with { Identity = null }] }, inventory with { Jobs = [host with { Pid = 43 }] },
            inventory with { Jobs = [host, host with { Label = "other" }] }, inventory with { Jobs = [host, host with { Pid = 43 }] } })
            Assert.That(target.Evaluate(frame, invalid).Value, Is.Null);
    }

    [Test]
    public async Task JobDiscoveryWithholdsUnsafeLabelsSharedHostsAndForeignContexts()
    {
        var context = new LaunchdContext(Context, 501, "Aqua");
        var foreign = new LaunchdContext(Guid.NewGuid(), 501, "Aqua");
        await using var monitor = new MacMonitor(() => throw new InvalidOperationException("Discovery must not sample"),
            _ => throw new NotSupportedException(), _ => Task.FromResult(new LaunchdSnapshot(Start, context,
            [new(new(context, "unsafe\u202e"), 42, 0, new(42, 123, ProcessLifetimeDomain.UnixMicroseconds)),
             new(new(context, "shared-one"), 43, 0, new(43, 124, ProcessLifetimeDomain.UnixMicroseconds)),
             new(new(context, "shared-two"), 43, 0, new(43, 124, ProcessLifetimeDomain.UnixMicroseconds)),
             new(new(foreign, "foreign"), 44, 0, new(44, 125, ProcessLifetimeDomain.UnixMicroseconds))])));
        var result = (MacJobs)(await monitor.JobsAsync("", 200, default, includeAll: true)).Data!;
        Assert.That(result.Jobs, Has.Count.EqualTo(3));
        Assert.That(result.Jobs.All(job => job.Identity is null), Is.True);
        Assert.That(result.ContextToken, Is.Not.Null);
        Assert.That(JsonSerializer.Serialize(result), Does.Not.Contain(Context.ToString()));
    }

    [Test]
    public async Task WatchContextBindingRejectsAChangedManagerEvenWhenTheReaderIdIsUnchanged()
    {
        var manager = "Aqua";
        await using var monitor = new MacMonitor(() => throw new InvalidOperationException(), _ => throw new NotSupportedException(), _ =>
        {
            var context = new LaunchdContext(Context, 501, manager);
            return Task.FromResult(new LaunchdSnapshot(Start, context,
                [new(new(context, Job), 42, 0, new(42, 123, ProcessLifetimeDomain.UnixMicroseconds))]));
        });
        var first = (MacJobs)(await monitor.JobsAsync("", 200, default)).Data!;
        var target = new MacCaptureTarget(Options("JobCpu", Job) with { ExpectedJobContext = first.ContextToken });
        Assert.That(target.Evaluate(Frame(1, Process()), first).Value, Is.EqualTo(25));
        manager = "Background";
        var changed = (MacJobs)(await monitor.JobsAsync("", 200, default)).Data!;
        Assert.That(changed.ContextToken, Is.Not.EqualTo(first.ContextToken));
        Assert.That(target.Evaluate(Frame(2, Process()), changed).Value, Is.Null);
    }

    [Test]
    public void JobRestartResetsHoldAndSavesThePeakFromItsVerifiedLifetime()
    {
        var options = Options("JobCpu", Job) with { HoldSeconds = 2 };
        var target = new MacCaptureTarget(options); var buffer = new MacIncidentBuffer(options);
        void Observe(int second, long token)
        {
            var frame = Frame(second + 1, Process(token: token));
            var jobs = Jobs(token) with { ObservedAtUtc = frame.Frame.Full.Timestamp };
            var reading = target.Evaluate(frame, jobs);
            buffer.Observe(frame, reading.Value, reading.Identity, target.SelectedProcess, target.CapturedTarget);
        }
        Observe(0, 123); Assert.That(buffer.Triggered, Is.False);
        Observe(1, 124); Assert.That(buffer.Triggered, Is.False);
        Observe(2, 124); Assert.That(buffer.Triggered, Is.True);
        var recording = buffer.Snapshot();
        Assert.That(recording.Trigger!.Process!.Value.StartToken, Is.EqualTo(124));
        Assert.That(recording.Trigger.Threshold, Is.EqualTo(10 * Environment.ProcessorCount));
        Assert.That(recording.Trigger.Value, Is.EqualTo(25 * Environment.ProcessorCount));
        Assert.That(MacIncidentMetric.Value(CaptureMetric.ServiceCpu, recording.Observations[recording.SelectedIndex].Sample, recording.Trigger), Is.EqualTo(25));
    }

    [Test]
    public async Task WatchPinningPreservesProcessIdentityAndAppResolutionAcrossCaptures()
    {
        var source = new Source(); await using var monitor = Monitor(source);
        var process = await monitor.PinRecordingTargetAsync(Options("ProcessCpu", "42"), default);
        Assert.That(process.ExpectedStartToken, Is.EqualTo("123"));
        var app = await monitor.PinRecordingTargetAsync(Options("ApplicationCpu", "Runner"), default);
        Assert.That(app.Target, Is.EqualTo(App));
        source.Token = 999;
        for (var i = 0; i < 100 && monitor.Runtime.ReadAfter(0).Last().Frame.Full.Processes[0].CreationTicks != 999; i++) await Task.Delay(10);
        var stale = await monitor.RecordAsync(process, default);
        Assert.That(stale.Status, Is.EqualTo("identityMismatch"));
        Assert.That(File.Exists(process.OutputPath), Is.False);
    }

    [Test]
    public async Task AllScopedMetricsProduceReadableIncidentsWithNativeUnitsAndHiddenTargets()
    {
        var metrics = new[] { "ProcessCpu", "ApplicationCpu", "ApplicationMemory", "ApplicationNetwork", "JobCpu", "JobMemory", "JobNetwork" };
        await Task.WhenAll(metrics.Select(async metric =>
        {
            var source = new Source(); await using var monitor = Monitor(source);
            monitor.Configure(new(Traffic: true));
            var target = metric.StartsWith("Job", StringComparison.Ordinal) ? Job : metric == "ProcessCpu" ? "42" : App;
            var options = new MacRecordingOptions(PathFor(metric), 3, metric, 0, 1, 0, 0) { Target = target };
            var result = await monitor.RecordAsync(options, default);
            Assert.That(result.Status, Is.EqualTo("ok"), metric);
            var saved = IncidentRecording.Load(options.OutputPath);
            Assert.That(saved.Trigger!.Metric, Is.EqualTo(options.SelectedMetric()));
            Assert.That(saved.Metric, Is.EqualTo(MacIncidentMetric.ResourceMetric(options.SelectedMetric())));
            await using var tools = new MacTools(monitor);
            var response = (await tools.ReadIncidentBundle(options.OutputPath)).StructuredContent!.Value;
            Assert.That(response.GetProperty("data").GetProperty("metric").GetString(), Is.EqualTo(metric));
            Assert.That(response.GetRawText(), Does.Not.Contain(App).And.Not.Contain(Job));
            var second = PathFor(metric + "-copy"); File.Copy(options.OutputPath, second);
            var comparison = (await tools.CompareIncidentBundles(options.OutputPath, second)).StructuredContent!.Value;
            Assert.That(comparison.GetProperty("status").GetString(), Is.EqualTo("ok"), metric);
            Assert.That(comparison.GetProperty("data").GetProperty("peakChange").GetDouble(), Is.Zero);
        }));
    }

    [Test]
    public async Task JobHoldsLongerThanInventoryRefreshDoNotResetOnAFutureDatedPoll()
    {
        // Several queued frames can predate one completed inventory poll.
        await using var monitor = Monitor(new Source(), TimeSpan.FromMilliseconds(250));
        var options = new MacRecordingOptions(PathFor(), 10, "JobMemory", 1, 6, 0, 0) { Target = Job };
        var result = await monitor.RecordAsync(options, default);
        Assert.That(result.Status, Is.EqualTo("ok"));
        Assert.That(IncidentRecording.Load(options.OutputPath).Trigger!.HoldSeconds, Is.EqualTo(6));
    }

    [Test]
    public async Task McpValidatesTargetAndIdentityContractsBeforeCreatingCollector()
    {
        var created = 0; await using var monitor = new MacMonitor(() => { created++; return new Source(); },
            _ => throw new NotSupportedException(), _ => throw new NotSupportedException());
        await using var tools = new MacTools(monitor);
        foreach (var query in new[] {
            tools.RecordIncident(PathFor(), metric: "ProcessCpu", threshold: 5),
            tools.RecordIncident(PathFor(), metric: "ProcessCpu", threshold: 5, target: "042"),
            tools.RecordIncident(PathFor(), metric: "ApplicationMemory", target: App),
            tools.RecordIncident(PathFor(), metric: "JobCpu", threshold: 101, target: Job),
            tools.RecordIncident(PathFor(), target: App),
            tools.RecordIncident(PathFor(), metric: "ProcessCpu", threshold: 5, target: "42", expectedStartToken: "123"),
            tools.RecordIncident(PathFor(), metric: "ProcessCpu", threshold: 5, target: "42", expectedStartToken: "123", expectedDomain: "WindowsFileTime"),
            tools.RecordIncident(PathFor(), metric: "ApplicationNetwork", threshold: 5, target: App),
            tools.StartIncidentWatch(_folder, "JobMemory", 5),
            tools.StartIncidentWatch(_folder, "JobNetwork", 5, target: Job) })
            Assert.That((await query).StructuredContent!.Value.GetProperty("status").GetString(), Is.EqualTo("invalidInput"));
        Assert.That(created, Is.Zero);
        Assert.That(Directory.GetFiles(_folder), Is.Empty);
    }

    [Test]
    public async Task McpProcessCaptureAndScopedWatchKeepTargetsOutOfPublicResponses()
    {
        await using var monitor = Monitor(new Source()); await using var tools = new MacTools(monitor);
        var mismatch = (await tools.RecordIncident(PathFor(), "ProcessCpu", 3, 0, target: "42", expectedStartToken: "999", expectedDomain: "UnixMicroseconds")).StructuredContent!.Value;
        Assert.That(mismatch.GetProperty("status").GetString(), Is.EqualTo("identityMismatch"));
        var response = (await tools.RecordIncident(PathFor(), "ProcessCpu", 3, 0, target: "42", expectedStartToken: "123", expectedDomain: "UnixMicroseconds")).StructuredContent!.Value;
        Assert.That(response.GetProperty("status").GetString(), Is.EqualTo("ok"));
        Assert.That(response.GetProperty("data").GetProperty("metric").GetString(), Is.EqualTo("ProcessCpu"));
        Assert.That(response.GetRawText(), Does.Not.Contain(App).And.Not.Contain(_folder));
        var started = (await tools.StartIncidentWatch(_folder, "ApplicationCpu", 100, holdSeconds: 1, maximumSeconds: 30, target: "Runner")).StructuredContent!.Value;
        Assert.That(started.GetProperty("status").GetString(), Is.EqualTo("ok"));
        var status = (await tools.GetIncidentWatchStatus()).StructuredContent!.Value;
        Assert.That(status.GetRawText(), Does.Not.Contain(App).And.Not.Contain("Runner"));
        await tools.StopIncidentWatch();
    }

    private static ProcessUsage Process(int pid = 42, long token = 123, string path = App) => new(pid, token, "Runner", 25, 2 * 1024 * 1024)
        { LifetimeDomain = ProcessLifetimeDomain.UnixMicroseconds, ImagePath = path, AppName = "Runner" };
    private static PublishedFrame Frame(int sequence, params ProcessUsage[] processes) => new(sequence,
        new(new MonitorSample(Start.AddSeconds(sequence - 1), 50, processes, 0, MonotonicTimestamp: Stopwatch.Frequency * (long)sequence)
            { IntervalSeconds = 1 }), Stopwatch.Frequency * (long)sequence, null, "disabled", Guid.Empty);
    private static MacJobs Jobs(long token = 123) => new(Start, "Caller bootstrap", 501, "Aqua", true,
        [new(Job, 42, 0, new(42, token.ToString(System.Globalization.CultureInfo.InvariantCulture), "UnixMicroseconds"))], false) { ContextToken = Context };
    private static ProcessNetworkFrame Traffic(ProcessUsage process) => new(1, 1, ProcessNetworkQuality.Provisional,
        [new(process.ProcessId, process.CreationTicks, 100, 20, 500000, 250000)
            { LifetimeDomain = process.LifetimeDomain, ImagePath = process.ImagePath, IsCurrent = true }])
        { ObservationSessionId = Context, Owners = [process] };
    private static MacMonitor Monitor(Source source, TimeSpan? jobPollLead = null) => new(() => source, _ => throw new NotSupportedException(),
        _ => Task.FromResult(new LaunchdSnapshot(DateTimeOffset.UtcNow + (jobPollLead ?? TimeSpan.Zero), new(Context, 501, "Aqua"),
            [new(new(new(Context, 501, "Aqua"), Job), 42, 0, new(42, source.Token, ProcessLifetimeDomain.UnixMicroseconds))])),
        interval: TimeSpan.FromMilliseconds(10));
    private sealed class Source : IFrameSource
    {
        public long Token = 123;
        private long _previous;
        public CapturedFrame Capture(SamplingOptions options)
        {
            var process = Process(token: Volatile.Read(ref Token));
            var now = Stopwatch.GetTimestamp();
            // Sustained holds count observed coverage, including slower CI timer delivery.
            var interval = _previous == 0 ? .01 : Stopwatch.GetElapsedTime(_previous, now).TotalSeconds;
            _previous = now;
            return new(new MonitorSample(DateTimeOffset.UtcNow, 50, [process], 0, MonotonicTimestamp: now)
                { IntervalSeconds = interval }) { ObservedNetwork = Traffic(process) };
        }
        public void Reset() { }
        public void Dispose() { }
    }
}

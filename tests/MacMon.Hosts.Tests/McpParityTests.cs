using System.Diagnostics;
using System.Text.Json;
using MacMon.Mcp;
using MacMon.Runtime;
using MonCore.MacOS;
using MonCore.Monitoring;
using NUnit.Framework;

namespace MacMon.Hosts.Tests;

[TestFixture]
public sealed class McpParityTests
{
    private string _folder = null!;
    [SetUp] public void Setup() { _folder = Path.Combine(Path.GetTempPath(), "MacMon MCP parity " + Guid.NewGuid()); Directory.CreateDirectory(_folder); }
    [TearDown] public void Cleanup() => Directory.Delete(_folder, true);
    private string Destination => Path.Combine(_folder, "capture.mmincident");
    private static MacMonitor Monitor(Func<IFrameSource>? source = null) => new(source ?? (() => new Source()),
        _ => throw new NotSupportedException(), _ => throw new NotSupportedException(), interval: TimeSpan.FromMilliseconds(5));

    [Test]
    public async Task RetainedHistoryDoesNotCreateCollectorAndValidatesLifetimeAsAWhole()
    {
        var created = 0;
        await using var monitor = Monitor(() => { created++; return new Source(); });
        await using var tools = new MacTools(monitor);
        Assert.That((await tools.GetPerformanceHistory()).StructuredContent!.Value.GetProperty("status").GetString(), Is.EqualTo("notObserved"));
        foreach (var query in new[] { tools.GetPerformanceHistory(pid: 42), tools.GetPerformanceHistory(expectedStartToken: "123"),
            tools.GetPerformanceHistory(pid: 42, expectedStartToken: "123", expectedDomain: "WindowsFileTime"),
            tools.GetPerformanceHistory(seconds: 121), tools.GetPerformanceHistory(sort: "gpu"),
            tools.GetPerformanceHistory(endUtc: DateTimeOffset.MinValue), tools.GetPerformanceHistory(top: 21) })
            Assert.That((await query).StructuredContent!.Value.GetProperty("status").GetString(), Is.EqualTo("invalidInput"));
        Assert.That(created, Is.Zero);
    }

    [Test]
    public async Task RetainedHistoryPinsFullLifetimeAndKeepsMacMeasurementsAndCapacity()
    {
        var source = new Source();
        await using var monitor = Monitor(() => source); await using var tools = new MacTools(monitor);
        await using (var lease = await monitor.Runtime.AcquireAsync(default))
        {
            await monitor.Runtime.CurrentAsync(default);
            await WaitUntil(() => monitor.Runtime.ReadAfter(0).Length >= 120);
            source.Token = 999;
            await WaitUntil(() => monitor.Runtime.ReadAfter(0).Last().Frame.Full.Processes[0].CreationTicks == 999);
        }
        var result = (await tools.GetPerformanceHistory(pid: 42, expectedStartToken: "123", expectedDomain: "UnixMicroseconds", top: 1)).StructuredContent!.Value;
        var points = result.GetProperty("data").GetProperty("points").EnumerateArray().ToArray();
        Assert.That(points, Has.Length.EqualTo(120));
        Assert.That(points.Any(p => p.GetProperty("processes").GetArrayLength() == 1), Is.True);
        Assert.That(points.Any(p => p.GetProperty("processes").GetArrayLength() == 0), Is.True);
        Assert.That(points.SelectMany(p => p.GetProperty("processes").EnumerateArray())
            .All(p => p.GetProperty("identity").GetProperty("startToken").GetString() == "123"), Is.True);
        Assert.That(points[0].GetProperty("resources").GetProperty("gpuDevicePercent").GetDouble(), Is.EqualTo(15));
        Assert.That(result.GetRawText(), Does.Not.Contain("private/path"));
        var absent = (await tools.GetPerformanceHistory(pid: 42, expectedStartToken: "124", expectedDomain: "UnixMicroseconds")).StructuredContent!.Value;
        Assert.That(absent.GetProperty("status").GetString(), Is.EqualTo("notObserved"));
        Assert.That(absent.GetProperty("data").GetProperty("points").GetArrayLength(), Is.EqualTo(120));
    }

    [Test]
    public async Task RetainedHistoryReportsContributorTruncationBelowTheResponseBudget()
    {
        await using var monitor = Monitor(() => new Source(3));
        await using var tools = new MacTools(monitor);
        await using var lease = await monitor.Runtime.AcquireAsync(default);
        await monitor.Runtime.CurrentAsync(default);
        foreach (var (top, pid, truncated) in new (int Top, int? Pid, bool Truncated)[]
            { (1, null, true), (3, null, false), (1, 42, false), (1, 99, false) })
        {
            var result = await tools.GetPerformanceHistory(top: top, pid: pid,
                expectedStartToken: pid.HasValue ? "123" : null,
                expectedDomain: pid.HasValue ? "UnixMicroseconds" : null);
            Assert.That(JsonSerializer.SerializeToUtf8Bytes(result, MacTools.Json).Length, Is.LessThan(256 * 1024));
            var envelope = result.StructuredContent!.Value;
            var points = envelope.GetProperty("data").GetProperty("points").EnumerateArray().ToArray();
            Assert.That(points, Is.Not.Empty);
            Assert.That(points.Any(point => point.GetProperty("processesTruncated").GetBoolean()), Is.EqualTo(truncated));
            Assert.That(envelope.GetProperty("truncated").GetBoolean(), Is.EqualTo(truncated));
        }
    }

    [Test]
    public async Task RetainedHistoryBudgetTrimsContributorsWithoutDroppingTimestamps()
    {
        await using var monitor = Monitor(() => new Source(20, new string('測', 512))); await using var tools = new MacTools(monitor);
        await using var lease = await monitor.Runtime.AcquireAsync(default); await monitor.Runtime.CurrentAsync(default);
        await WaitUntil(() => monitor.Runtime.ReadAfter(0).Length >= 120);
        var result = await tools.GetPerformanceHistory(top: 20);
        Assert.That(JsonSerializer.SerializeToUtf8Bytes(result, MacTools.Json).Length, Is.LessThanOrEqualTo(256 * 1024));
        var envelope = result.StructuredContent!.Value;
        Assert.That(envelope.GetProperty("truncated").GetBoolean(), Is.True);
        Assert.That(envelope.GetProperty("data").GetProperty("points").GetArrayLength(), Is.EqualTo(120));
        Assert.That(envelope.GetProperty("data").GetProperty("points")[0].GetProperty("processesTruncated").GetBoolean(), Is.True);
    }

    [Test]
    public async Task McpRecordingWritesNewPrivateEvidenceAndNeverReturnsItsAbsolutePath()
    {
        await using var monitor = Monitor(); await using var tools = new MacTools(monitor);
        var recorded = (await tools.RecordIncident(Destination, durationSeconds: 1)).StructuredContent!.Value;
        Assert.That(recorded.GetProperty("status").GetString(), Is.EqualTo("ok"));
        Assert.That(recorded.GetRawText(), Does.Not.Contain(_folder).And.Not.Contain("private/path"));
        var recording = IncidentRecording.Load(Destination);
        Assert.That(recording.Observations.Length, Is.GreaterThan(1));
        Assert.That(recording.Observations[recording.SelectedIndex].Sample.TotalCpuPercent, Is.EqualTo(75));
        if (!OperatingSystem.IsWindows()) Assert.That(File.GetUnixFileMode(Destination), Is.EqualTo(UnixFileMode.UserRead | UnixFileMode.UserWrite));
        var bytes = File.ReadAllBytes(Destination);
        Assert.That((await tools.RecordIncident(Destination, durationSeconds: 1)).StructuredContent!.Value.GetProperty("status").GetString(), Is.EqualTo("unavailable"));
        Assert.That(File.ReadAllBytes(Destination), Is.EqualTo(bytes));
        Assert.That((await tools.ReadIncidentBundle(Destination)).StructuredContent!.Value.GetProperty("status").GetString(), Is.EqualTo("ok"));
    }

    [Test]
    public async Task RecordingRejectsInvalidRequestsBeforeSamplingAndNoTriggerOrCancellationCreatesNoIncident()
    {
        var created = 0; await using var monitor = Monitor(() => { created++; return new Source(); }); await using var tools = new MacTools(monitor);
        foreach (var query in new[] { tools.RecordIncident("relative.mmincident"), tools.RecordIncident(Destination, durationSeconds: 301),
            tools.RecordIncident(Destination, threshold: double.NaN), tools.RecordIncident(Destination, holdSeconds: 2),
            tools.RecordIncident(Destination, metric: "ApplicationCpu"), tools.RecordIncident(Destination, durationSeconds: 1, threshold: 10, holdSeconds: 2) })
            Assert.That((await query).StructuredContent!.Value.GetProperty("status").GetString(), Is.EqualTo("invalidInput"));
        Assert.That(created, Is.Zero);
        var noTrigger = await tools.RecordIncident(Destination, durationSeconds: 1, threshold: 100);
        Assert.That(noTrigger.StructuredContent!.Value.GetProperty("status").GetString(), Is.EqualTo("notTriggered"));
        Assert.That(File.Exists(Destination), Is.False);
        using var cancel = new CancellationTokenSource(100);
        Assert.CatchAsync<OperationCanceledException>(() => tools.RecordIncident(Destination, cancellationToken: cancel.Token));
        Assert.That(File.Exists(Destination), Is.False);
        Assert.That(Directory.GetDirectories(_folder, ".macmon-recording-*"), Is.Empty);
    }

    [Test]
    public async Task WatchPersistsAcrossCallsRejectsSecondWatchAndDiscardsStoppedCapture()
    {
        await using var monitor = Monitor(); await using var tools = new MacTools(monitor);
        var started = await tools.StartIncidentWatch(_folder, "Cpu", 100, holdSeconds: 1, maximumSeconds: 30);
        Assert.That(started.StructuredContent!.Value.GetProperty("data").GetProperty("status").GetString(), Is.EqualTo("running"));
        var busy = await tools.StartIncidentWatch(_folder, "Cpu", 100, holdSeconds: 1, maximumSeconds: 30);
        Assert.That(busy.StructuredContent!.Value.GetProperty("status").GetString(), Is.EqualTo("busy"));
        var status = (await tools.GetIncidentWatchStatus()).StructuredContent!.Value;
        Assert.That(status.GetRawText(), Does.Not.Contain(_folder));
        Assert.That(status.GetProperty("data").GetProperty("status").GetString(), Is.EqualTo("running"));
        var stopped = (await tools.StopIncidentWatch()).StructuredContent!.Value;
        Assert.That(stopped.GetProperty("data").GetProperty("status").GetString(), Is.EqualTo("stopped"));
        Assert.That(Directory.GetFiles(_folder, "*.mmincident"), Is.Empty);
        await tools.StartIncidentWatch(_folder, "Cpu", 100, holdSeconds: 1, maximumSeconds: 1);
        await WaitUntil(async () => (await tools.GetIncidentWatchStatus()).StructuredContent!.Value.GetProperty("data").GetProperty("status").GetString() != "running");
        Assert.That((await tools.GetIncidentWatchStatus()).StructuredContent!.Value.GetProperty("data").GetProperty("status").GetString(), Is.EqualTo("completed"));
    }

    [Test]
    public async Task WatchSavesBoundedCapturesAndDisposalStopsPendingWork()
    {
        await using var monitor = Monitor(); await using var tools = new MacTools(monitor);
        await tools.StartIncidentWatch(_folder, "Cpu", 10, holdSeconds: 1, maximumSeconds: 30, maxCaptures: 1);
        await WaitUntil(async () => (await tools.GetIncidentWatchStatus()).StructuredContent!.Value.GetProperty("data").GetProperty("status").GetString() != "running");
        var state = (await tools.GetIncidentWatchStatus()).StructuredContent!.Value.GetProperty("data");
        Assert.That(state.GetProperty("status").GetString(), Is.EqualTo("completed"));
        Assert.That(state.GetProperty("savedCount").GetInt32(), Is.EqualTo(1));
        var file = Path.Combine(_folder, state.GetProperty("lastFileName").GetString()!);
        Assert.That(IncidentRecording.Load(file).Trigger, Is.Not.Null);
        await tools.StartIncidentWatch(_folder, "Cpu", 100, holdSeconds: 1, maximumSeconds: 30);
        await tools.DisposeAsync();
        Assert.That((await tools.GetIncidentWatchStatus()).StructuredContent!.Value.GetProperty("data").GetProperty("status").GetString(), Is.EqualTo("stopped"));
        Assert.That(Directory.GetFiles(_folder, "*.mmincident"), Has.Length.EqualTo(1));
    }

    private static Task WaitUntil(Func<bool> ready) => WaitUntil(() => Task.FromResult(ready()));
    private static async Task WaitUntil(Func<Task<bool>> ready)
    {
        for (var i = 0; i < 5000; i++) { if (await ready()) return; await Task.Delay(5); }
        Assert.Fail("Timed out waiting for bounded host work.");
    }

    private sealed class Source(int processes = 1, string name = "worker") : IFrameSource
    {
        private int _sequence;
        public long Token = 123;
        public CapturedFrame Capture(SamplingOptions options)
        {
            var i = Interlocked.Increment(ref _sequence);
            // Repeat the peak so scheduler delays during warmup cannot consume the only peak.
            return new(new MonitorSample(DateTimeOffset.UtcNow, i % 10 == 2 ? 75 : 25,
                Enumerable.Range(0, processes).Select(p => new ProcessUsage(42 + p, Volatile.Read(ref Token), name, 25, 4096)
                { LifetimeDomain = ProcessLifetimeDomain.UnixMicroseconds, ImagePath = "/private/path/worker", ThreadCount = 2 }).ToArray(), 0,
                MonotonicTimestamp: Stopwatch.GetTimestamp())
                { IntervalSeconds = .005, IntervalCpuTicks = 50000,
                    Resources = new() { GpuPercent = 15, DiskActivePercent = 3 } });
        }
        public void Reset() { }
        public void Dispose() { }
    }
}

using System.Diagnostics;
using System.Text.Json;
using MacMon.Cli;
using MacMon.Runtime;
using MonCore.Headless;
using MonCore.MacOS;
using MonCore.Monitoring;
using NUnit.Framework;

namespace MacMon.Hosts.Tests;

[TestFixture]
public sealed class RecordingTests
{
    private string _folder = null!;
    private static readonly DateTimeOffset Start = new(2026, 12, 6, 12, 0, 0, TimeSpan.Zero);
    [SetUp] public void Setup() { _folder = Path.Combine(Path.GetTempPath(), "MacMon recording " + Guid.NewGuid()); Directory.CreateDirectory(_folder); }
    [TearDown] public void Cleanup() => Directory.Delete(_folder, true);
    private string FilePath => Path.Combine(_folder, "test.mmincident");
    private static MacMonitor Monitor(Func<IFrameSource>? source = null, MacEvidence? evidence = null) => new(source ?? (() => new Source()),
        _ => throw new NotSupportedException(), _ => throw new NotSupportedException(), interval: TimeSpan.FromMilliseconds(20), evidence: evidence);

    [Test]
    public async Task BoundedCliRecordingProducesReadablePrivateMacEvidenceAndCanBeExported()
    {
        var output = new StringWriter(); var sources = 0;
        var exit = await CliCommand.Create(() => Monitor(() => { sources++; return new Source(); }), output, new StringWriter())
            .Parse(["record", "--duration", "1", "--output", FilePath, "--format", "json"]).InvokeAsync();
        Assert.That(exit, Is.Zero); Assert.That(sources, Is.EqualTo(1));
        using var report = JsonDocument.Parse(output.ToString());
        Assert.That(report.RootElement.GetProperty("data").GetProperty("observations").GetInt32(), Is.GreaterThan(1));
        var recording = IncidentRecording.Load(FilePath);
        Assert.That(recording.Observations.All(frame => frame.Sample.Processes.Single().LifetimeDomain == ProcessLifetimeDomain.UnixMicroseconds), Is.True);
        Assert.That(recording.WindowsEvents.Coverage.All(row => row.Status == IncidentEventCoverageStatus.Unknown), Is.True);
        Assert.That(report.RootElement.GetRawText(), Does.Not.Contain("private/path"));
        if (!OperatingSystem.IsWindows()) Assert.That(File.GetUnixFileMode(FilePath), Is.EqualTo(UnixFileMode.UserRead | UnixFileMode.UserWrite));
        await using var monitor = Monitor(() => throw new InvalidOperationException("Saved evidence must not collect"));
        Assert.That((await monitor.Archives.IncidentAsync(FilePath, 0, 20, 10, default)).Status, Is.EqualTo("ok"));
        var csv = Path.Combine(_folder, "export.csv");
        exit = await CliCommand.Create(() => Monitor(() => throw new InvalidOperationException()), new StringWriter(), new StringWriter())
            .Parse(["export", "--source", "incident", "--file", FilePath, "--kind", "processes", "--output", csv]).InvokeAsync();
        Assert.That(exit, Is.Zero); Assert.That(File.ReadAllText(csv), Does.Contain("UnixMicroseconds").And.Not.Contain("private/path"));
    }

    [Test]
    public async Task InvalidOptionsExistingFilesAndDestinationLocksFailBeforeSampling()
    {
        var created = 0;
        await using var monitor = Monitor(() => { created++; return new Source(); });
        Assert.ThrowsAsync<ArgumentException>(() => monitor.RecordAsync(new(FilePath, 0), default));
        Assert.ThrowsAsync<ArgumentException>(() => monitor.RecordAsync(new(FilePath, Metric: "Process"), default));
        Assert.ThrowsAsync<ArgumentException>(() => monitor.RecordAsync(new(FilePath, Threshold: double.NaN), default));
        File.WriteAllText(FilePath, "keep");
        Assert.ThrowsAsync<IOException>(() => monitor.RecordAsync(new(FilePath), default));
        Assert.That(File.ReadAllText(FilePath), Is.EqualTo("keep"));
        using var held = new FileStream(FilePath + ".record.lock", FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
        Assert.ThrowsAsync<IOException>(() => monitor.RecordAsync(new(FilePath, Overwrite: true), default));
        Assert.That(created, Is.Zero);
    }

    [Test]
    public async Task ExistingCompanionIsRejectedBeforeSampling()
    {
        var companion = FilePath + MacCliEvidence.Suffix;
        File.WriteAllText(companion, "independent evidence");
        var created = 0;
        await using var monitor = Monitor(() => { created++; return new Source(); });
        Assert.ThrowsAsync<IOException>(() => monitor.RecordAsync(new(FilePath, 1), default));
        Assert.That(created, Is.Zero);
        Assert.That(File.ReadAllText(companion), Is.EqualTo("independent evidence"));
        Assert.That(File.Exists(FilePath), Is.False);
        Assert.That(Directory.GetDirectories(_folder), Is.Empty);
    }

    [Test]
    public async Task CompanionCreatedDuringCollectionIsPreserved()
    {
        var companion = FilePath + MacCliEvidence.Suffix;
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var monitor = Monitor(() => new Source(() => entered.TrySetResult()));
        var pending = monitor.RecordAsync(new(FilePath, 1), default);
        await entered.Task;
        File.WriteAllText(companion, "independent evidence");
        Assert.ThrowsAsync<IOException>(async () => await pending);
        Assert.That(File.ReadAllText(companion), Is.EqualTo("independent evidence"));
        Assert.That(File.Exists(FilePath), Is.False);
        Assert.That(Directory.GetDirectories(_folder), Is.Empty);
    }

    [Test]
    public async Task ExplicitOverwriteReplacesTheIncidentAndItsCompanion()
    {
        File.WriteAllText(FilePath, "old incident");
        var companion = FilePath + MacCliEvidence.Suffix;
        File.WriteAllText(companion, "old companion");
        await using var monitor = Monitor();
        var result = await monitor.RecordAsync(new(FilePath, 1, Overwrite: true), default);
        Assert.That(result.Status, Is.EqualTo("ok"));
        Assert.That(IncidentRecording.Load(FilePath).Observations, Is.Not.Empty);
        Assert.That(MacCliEvidence.Read(companion, MacRecordingFiles.Revision(FilePath)!, default), Is.Not.Null);
        Assert.That(Directory.GetDirectories(_folder), Is.Empty);
    }

    [Test]
    public async Task TimeoutAndCancellationPreserveExistingEvidenceAndCleanStaging()
    {
        File.WriteAllText(FilePath, "keep");
        await using var monitor = Monitor();
        var timeout = await monitor.RecordAsync(new(FilePath, 1, Threshold: 100, HoldSeconds: 1, AfterSeconds: 0, Overwrite: true), default);
        Assert.That(timeout.Status, Is.EqualTo("notTriggered")); Assert.That(File.ReadAllText(FilePath), Is.EqualTo("keep"));
        using var cancel = new CancellationTokenSource(TimeSpan.FromMilliseconds(150));
        Assert.CatchAsync<OperationCanceledException>(() => monitor.RecordAsync(new(FilePath, 10, Overwrite: true), cancel.Token));
        Assert.That(File.ReadAllText(FilePath), Is.EqualTo("keep"));
        Assert.That(Directory.GetDirectories(_folder, ".macmon-recording-*"), Is.Empty);
    }

    [Test]
    public async Task OverwriteDetectsChangesMadeDuringCollection()
    {
        File.WriteAllText(FilePath, "old"); var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var monitor = Monitor(() => new Source(() => entered.TrySetResult()));
        var pending = monitor.RecordAsync(new(FilePath, 1, Overwrite: true), default);
        await entered.Task; File.WriteAllText(FilePath, "new independent evidence");
        Assert.ThrowsAsync<IOException>(async () => await pending);
        Assert.That(File.ReadAllText(FilePath), Is.EqualTo("new independent evidence"));
        Assert.That(Directory.GetDirectories(_folder, ".macmon-recording-*"), Is.Empty);
    }

    [Test]
    public void TriggerUsesElapsedObservedTimeKeepsPeakAndBreaksOnUnknownGapsOrDeviceChanges()
    {
        var buffer = new MacIncidentBuffer(new(FilePath, Metric: "Cpu", Threshold: 50, HoldSeconds: 2, BeforeSeconds: 0, AfterSeconds: 1));
        buffer.Observe(Frame(1, 0, cpu: 90)); Assert.That(buffer.Triggered, Is.False);
        buffer.Observe(Frame(2, 1, cpu: 60)); Assert.That(buffer.Triggered, Is.True);
        buffer.Observe(Frame(3, 2, cpu: 20));
        var saved = buffer.Snapshot();
        Assert.That(saved.Observations[saved.SelectedIndex].Sample.TotalCpuPercent, Is.EqualTo(90));
        Assert.That(saved.Trigger!.Value, Is.EqualTo(90)); Assert.That(saved.Trigger.HoldSeconds, Is.EqualTo(2));
        Assert.That(saved.Observations[0].Sample.Timestamp, Is.EqualTo(Start)); // exact peak survives pre-buffer rollover
        var unknown = new MacIncidentBuffer(new(FilePath, Threshold: 50, HoldSeconds: 2));
        unknown.Observe(Frame(1, 0, 90)); unknown.Observe(Frame(2, 1, null)); unknown.Observe(Frame(3, 2, 90));
        Assert.That(unknown.Triggered, Is.False);
        unknown.Observe(Frame(5, 3, 90)); Assert.That(unknown.Triggered, Is.False); // missing publication is a gap
        unknown.Observe(Frame(6, 4, 90)); unknown.Observe(Frame(7, 5, 90)); Assert.That(unknown.Triggered, Is.True);
        var fast = new MacIncidentBuffer(new(FilePath, Threshold: 50, HoldSeconds: 1));
        for (var i = 0; i < 10; i++) fast.Observe(Frame(i + 1, i / 100d, 90, interval: .01));
        Assert.That(fast.Triggered, Is.False); // samples are not seconds
        var disk = new MacIncidentBuffer(new(FilePath, Metric: "PrimaryDisk", Threshold: 50, HoldSeconds: 2));
        disk.Observe(Frame(1, 0) with { Frame = new(Sample(0) with { Resources = new() { DiskName = "A", DiskActivePercent = 90 } }) });
        disk.Observe(Frame(2, 1) with { Frame = new(Sample(1) with { Resources = new() { DiskName = "B", DiskActivePercent = 90 } }) });
        Assert.That(disk.Triggered, Is.False);
    }

    [Test]
    public void TrafficRetainsSourceTotalsQualityAndSessionWithoutEndpointFlowsOrRebaselining()
    {
        var sample = Sample(0); var process = sample.Processes.Single(); var session = Guid.NewGuid();
        var network = new ProcessNetworkFrame(10, 100, ProcessNetworkQuality.Provisional | ProcessNetworkQuality.Incomplete,
            [new(process.ProcessId, process.CreationTicks, 12345, 6789, null, null) { LifetimeDomain = ProcessLifetimeDomain.UnixMicroseconds }])
            { ObservationSessionId = session, Owners = [process], IncompleteReasons = ProcessNetworkIncompleteReason.NativeLoss, FlowTrafficSupported = true };
        var buffer = new MacIncidentBuffer(new(FilePath));
        buffer.Observe(Frame(1, 0) with { Frame = new(sample) { ObservedNetwork = network } });
        var frozen = buffer.Snapshot().Observations[0];
        Assert.That(frozen.Owners.Single().Identity, Is.EqualTo(process.Identity));
        var observed = frozen.Network!;
        Assert.That(observed.ObservationSessionId, Is.EqualTo(session));
        Assert.That(observed.Processes[0].ReceivedBytes, Is.EqualTo(12345));
        Assert.That(observed.Processes[0].ReceiveBytesPerSecond, Is.Null);
        Assert.That(observed.Quality.HasFlag(ProcessNetworkQuality.Incomplete), Is.True);
        Assert.That(observed.IncompleteReasons, Is.EqualTo(ProcessNetworkIncompleteReason.NativeLoss));
        Assert.That(observed.Flows, Is.Empty); Assert.That(observed.FlowTrafficSupported, Is.False);
    }

    [Test]
    public void BufferBoundsAndCollectorFailureGapsRemainExplicit()
    {
        var buffer = new MacIncidentBuffer(new(FilePath));
        for (var i = 0; i < 3605; i++) buffer.Observe(Frame(i + 1, i));
        Assert.That(buffer.Count, Is.EqualTo(3600)); Assert.That(buffer.Limited, Is.True);
        var failure = Frame(3606, 3605) with { Frame = new(Sample(3605) with { MonotonicTimestamp = 0, TotalCpuPercent = null, IsGap = true }, Error: SamplingError.CpuUnavailable) };
        buffer.Observe(failure);
        Assert.That(buffer.Snapshot().Observations[^1].Sample.IsGap, Is.True);
    }

    [Test]
    public async Task OptionalEventsSaveExplicitCoverageAndAreNeverQueriedByDefault()
    {
        var reads = 0;
        var evidence = new MacEvidence((_, _, _) => { reads++; return Task.FromResult(new IncidentEventResult([], [new("Application", IncidentEventCoverageStatus.Unreadable), new("System", IncidentEventCoverageStatus.TimedOut)], true)); });
        await using var monitor = Monitor(evidence: evidence);
        var result = await monitor.RecordAsync(new(FilePath, 1, IncludeEvents: true), default);
        Assert.That(result.Status, Is.EqualTo("ok")); Assert.That(reads, Is.EqualTo(1));
        var saved = IncidentRecording.Load(FilePath); Assert.That(saved.WindowsEvents.LimitReached, Is.True);
        Assert.That(saved.WindowsEvents.Coverage[1].Status, Is.EqualTo(IncidentEventCoverageStatus.TimedOut));
    }

    [Test]
    public async Task WatchRecordingIsOptInAndCannotBeRestoredFromPreferences()
    {
        WatchOptions? options = null;
        var root = CliCommand.Create(output: new StringWriter(), error: new StringWriter(), runWatch: (next, _) => { options = next; return Task.FromResult(0); });
        var folder = Path.Combine(_folder, "recordings");
        Assert.That(await root.Parse(["watch", "--no-settings", "--record-directory", folder, "--record-retention", "30", "--checkpoint-interval", "1"]).InvokeAsync(), Is.Zero);
        Assert.That(options!.Recording, Is.EqualTo(new MacWatchRecordingOptions(folder, 30, 1)));
        Assert.That(JsonSerializer.Serialize(new WatchState(options).CapturePreferences()), Does.Not.Contain("Recording"));
        Assert.That(await root.Parse(["watch", "--no-settings", "--record-retention", "30"]).InvokeAsync(), Is.Not.Zero);
        Assert.That(Directory.Exists(folder), Is.False); // parser/callback creates no data directories
    }

    [Test]
    public async Task WatchRecordingOwnsItsDirectoryAndRejectsBusyUnownedInvalidOrFutureEvidenceBeforeSampling()
    {
        var created = 0; await using var monitor = Monitor(() => { created++; return new Source(); });
        var folder = Path.Combine(_folder, "owned");
        await using (var first = await MacWatchRecorder.OpenAsync(monitor, new(folder), default))
            Assert.ThrowsAsync<IOException>(async () => await MacWatchRecorder.OpenAsync(monitor, new(folder), default));
        Assert.That(File.Exists(Path.Combine(folder, MacWatchRecorder.HistoryName)), Is.False);
        File.WriteAllText(Path.Combine(folder, MacWatchRecorder.HistoryName), "preserve invalid");
        Assert.CatchAsync<Exception>(async () => await MacWatchRecorder.OpenAsync(monitor, new(folder), default));
        Assert.That(File.ReadAllText(Path.Combine(folder, MacWatchRecorder.HistoryName)), Is.EqualTo("preserve invalid"));
        var foreign = Path.Combine(_folder, "unowned"); Directory.CreateDirectory(foreign); File.WriteAllText(Path.Combine(foreign, "user.txt"), "keep");
        Assert.ThrowsAsync<IOException>(async () => await MacWatchRecorder.OpenAsync(monitor, new(foreign), default));
        Assert.That(Directory.GetFiles(foreign), Has.Length.EqualTo(1)); Assert.That(created, Is.Zero);
        Assert.Throws<ArgumentException>(() => new MacWatchRecordingOptions(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Library", "Application Support", "MacMon")).Validated());
    }

    [Test]
    public async Task WatchCheckpointsResumeCommittedHistoryAndTrendsOnOneSamplerWhileTheDisplayIsPaused()
    {
        var created = 0; var folder = Path.Combine(_folder, "recordings");
        await using var monitor = Monitor(() => { created++; return new Source(); });
        await using var lease = await monitor.Runtime.AcquireAsync(default);
        var recorder = await MacWatchRecorder.OpenAsync(monitor, new(folder, 30, 1), default); recorder.Start();
        await Task.Delay(1250);
        Assert.That(File.Exists(recorder.HistoryPath), Is.True);
        var state = new WatchState(new()); state.Handle(new(' ', ConsoleKey.Spacebar, false, false, false), 5);
        var view = new InteractiveWatch.WatchView(monitor, state, false, recorder);
        var before = recorder.Observations; await Task.Delay(150); Assert.That(view.Poll(default), Is.False);
        await recorder.DisposeAsync();
        Assert.That(recorder.Failure, Is.Null); Assert.That(recorder.Observations, Is.GreaterThan(before)); Assert.That(created, Is.EqualTo(1));
        MacHistoryArchive first;
        using (var file = File.OpenRead(recorder.HistoryPath)) first = MacHistoryStore.ReadArchive(file);
        Assert.That(first.Entries[0].Sample.IsGap, Is.True);
        var firstCount = first.Entries.Count;
        await using var resumedMonitor = Monitor();
        var resumed = await MacWatchRecorder.OpenAsync(resumedMonitor, new(folder, 30, 1), default); resumed.Start(); await Task.Delay(200); await resumed.DisposeAsync();
        Assert.That(resumed.Failure, Is.Null);
        using (var file = File.OpenRead(resumed.HistoryPath)) Assert.That(MacHistoryStore.ReadArchive(file).Entries.Count, Is.GreaterThan(firstCount));
        var trends = await ResourceTrendArchive.LoadAsync(resumed.TrendsPath);
        Assert.That(trends.Snapshot().Buckets, Is.Not.Empty);
        if (!OperatingSystem.IsWindows()) Assert.That(File.GetUnixFileMode(resumed.HistoryPath), Is.EqualTo(UnixFileMode.UserRead | UnixFileMode.UserWrite));
    }

    [Test]
    public void ProcessEntryBudgetEvictsWholeObservationsInsteadOfInventingPartialRows()
    {
        var processes = Enumerable.Range(1, 200).Select(id => new ProcessUsage(id, id, "worker", .1, 1)
            { LifetimeDomain = ProcessLifetimeDomain.UnixMicroseconds }).ToArray();
        var buffer = new MacIncidentBuffer(new(FilePath));
        for (var i = 0; i < 2600; i++) buffer.Observe(Frame(i + 1, i) with { Frame = new(Sample(i) with { Processes = processes }) });
        var saved = buffer.Snapshot();
        Assert.That(saved.Observations, Has.Length.EqualTo(2500)); Assert.That(buffer.Limited, Is.True);
        Assert.That(saved.Observations.All(frame => frame.Sample.Processes.Count == 200), Is.True);
    }

    [Test]
    public async Task InvalidTrendsFutureMarkersAndFutureHistoryNeverGetRepairedOrOverwritten()
    {
        foreach (var kind in new[] { "trends", "marker", "clock" })
        {
            var created = 0; await using var monitor = Monitor(() => { created++; return new Source(); });
            var folder = Path.Combine(_folder, kind);
            await using (var initial = await MacWatchRecorder.OpenAsync(monitor, new(folder), default)) { }
            var path = Path.Combine(folder, kind == "trends" ? MacWatchRecorder.TrendsName : kind == "marker" ? MacWatchRecorder.MarkerName : MacWatchRecorder.HistoryName);
            if (kind == "clock") MacHistoryStore.Save(path, [new(Sample(0) with { Timestamp = DateTimeOffset.UtcNow.AddHours(1) }, "boot")]);
            else File.WriteAllText(path, kind == "marker" ? "{\"Version\":99,\"Owner\":\"MacMon.Cli\",\"IdentityPolicy\":\"exact-paths\"}" : "invalid trends");
            var bytes = File.ReadAllBytes(path);
            Assert.CatchAsync<Exception>(async () => await MacWatchRecorder.OpenAsync(monitor, new(folder), default));
            Assert.That(File.ReadAllBytes(path), Is.EqualTo(bytes)); Assert.That(created, Is.Zero);
            Assert.That(Directory.GetFiles(folder, "*.invalid-*"), Is.Empty);
        }
    }

    [Test]
    public async Task ChangedCheckpointFailsRecordingWithoutClobberingExternalEvidence()
    {
        var folder = Path.Combine(_folder, "changed"); await using var monitor = Monitor();
        var recorder = await MacWatchRecorder.OpenAsync(monitor, new(folder, 30, 300), default);
        recorder.Start(); await Task.Delay(200); File.WriteAllText(recorder.TrendsPath, "independent evidence");
        await Task.WhenAll(recorder.DisposeAsync().AsTask(), recorder.DisposeAsync().AsTask());
        Assert.That(recorder.Failure, Is.Not.Null);
        Assert.That(File.ReadAllText(recorder.TrendsPath), Is.EqualTo("independent evidence"));
        Assert.That(Directory.GetDirectories(folder, ".macmon-recording-*"), Is.Empty);
    }

    private static MonitorSample Sample(double second, double? cpu = 25, double interval = 1) => new(Start.AddSeconds(second), cpu,
        [new(42, 123, "worker", 20, 4096) { LifetimeDomain = ProcessLifetimeDomain.UnixMicroseconds, ImagePath = "/private/path/worker" }],
        0, false, (long)((second + 1) * Stopwatch.Frequency)) { IntervalSeconds = interval };
    private static PublishedFrame Frame(long sequence, double second, double? cpu = 25, double interval = 1) => new(sequence,
        new(Sample(second, cpu, interval)), (long)((second + 1) * Stopwatch.Frequency));
    private sealed class Source(Action? entered = null) : IFrameSource
    {
        public CapturedFrame Capture(SamplingOptions options)
        {
            entered?.Invoke();
            return new(Sample(0, interval: .02) with { Timestamp = DateTimeOffset.UtcNow, MonotonicTimestamp = Stopwatch.GetTimestamp() });
        }
        public void Reset() { }
        public void Dispose() { }
    }
}

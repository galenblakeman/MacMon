using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using MacMon.Cli;
using MacMon.Mcp;
using MacMon.Runtime;
using MonCore.MacOS;
using MonCore.Monitoring;
using NUnit.Framework;

namespace MacMon.Hosts.Tests;

[TestFixture]
public sealed class EvidenceTests
{
    private string _folder = null!;
    private static readonly DateTimeOffset Start = new(2026, 12, 5, 12, 0, 0, TimeSpan.Zero);
    [SetUp] public void Setup() { _folder = Path.Combine(Path.GetTempPath(), "MacMon evidence " + Guid.NewGuid()); Directory.CreateDirectory(_folder); }
    [TearDown] public void Cleanup() => Directory.Delete(_folder, true);
    private string History => Path.Combine(_folder, "history.mmh.gz");
    private MacMonitor Monitor(MacEvidence? evidence = null) => new(() => throw new InvalidOperationException("Historical requests must not collect"),
        _ => throw new NotSupportedException(), _ => throw new NotSupportedException(), archives: new(_folder), evidence: evidence ?? new((_, _, _) => Task.FromResult(Events())));

    [Test]
    public async Task HistoryReadsBesideGuiWriterWithoutChangingFilesClocksOrIdentity()
    {
        SaveHistory();
        using var lease = new FileStream(History + ".write.lock", FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
        var bytes = File.ReadAllBytes(History); var files = Directory.GetFiles(_folder).Order().ToArray();
        await using var monitor = Monitor();
        var result = await monitor.Archives.DetailedHistoryAsync(Start, Start.AddSeconds(3), "cpu", 0, 2, 1, null, default);
        var data = (MacDetailedHistory)result.Data!;
        Assert.Multiple(() =>
        {
            Assert.That(result.Status, Is.EqualTo("ok"));
            Assert.That(data.MatchingObservations, Is.EqualTo(3));
            Assert.That(data.NextOffset, Is.EqualTo(2));
            Assert.That(data.Points[0].TimestampUtc, Is.EqualTo(Start));
            Assert.That(data.Points[0].Processes[0].Identity.StartToken, Is.EqualTo("123"));
            Assert.That(data.Points[0].Processes[0].Identity.Domain, Is.EqualTo("UnixMicroseconds"));
            Assert.That(data.Points[1].IsGap, Is.True);
            Assert.That(File.ReadAllBytes(History), Is.EqualTo(bytes));
            Assert.That(Directory.GetFiles(_folder).Order(), Is.EqualTo(files));
            Assert.That(JsonSerializer.Serialize(data), Does.Not.Contain("private/path").And.Not.Contain("boot-secret"));
        });
        var next = (MacDetailedHistory)(await monitor.Archives.DetailedHistoryAsync(Start, Start.AddSeconds(3), "cpu", 2, 2, 1, null, default)).Data!;
        Assert.That(next.Points.Select(point => point.Index), Is.EqualTo(new[] { 2 }));
        Assert.That(next.NextOffset, Is.Null);
    }

    [Test]
    public async Task HistoryAndDiagnosisCliMatchMcpOverIdenticalSavedEvidence()
    {
        SaveHistory();
        await using var monitor = Monitor();
        foreach (var command in new[] { "history", "events", "diagnose" })
        {
            var output = new StringWriter();
            string[] args = command == "history" ? [command, "--start-utc", Start.ToString("O"), "--end-utc", Start.AddSeconds(4).ToString("O"), "--format", "json"]
                : command == "events" ? [command, "--start-utc", Start.ToString("O"), "--end-utc", Start.AddSeconds(4).ToString("O"), "--format", "json"]
                : [command, "--incident-utc", Start.AddSeconds(2).ToString("O"), "--format", "json"];
            var exit = await CliCommand.Create(() => Monitor(), output, new StringWriter()).Parse(args).InvokeAsync();
            var result = command == "history" ? await new MacTools(monitor).GetDetailedHistory(Start, Start.AddSeconds(4))
                : command == "events" ? await new MacTools(monitor).GetHistoricalEvents(Start, Start.AddSeconds(4))
                : await new MacTools(monitor).DiagnoseSystem(incidentUtc: Start.AddSeconds(2));
            using var cli = JsonDocument.Parse(output.ToString());
            Assert.That(exit, Is.Zero);
            Assert.That(JsonSerializer.Serialize(cli.RootElement.GetProperty("data")),
                Is.EqualTo(JsonSerializer.Serialize(result.StructuredContent!.Value.GetProperty("data"))));
        }
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task MissingAndInvalidHistoryArePreserved(bool invalid)
    {
        if (invalid) File.WriteAllText(History, "invalid archive");
        var before = Directory.GetFiles(_folder); var bytes = invalid ? File.ReadAllBytes(History) : [];
        await using var monitor = Monitor();
        var result = await monitor.Archives.DetailedHistoryAsync(Start, Start.AddMinutes(1), "cpu", 0, 20, 3, null, default);
        Assert.That(result.Status, Is.EqualTo("unavailable"));
        Assert.That(Directory.GetFiles(_folder), Is.EqualTo(before));
        if (invalid) Assert.That(File.ReadAllBytes(History), Is.EqualTo(bytes));
    }

    [Test]
    public async Task UnsupportedHistoryVersionDoesNotTriggerGuiRepair()
    {
        using (var file = File.Create(History))
        using (var zip = new GZipStream(file, CompressionLevel.Fastest))
        using (var writer = new BinaryWriter(zip)) { writer.Write(0x31484D4D); writer.Write(99); }
        var bytes = File.ReadAllBytes(History);
        await using var monitor = Monitor();
        var result = await monitor.Archives.DetailedHistoryAsync(Start, Start.AddMinutes(1), "cpu", 0, 20, 3, null, default);
        Assert.That(result.Status, Is.EqualTo("unavailable"));
        Assert.That(File.ReadAllBytes(History), Is.EqualTo(bytes));
        Assert.That(Directory.GetFiles(_folder), Has.Length.EqualTo(1));
    }

    [Test]
    public async Task SidecarRequiresDigestOfTheExactResourceFileAndCorruptionPreservesResources()
    {
        SaveHistory();
        var session = new MonitorSession(() => throw new InvalidOperationException(), () => new SamplingOptions(), _ => { }, identityPolicy: ProcessIdentityPolicy.ExactPaths);
        session.Record(Sample(0));
        var sidecar = History + ".investigation.gz";
        var digest = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(History)));
        session.CaptureInvestigation().SaveArchive(sidecar, digest);
        await using var monitor = Monitor();
        async Task<string> Status() => ((MacDetailedHistory)(await monitor.Archives.DetailedHistoryAsync(Start, Start.AddMinutes(1), "cpu", 0, 20, 3, null, default)).Data!).InvestigationStatus;
        Assert.That(await Status(), Is.EqualTo("matched"));
        session.CaptureInvestigation().SaveArchive(sidecar, "other-commit");
        Assert.That(await Status(), Is.EqualTo("correlationMismatch"));
        File.WriteAllText(sidecar, "broken");
        Assert.That(await Status(), Is.EqualTo("unavailable"));
        Assert.That(File.ReadAllText(sidecar), Is.EqualTo("broken"));
    }

    [Test]
    public async Task NativeEventsRetainPartialCoverageAndExcludePrivateTextAndForeignProviders()
    {
        await using var monitor = Monitor();
        var result = await monitor.Evidence.EventsAsync(Start, Start.AddMinutes(1), "", 0, 1, true, default);
        var data = (MacHistoricalEvents)result.Data!;
        Assert.That(data.Coverage, Does.Contain(new MacEvidenceCoverage("unifiedLog", "TimedOut")));
        Assert.That(data.Events[0].Kind, Is.EqualTo("Crash"));
        Assert.That(data.NextOffset, Is.EqualTo(1));
        Assert.That(data.Counts, Is.EqualTo(new MacEventCounts(1, 0, 0, 1, 0)));
        Assert.That(result.IsGap, Is.True);
        var text = JsonSerializer.Serialize(data);
        Assert.That(text, Does.Not.Contain("secret").And.Not.Contain("EXC_SECRET").And.Not.Contain("private/path"));
        var filtered = (MacHistoricalEvents)(await monitor.Evidence.EventsAsync(Start, Start.AddMinutes(1), "private/path", 0, 100, true, default)).Data!;
        Assert.That(filtered.Events, Is.Empty);
        var hidden = (MacHistoricalEvents)(await monitor.Evidence.EventsAsync(Start, Start.AddMinutes(1), "Editor", 0, 100, false, default)).Data!;
        Assert.That(hidden.Events, Has.Count.EqualTo(1));
        Assert.That(hidden.Events[0].Application, Is.Null);
        Assert.That(hidden.Events[0].Version, Is.Null);
    }

    [Test]
    public async Task EmptyCompleteEvidenceDiffersFromUnreadableEvidence()
    {
        foreach (var status in new[] { IncidentEventCoverageStatus.Complete, IncidentEventCoverageStatus.Unreadable })
        {
            var evidence = new MacEvidence((_, _, _) => Task.FromResult(new IncidentEventResult([], [new("Application", status), new("System", status)], false)));
            var result = await evidence.EventsAsync(Start, Start.AddMinutes(1), "", 0, 50, true, default);
            Assert.That(result.Status, Is.EqualTo(status == IncidentEventCoverageStatus.Complete ? "ok" : "unavailable"));
            Assert.That(((MacHistoricalEvents)result.Data!).Events, Is.Empty);
        }
    }

    [Test]
    public async Task InvalidQueriesDoNotInvokeProvidersOrCreateCollectors()
    {
        var reads = 0;
        await using var monitor = Monitor(new((_, _, _) => { reads++; throw new InvalidOperationException(); }));
        var tools = new MacTools(monitor);
        foreach (var result in new[] { await tools.GetDetailedHistory(Start, Start.AddHours(2)),
            await tools.GetDetailedHistory(Start, Start.AddMinutes(1), sort: "handles"),
            await tools.GetHistoricalEvents(Start, Start.AddDays(2)), await tools.GetHistoricalEvents(Start, Start, limit: 0),
            await tools.DiagnoseSystem(symptom: "windows"), await tools.DiagnoseSystem(historyPath: History),
            await tools.DiagnoseSystem(incidentPath: "relative.mmincident"),
            await tools.DiagnoseSystem(incidentUtc: DateTimeOffset.UtcNow.AddDays(1)) })
            Assert.That(result.StructuredContent!.Value.GetProperty("status").GetString(), Is.EqualTo("invalidInput"));
        Assert.That(reads, Is.Zero);
    }

    [Test]
    public async Task CancelledNativeReadRetainsItsSlotUntilProviderActuallyCompletes()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finish = new TaskCompletionSource<IncidentEventResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var evidence = new MacEvidence((_, _, _) => { entered.SetResult(); return finish.Task; });
        using var cancel = new CancellationTokenSource();
        var first = evidence.EventsAsync(Start, Start.AddMinutes(1), "", 0, 50, true, cancel.Token);
        await entered.Task; cancel.Cancel();
        Assert.CatchAsync<OperationCanceledException>(async () => await first);
        Assert.That((await evidence.EventsAsync(Start, Start.AddMinutes(1), "", 0, 50, true, default)).Status, Is.EqualTo("busy"));
        finish.SetResult(Events());
    }

    [Test]
    public async Task HistoricalDiagnosisFallsBackToNativeEvidenceWhenCheckpointMissing()
    {
        await using var monitor = Monitor();
        var result = await monitor.DiagnoseAsync("crash", Start, "Editor", true, null, null, default);
        var data = (MacDiagnosis)result.Data!;
        Assert.That(result.Status, Is.EqualTo("ok"));
        Assert.That(data.Verdict, Is.EqualTo("observedSignals"));
        Assert.That(data.Coverage, Does.Contain(new MacEvidenceCoverage("savedHistory", "unavailable")));
        Assert.That(data.Findings.Select(row => row.Code), Does.Contain("crashReport"));
        Assert.That(data.Measurements.All(row => row.Average is null && row.Coverage == 0), Is.True);
        Assert.That(Directory.GetFiles(_folder), Is.Empty);
    }

    [Test]
    public void DiagnosisDoesNotInferMemoryPressureStorageLatencyOrOverheatingFromResourceContext()
    {
        var samples = Enumerable.Range(0, 5).Select(i => Sample(i) with { IsGap = false }).ToArray();
        var data = MacDiagnosisAnalysis.Analyze("slow", "fixture", Start.AddSeconds(-1), Start.AddSeconds(4), samples,
            null, [], "", true);
        Assert.That(data.Measurements.Single(row => row.Metric == "cpu").Average, Is.EqualTo(95));
        Assert.That(data.Findings.Select(row => row.Code), Does.Contain("cpuBusy").And.Contain("memoryContext").And.Contain("diskContext"));
        Assert.That(data.Findings.Any(row => row.Code is "memoryPressure" or "diskLatency" or "overheating"), Is.False);
        Assert.That(data.Measurements.Single(row => row.Metric == "cpuTemperature").Average, Is.Null);
    }

    [Test]
    public void DiagnosisWeightsIntervalsAndExcludesGapsAndOverlappingReadings()
    {
        var samples = new[] { Sample(0) with { TotalCpuPercent = 100, IntervalSeconds = 1 },
            Sample(2) with { TotalCpuPercent = 20, IntervalSeconds = 2 },
            Sample(3) with { TotalCpuPercent = 100, IsGap = true },
            Sample(2) with { TotalCpuPercent = 100, IntervalSeconds = 1 } };
        var data = MacDiagnosisAnalysis.Analyze("slow", "fixture", Start.AddSeconds(-1), Start.AddSeconds(4), samples, null, [], "", false);
        var cpu = data.Measurements.Single(row => row.Metric == "cpu");
        Assert.That(cpu.Average, Is.EqualTo(140d / 3).Within(.001));
        Assert.That(cpu.ObservedSeconds, Is.EqualTo(3));
        Assert.That(cpu.Coverage, Is.EqualTo(.6));
        Assert.That(data.Processes.All(row => row.Name == ""), Is.True);
    }

    [Test]
    public void ClockRollbackAndBootChangesDoNotMergeDifferentTimelines()
    {
        var samples = new[] { Sample(0), Sample(1), Sample(0) with { MonotonicTimestamp = 3 * Stopwatch.Frequency },
            Sample(1) with { MonotonicTimestamp = 4 * Stopwatch.Frequency } };
        var result = MacMonitor.SelectSegment(samples, Start, null, Stopwatch.Frequency, null, out var ambiguous);
        Assert.That(ambiguous, Is.True); Assert.That(result, Is.Empty);
        result = MacMonitor.SelectSegment(samples, Start, 2, Stopwatch.Frequency, null, out ambiguous);
        Assert.That(ambiguous, Is.False); Assert.That(result, Has.Length.EqualTo(2));
        result = MacMonitor.SelectSegment([Sample(0), Sample(1)], Start, null, Stopwatch.Frequency, ["boot1", "boot2"], out ambiguous);
        Assert.That(result, Has.Length.EqualTo(1));
    }

    [Test]
    public async Task IncidentDiagnosisUsesSavedSelectionAndEventsWithoutNativeReadsOrNames()
    {
        var path = SaveIncident();
        await using var monitor = Monitor(new((_, _, _) => throw new InvalidOperationException("Must use frozen events")));
        var result = await monitor.DiagnoseAsync("crash", null, "", false, null, path, default);
        var data = (MacDiagnosis)result.Data!;
        Assert.That(result.Status, Is.EqualTo("ok"));
        Assert.That(data.Source, Is.EqualTo("savedIncident"));
        Assert.That(data.Events, Is.Not.Empty);
        Assert.That(data.Events.All(row => row.Application is null && row.Version is null), Is.True);
        Assert.That(data.Processes.All(row => row.Name == ""), Is.True);
        Assert.That(JsonSerializer.Serialize(data), Does.Not.Contain("private/path").And.Not.Contain("secret"));
    }

    [Test]
    public async Task HistoryMcpBudgetRetainsEveryObservationAcrossPages()
    {
        SaveHistory(30, new string('測', 512));
        await using var monitor = Monitor(); var tools = new MacTools(monitor); var offset = 0;
        var seen = new HashSet<int>(); var trimmed = false;
        do
        {
            var result = await tools.GetDetailedHistory(Start, Start.AddMinutes(1), limit: 30, top: 5, offset: offset);
            Assert.That(JsonSerializer.SerializeToUtf8Bytes(result, MacTools.Json).Length, Is.LessThanOrEqualTo(256 * 1024));
            var response = result.StructuredContent!.Value; var data = response.GetProperty("data");
            trimmed |= response.GetProperty("truncated").GetBoolean();
            foreach (var point in data.GetProperty("points").EnumerateArray()) Assert.That(seen.Add(point.GetProperty("index").GetInt32()), Is.True);
            if (data.GetProperty("nextOffset").ValueKind == JsonValueKind.Null) break;
            var next = data.GetProperty("nextOffset").GetInt32(); Assert.That(next, Is.GreaterThan(offset)); offset = next;
        } while (offset < 30);
        Assert.That(trimmed, Is.True); Assert.That(seen, Has.Count.EqualTo(30));
    }

    [Test]
    public async Task DiagnosisUsesWholeQueryEventCountsWhenDisplayPageOmitsTheCrash()
    {
        var rows = Enumerable.Range(0, 110).Select(i => new IncidentEvent(Start.AddSeconds(i), "macOS Unified log", 16,
            IncidentEventLevel.Error, "private text")).Append(Events().Events[0] with { Timestamp = Start.AddSeconds(120) }).ToArray();
        await using var monitor = Monitor(new((_, _, _) => Task.FromResult(new IncidentEventResult(rows,
            [new("Application", IncidentEventCoverageStatus.Complete), new("System", IncidentEventCoverageStatus.Complete)], false))));
        // Use direct analysis to fix the window independently of the wall clock.
        var result = await monitor.Evidence.EventsAsync(Start, Start.AddMinutes(5), "", 0, 100, false, default);
        var events = (MacHistoricalEvents)result.Data!;
        Assert.That(events.Events.Any(row => row.Kind == "Crash"), Is.False);
        var data = MacDiagnosisAnalysis.Analyze("crash", "fixture", Start, Start.AddMinutes(5), [], events, [], "", false);
        Assert.That(data.EventCounts.Crashes, Is.EqualTo(1));
        Assert.That(data.Findings.Any(row => row.Code == "crashReport"), Is.True);
        Assert.That(data.Coverage, Does.Contain(new MacEvidenceCoverage("eventWindow", "displayLimited")));
    }

    [Test]
    public async Task ForeignProcessDomainsAreRejectedByIncidentDiagnosis()
    {
        var path = SaveIncident();
        var recording = IncidentRecording.Load(path);
        var frames = recording.Observations.Select(frame => frame with { Sample = frame.Sample with
        { Processes = frame.Sample.Processes.Select(process => process with { LifetimeDomain = ProcessLifetimeDomain.WindowsFileTime }).ToArray() } }).ToArray();
        (recording with { Observations = frames }).Save(path);
        await using var monitor = Monitor();
        var result = await new MacTools(monitor).DiagnoseSystem(incidentPath: path);
        Assert.That(result.StructuredContent!.Value.GetProperty("status").GetString(), Is.EqualTo("unavailable"));
        Assert.That(result.StructuredContent.Value.GetProperty("data").ValueKind, Is.EqualTo(JsonValueKind.Null));
    }

    private void SaveHistory(int count = 5, string name = "Editor") => MacHistoryStore.Save(History,
        Enumerable.Range(0, count).Select(i => new MacHistoryEntry(Sample(i, name), "boot-secret")).ToArray());
    private string SaveIncident()
    {
        var file = Path.Combine(_folder, "test.mmincident");
        new IncidentRecording(IncidentRecording.CurrentVersion, Stopwatch.Frequency,
            Enumerable.Range(0, 5).Select(i => new IncidentObservation(Sample(i), null, [], null, null)).ToArray(), CaptureMetric.Cpu, 2)
            { WindowsEvents = Events() }.Save(file);
        return file;
    }
    private static MonitorSample Sample(int index, string name = "Editor") => new(Start.AddSeconds(index), 95,
        Enumerable.Range(0, 5).Select(i => new ProcessUsage(42 + i, 123 + i, name, 50 - i, 4096, 50)
            { LifetimeDomain = ProcessLifetimeDomain.UnixMicroseconds, ImagePath = "/private/path/Editor", CpuAvailable = true }).ToArray(),
        2, index == 1, (index + 1L) * Stopwatch.Frequency)
        { IntervalSeconds = 1, IntervalCpuTicks = 100, CompactedProcesses = 3,
            Resources = new ResourceSample { TotalMemoryBytes = 1000, UsedMemoryBytes = 990, DiskActivePercent = 99 } };
    private static IncidentEventResult Events() => new([
        MacDiagnosticReports.Parse("Process: Editor [42]\nDate/Time: 2026-12-05 12:00:00 +0000\nException Type: EXC_SECRET /private/path\nIncident Identifier: 12345678-1234-1234-1234-123456789abc\nVersion: 1.0", ".crash")!,
        new(Start.AddSeconds(2), "macOS Unified log", 17, IncidentEventLevel.Error, "secret /private/path endpoint 10.2.3.4"),
        new(Start.AddSeconds(3), "Windows Error", 1000, IncidentEventLevel.Error, "secret")],
        [new("Application", IncidentEventCoverageStatus.Complete), new("System", IncidentEventCoverageStatus.TimedOut)], false);
}

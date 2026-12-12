using System.Diagnostics;
using System.Text.Json;
using MacMon.Cli;
using MacMon.Mcp;
using MacMon.Runtime;
using MonCore.Monitoring;
using NUnit.Framework;

namespace MacMon.Hosts.Tests;

[TestFixture]
public sealed class ArchiveTests
{
    private string _folder = null!;
    private static readonly DateTimeOffset Start = new(2026, 12, 5, 12, 0, 0, TimeSpan.Zero);

    [SetUp]
    public void Setup() { _folder = Path.Combine(Path.GetTempPath(), "MacMon archives " + Guid.NewGuid()); Directory.CreateDirectory(_folder); }
    [TearDown]
    public void Cleanup() { Directory.Delete(_folder, true); }

    [Test]
    public async Task UsagePreservesCaseSensitiveGroupsAndReadsBesideWriterLeaseWithoutChangingFiles()
    {
        var file = await SaveUsage();
        using var lease = new FileStream(file + ".lock", FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
        var bytes = File.ReadAllBytes(file);
        var entries = Directory.GetFiles(_folder).Order().ToArray();
        var result = await new MacArchives(_folder).UsageAsync("2026-12-05", "2026-12-05", "cpu-time", "", 20, null, default);
        var data = (MacArchivedUsage)result.Data!;
        Assert.Multiple(() =>
        {
            Assert.That(result.Status, Is.EqualTo("ok"));
            Assert.That(result.Freshness, Is.EqualTo("historical"));
            Assert.That(data.Apps, Has.Count.EqualTo(2));
            Assert.That(data.ObservedSeconds, Is.EqualTo(1));
            Assert.That(data.TimeZone, Is.EqualTo("UTC"));
            Assert.That(File.ReadAllBytes(file), Is.EqualTo(bytes));
            Assert.That(Directory.GetFiles(_folder).Order().ToArray(), Is.EqualTo(entries));
            Assert.That(JsonSerializer.Serialize(data), Does.Not.Contain("private/path"));
        });
    }

    [Test]
    public async Task HistoricalQueriesDoNotCreateCollectorsAndCliAgreesWithMcp()
    {
        await SaveUsage();
        var created = 0;
        MacMonitor Monitor() => new(() => { created++; throw new InvalidOperationException(); },
            _ => throw new NotSupportedException(), _ => throw new NotSupportedException(), archives: new(_folder));
        var output = new StringWriter();
        var exit = await CliCommand.Create(Monitor, output, new StringWriter()).Parse([
            "usage-history", "--start-date", "2026-12-05", "--end-date", "2026-12-05", "--format", "json"]).InvokeAsync();
        await using var monitor = Monitor();
        var response = await new MacTools(monitor).GetUsageHistory("2026-12-05", "2026-12-05");
        using var cli = JsonDocument.Parse(output.ToString());
        var mcp = response.StructuredContent!.Value;
        Assert.Multiple(() =>
        {
            Assert.That(created, Is.Zero);
            Assert.That(exit, Is.Zero);
            Assert.That(mcp.GetProperty("freshness").GetString(), Is.EqualTo("historical"));
            Assert.That(JsonSerializer.Serialize(cli.RootElement.GetProperty("data")),
                Is.EqualTo(JsonSerializer.Serialize(mcp.GetProperty("data"))));
        });
    }

    [Test]
    public async Task HiddenPathsAreNotSearchableAndEmptyPeriodsAreNotObserved()
    {
        await SaveUsage();
        var archives = new MacArchives(_folder);
        var hidden = await archives.UsageAsync("2026-12-05", "2026-12-05", "cpu-time", "private/path", 20, null, default);
        var absent = await archives.UsageAsync("2026-12-04", "2026-12-04", "cpu-time", "", 20, null, default);
        Assert.Multiple(() =>
        {
            Assert.That(((MacArchivedUsage)hidden.Data!).Apps, Is.Empty);
            Assert.That(absent.Status, Is.EqualTo("notObserved"));
            Assert.That(absent.IsGap, Is.True);
            Assert.That(((MacArchivedUsage)absent.Data!).ObservedSeconds, Is.Zero);
        });
    }

    [Test]
    public async Task CliTrendAndIncidentCommandsReadFixturesWithoutSamplingOrWriting()
    {
        await SaveTrends(3);
        var incident = SaveIncident();
        var library = Path.Combine(_folder, "Incidents"); Directory.CreateDirectory(library);
        File.Move(incident, Path.Combine(library, "test.mmincident"));
        var original = Directory.GetFiles(_folder, "*", SearchOption.AllDirectories)
            .ToDictionary(path => path, File.ReadAllBytes);
        foreach (var arguments in new[]
        {
            new[] { "trends", "--metric", "Cpu", "--hours", "1", "--end-utc", Start.AddMinutes(3).ToString("O"), "--limit", "1", "--format", "json" },
            new[] { "incidents", "list", "--format", "json" },
            new[] { "incidents", "read", "--file", "test.mmincident", "--limit", "1", "--format", "json" }
        })
        {
            var output = new StringWriter();
            var exit = await CliCommand.Create(Monitor, output, new StringWriter()).Parse(arguments).InvokeAsync();
            using var response = JsonDocument.Parse(output.ToString());
            Assert.That(exit, Is.Zero, arguments[0]);
            Assert.That(response.RootElement.GetProperty("freshness").GetString(), Is.EqualTo("historical"));
            Assert.That(response.RootElement.GetProperty("returnedCount").GetInt32(), Is.EqualTo(1));
        }
        Assert.That(Directory.GetFiles(_folder, "*", SearchOption.AllDirectories), Has.Length.EqualTo(original.Count));
        foreach (var (path, bytes) in original) Assert.That(File.ReadAllBytes(path), Is.EqualTo(bytes));
    }

    [Test]
    public async Task UsageRejectsForeignIdentityPolicyAndPreservesBadArchives()
    {
        var file = Path.Combine(_folder, "usage-history.json");
        await UsageArchive.SaveAsync(file, new UsageArchive().Export());
        var bytes = File.ReadAllBytes(file);
        var result = await new MacArchives(_folder).UsageAsync("2026-12-05", "2026-12-05", "cpu-time", "", 20, null, default);
        Assert.That(result.Status, Is.EqualTo("unavailable"));
        Assert.That(File.ReadAllBytes(file), Is.EqualTo(bytes));
    }

    [Test]
    public async Task UsageCoverageUsesArchiveTimezoneAcrossDaylightSavingChange()
    {
        var archive = new UsageArchive(TimeZoneInfo.FindSystemTimeZoneById("America/Chicago"), ProcessIdentityPolicy.ExactPaths);
        archive.Add(Sample(new DateTimeOffset(2026, 11, 1, 17, 0, 0, TimeSpan.Zero), 0));
        await UsageArchive.SaveAsync(Path.Combine(_folder, "usage-history.json"), archive.Export());
        var result = await new MacArchives(_folder).UsageAsync("2026-11-01", "2026-11-01", "cpu-time", "", 20, null, default);
        var usage = (MacArchivedUsage)result.Data!;
        Assert.That(usage.UntilUtc - usage.SinceUtc, Is.EqualTo(TimeSpan.FromHours(25)));
        Assert.That(usage.Coverage, Is.EqualTo(1d / (25 * 3600)).Within(1e-10));
    }

    [Test]
    public async Task TrendsKeepWholeWindowPeakAndCoverageWhilePaging()
    {
        await SaveTrends(3);
        var archives = new MacArchives(_folder);
        var first = (MacResourceTrends)(await archives.TrendsAsync("Cpu", 1, Start.AddMinutes(3), null, 1, null, default)).Data!;
        var next = (MacResourceTrends)(await archives.TrendsAsync("Cpu", 1, first.UntilUtc, first.NextBeforeUtc, 1, null, default)).Data!;
        Assert.Multiple(() =>
        {
            Assert.That(first.Points.Single().MinuteUtc, Is.EqualTo(Start.AddMinutes(2)));
            Assert.That(next.Points.Single().MinuteUtc, Is.EqualTo(Start.AddMinutes(1)));
            Assert.That(first.Peak!.MinuteUtc, Is.EqualTo(Start));
            Assert.That(first.ObservedSeconds, Is.EqualTo(180));
            Assert.That(next.ObservedSeconds, Is.EqualTo(first.ObservedSeconds));
            Assert.That(first.Coverage, Is.EqualTo(0.05));
            Assert.That(first.Unit, Is.EqualTo("percentOfMachineCapacity"));
        });
    }

    [Test]
    public async Task ThermalPeaksAndMixedDeviceBreaksAreNotRelabeledAsAverages()
    {
        var file = Path.Combine(_folder, "resource-trends.json.gz");
        await ResourceTrendArchive.SaveAsync(file, new(3, Start.AddMinutes(2), [
            new(Start, new Dictionary<ResourceTrendMetric, ResourceTrendValue> { [ResourceTrendMetric.CpuTemperature] = new(600, 10, 50, 80, "sensor", ResourceTrendBreak.None) { DeviceId = "a" } }),
            new(Start.AddMinutes(1), new Dictionary<ResourceTrendMetric, ResourceTrendValue> { [ResourceTrendMetric.CpuTemperature] = new(600, 10, 50, 80, "sensor", ResourceTrendBreak.ResourceChanged) { DeviceId = "b" } })]));
        var result = (MacResourceTrends)(await new MacArchives(_folder).TrendsAsync("CpuTemperature", 1, Start.AddMinutes(2), null, 20, null, default)).Data!;
        Assert.Multiple(() =>
        {
            Assert.That(result.Aggregation, Is.EqualTo("minutePeak"));
            Assert.That(result.WeightedAverage, Is.Null);
            Assert.That(result.TargetsChanged, Is.True);
            Assert.That(result.Points[0].Average, Is.Null);
            Assert.That(result.Points[0].Peak, Is.EqualTo(80));
            Assert.That(result.Points[1].Peak, Is.Null);
        });
    }

    [Test]
    public async Task MissingAndMalformedFilesRemainUnavailableWithoutCreatingFiles()
    {
        var root = Path.Combine(_folder, "absent");
        var archives = new MacArchives(root);
        Assert.That((await archives.UsageAsync("2026-12-05", "2026-12-05", "cpu-time", "", 20, null, default)).Status, Is.EqualTo("unavailable"));
        Assert.That((await archives.TrendsAsync("Cpu", 1, null, null, 20, null, default)).Status, Is.EqualTo("unavailable"));
        Assert.That((await archives.ListIncidentsAsync(null, 20, default)).Status, Is.EqualTo("unavailable"));
        Assert.That(Directory.Exists(root), Is.False);
        var invalid = Path.Combine(_folder, "resource-trends.json.gz");
        File.WriteAllText(invalid, "preserve invalid evidence");
        var bad = await new MacArchives(_folder).TrendsAsync("Cpu", 1, null, null, 20, null, default);
        Assert.That(bad.Status, Is.EqualTo("unavailable"));
        Assert.That(File.ReadAllText(invalid), Is.EqualTo("preserve invalid evidence"));
    }

    [Test]
    public async Task IncidentReadKeepsSavedIdentityPagesAndOmitsPrivateEvidence()
    {
        var file = SaveIncident();
        var bytes = File.ReadAllBytes(file);
        var archives = new MacArchives(_folder);
        var first = (MacIncident)(await archives.IncidentAsync(file, 0, 1, 10, default)).Data!;
        var next = (MacIncident)(await archives.IncidentAsync(file, first.NextOffset!.Value, 1, 10, default)).Data!;
        Assert.Multiple(() =>
        {
            Assert.That(first.SavedSelectedIndex, Is.EqualTo(1));
            Assert.That(first.Points[0].Processes.Single().Identity.StartToken, Is.EqualTo("123"));
            Assert.That(next.Points[0].Index, Is.EqualTo(1));
            Assert.That(first.SavedEventsAvailable, Is.True);
            Assert.That(JsonSerializer.Serialize(first), Does.Not.Contain("private/path").And.Not.Contain("secret event text"));
            Assert.That(File.ReadAllBytes(file), Is.EqualTo(bytes));
        });
    }

    [Test]
    public async Task IncidentListIsBoundedAndDoesNotOpenInvalidRecordingsOrFollowLinks()
    {
        var folder = Path.Combine(_folder, "Incidents"); Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "a.mmincident"), "invalid but listable");
        File.WriteAllText(Path.Combine(folder, "b.mmincident"), "invalid but listable");
        File.CreateSymbolicLink(Path.Combine(folder, "linked.mmincident"), Path.Combine(folder, "a.mmincident"));
        var result = await new MacArchives(_folder).ListIncidentsAsync(null, 1, default);
        var library = (MacIncidentList)result.Data!;
        Assert.Multiple(() =>
        {
            Assert.That(result.Status, Is.EqualTo("ok"));
            Assert.That(result.Truncated, Is.True);
            Assert.That(library.Files, Has.Count.EqualTo(1));
            Assert.That(library.Files[0].FileName, Does.Not.Contain("linked"));
            Assert.That(JsonSerializer.Serialize(library), Does.Not.Contain(_folder));
        });
        var invalid = await new MacArchives(_folder).IncidentAsync(Path.Combine(folder, "a.mmincident"), 0, 1, 1, default);
        Assert.That(invalid.Status, Is.EqualTo("unavailable"));
    }

    [Test]
    public async Task DefaultLibraryFilenameCanBeReadWithoutPublishingAbsolutePaths()
    {
        var file = SaveIncident();
        var library = Path.Combine(_folder, "Incidents"); Directory.CreateDirectory(library);
        File.Move(file, Path.Combine(library, "test.mmincident"));
        var result = await new MacArchives(_folder).IncidentAsync("test.mmincident", 0, 1, 10, default);
        Assert.That(result.Status, Is.EqualTo("ok"));
        Assert.That(JsonSerializer.Serialize(result.Data), Does.Not.Contain(_folder));
    }

    [Test]
    public async Task ForeignIncidentIsPreservedInsteadOfRelabelingWindowsMeasurements()
    {
        var file = SaveIncident(domain: ProcessLifetimeDomain.WindowsFileTime);
        var bytes = File.ReadAllBytes(file);
        var result = await new MacArchives(_folder).IncidentAsync(file, 0, 1, 10, default);
        Assert.That(result.Status, Is.EqualTo("unavailable"));
        Assert.That(result.Data, Is.Null);
        Assert.That(File.ReadAllBytes(file), Is.EqualTo(bytes));
    }

    [Test]
    public async Task AtomicTrendReplacementNeverMixesCommittedBuckets()
    {
        var file = Path.Combine(_folder, "resource-trends.json.gz");
        ResourceTrendArchiveState State(double value) => new(3, Start.AddMinutes(3), Enumerable.Range(0, 3)
            .Select(i => new ResourceTrendBucket(Start.AddMinutes(i), new Dictionary<ResourceTrendMetric, ResourceTrendValue>
            { [ResourceTrendMetric.Cpu] = new(value * 60, 60, value, value, "cpu", ResourceTrendBreak.None) })).ToArray());
        await ResourceTrendArchive.SaveAsync(file, State(20));
        var archives = new MacArchives(_folder);
        var writer = Task.Run(async () =>
        {
            for (var i = 0; i < 10; i++) await ResourceTrendArchive.SaveAsync(file, State(i % 2 == 0 ? 20 : 40));
        });
        try
        {
            for (var i = 0; i < 10; i++)
            {
                var result = await archives.TrendsAsync("Cpu", 1, Start.AddMinutes(3), null, 20, null, default);
                Assert.That(result.Status, Is.EqualTo("ok"));
                var points = ((MacResourceTrends)result.Data!).Points;
                Assert.That(points.Select(point => point.Average).Distinct().Count(), Is.EqualTo(1));
                Assert.That(points[0].Average, Is.AnyOf(20d, 40d));
            }
        }
        finally { await writer; }
    }

    [Test]
    public async Task InvalidQueriesDoNotTouchFilesOrStartSampling()
    {
        await using var monitor = Monitor();
        var tools = new MacTools(monitor);
        foreach (var query in new[] {
            tools.GetUsageHistory("2026-01-01", "2026-12-05"), tools.GetUsageHistory("bad", "bad"),
            tools.GetResourceTrends("CommitUtilizationPercent"), tools.GetResourceTrends("0"),
            tools.ReadIncidentBundle("../relative.mmincident"), tools.ReadIncidentBundle("/tmp/test.mmincident", limit: 121) })
            Assert.That((await query).StructuredContent!.Value.GetProperty("status").GetString(), Is.EqualTo("invalidInput"));
        Assert.That(Directory.GetFiles(_folder), Is.Empty);
    }

    [Test]
    public async Task CancellationDoesNotReleaseReadSlotUntilWorkerActuallyFinishes()
    {
        var archives = new MacArchives(_folder);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finish = new TaskCompletionSource<MacResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var stop = new CancellationTokenSource();
        var reading = archives.ReadAsync(() => { started.SetResult(); return finish.Task; }, stop.Token);
        await started.Task;
        stop.Cancel();
        Assert.That(async () => await reading, Throws.InstanceOf<OperationCanceledException>());
        var busy = await archives.ReadAsync(() => Task.FromResult(new MacResult(null, null)), default);
        Assert.That(busy.Status, Is.EqualTo("busy"));
        finish.SetResult(new(null, null));
        MacResult? released = null;
        for (var i = 0; i < 100; i++)
        {
            released = await archives.ReadAsync(() => Task.FromResult(new MacResult(null, null)), default);
            if (released.Status != "busy") break;
            await Task.Delay(10);
        }
        Assert.That(released!.Status, Is.EqualTo("ok"));
    }

    [Test]
    public async Task McpIncidentBudgetPreservesNextOffsetAndProcessTruncation()
    {
        var file = SaveIncident(5, 100, new string('測', 512));
        await using var monitor = Monitor();
        var result = await new MacTools(monitor).ReadIncidentBundle(file, limit: 5, top: 100);
        var response = result.StructuredContent!.Value;
        var data = response.GetProperty("data");
        Assert.Multiple(() =>
        {
            Assert.That(JsonSerializer.SerializeToUtf8Bytes(result, MacTools.Json).Length, Is.LessThanOrEqualTo(256 * 1024));
            Assert.That(response.GetProperty("truncated").GetBoolean(), Is.True);
            Assert.That(data.GetProperty("nextOffset").GetInt32(), Is.EqualTo(data.GetProperty("points").GetArrayLength()));
            Assert.That(data.GetProperty("points")[0].GetProperty("processesTruncated").GetBoolean(), Is.True);
        });
    }

    [Test]
    public async Task McpTrendBudgetCursorsDoNotSkipTrimmedMinutePoints()
    {
        await SaveTrends(240, new string('測', 256));
        await using var monitor = Monitor();
        var tools = new MacTools(monitor);
        var end = Start.AddMinutes(240);
        DateTimeOffset? cursor = null;
        var seen = new HashSet<DateTimeOffset>();
        for (var page = 0; page < 20; page++)
        {
            var result = await tools.GetResourceTrends("Cpu", 6, end, cursor, 240);
            Assert.That(JsonSerializer.SerializeToUtf8Bytes(result, MacTools.Json).Length, Is.LessThanOrEqualTo(256 * 1024));
            var data = result.StructuredContent!.Value.GetProperty("data");
            foreach (var point in data.GetProperty("points").EnumerateArray())
                Assert.That(seen.Add(point.GetProperty("minuteUtc").GetDateTimeOffset()), Is.True);
            Assert.That(data.GetProperty("observedSeconds").GetDouble(), Is.EqualTo(14400));
            if (data.GetProperty("nextBeforeUtc").ValueKind == JsonValueKind.Null) break;
            cursor = data.GetProperty("nextBeforeUtc").GetDateTimeOffset();
        }
        Assert.That(seen, Has.Count.EqualTo(240));
    }

    [Test]
    public async Task MultiMetricSummaryUsesWholeWindowAndPreservesUnsupportedCoverage()
    {
        await SaveTrends(3);
        var archives = new MacArchives(_folder);
        var result = await archives.TrendSummaryAsync(["Cpu", "MemoryBytes"], Start.AddMinutes(-57), Start.AddMinutes(3), null, default);
        var summary = (MacTrendSummary)result.Data!;
        var cpu = summary.Metrics[0];
        Assert.Multiple(() =>
        {
            Assert.That(result.Status, Is.EqualTo("ok"));
            Assert.That(cpu.ObservedSeconds, Is.EqualTo(180));
            Assert.That(cpu.WeightedAverage, Is.EqualTo(130d / 3).Within(.0001));
            Assert.That(cpu.Peak!.Peak, Is.EqualTo(90));
            Assert.That(cpu.Points, Is.Empty);
            Assert.That(cpu.NextBeforeUtc, Is.Null);
            Assert.That(summary.Metrics[1].ObservedSeconds, Is.Zero);
            Assert.That(summary.Metrics[1].WeightedAverage, Is.Null);
        });
        await using var monitor = Monitor();
        var response = await new MacTools(monitor).GetResourceTrendSummary(["Cpu"], summary.SinceUtc, summary.UntilUtc);
        Assert.That(response.StructuredContent!.Value.GetProperty("freshness").GetString(), Is.EqualTo("historical"));
        Assert.That(response.StructuredContent.Value.GetRawText(), Does.Not.Contain(_folder));
    }

    [Test]
    public async Task RecorderStatusReadsCommittedArchiveWithoutSamplingOrWriting()
    {
        await SaveTrends(3);
        var file = Path.Combine(_folder, "resource-trends.json.gz"); var bytes = File.ReadAllBytes(file);
        var now = Start.AddMinutes(4);
        var archives = new MacArchives(_folder, new FixedClock(now));
        var result = (MacRecorderStatus)(await archives.RecorderStatusAsync(null, default)).Data!;
        Assert.Multiple(() =>
        {
            Assert.That(result.RetainedFirstMinuteUtc, Is.EqualTo(Start));
            Assert.That(result.LastObservedMinuteUtc, Is.EqualTo(Start.AddMinutes(2)));
            Assert.That(result.HasRecentObservations, Is.True);
            Assert.That(result.SecondsSinceLastObservedMinute, Is.EqualTo(60));
            Assert.That(result.LastHourCpuCoverage, Is.EqualTo(.05));
            Assert.That(result.ArchiveLastWriteUtc, Is.EqualTo(new DateTimeOffset(File.GetLastWriteTimeUtc(file))));
            Assert.That(File.ReadAllBytes(file), Is.EqualTo(bytes));
        });
        var stale = (MacRecorderStatus)(await new MacArchives(_folder, new FixedClock(now.AddHours(1))).RecorderStatusAsync(null, default)).Data!;
        Assert.That(stale.HasRecentObservations, Is.False);
        Assert.That(stale.LastHourCpuCoverage, Is.Zero);
        await using var monitor = Monitor();
        Assert.That((await new MacTools(monitor).GetRecorderStatus()).StructuredContent!.Value.GetProperty("status").GetString(), Is.EqualTo("ok"));
    }

    [Test]
    public async Task SummaryAndStatusPreserveMissingOrMalformedArchivesAndRejectInvalidWindows()
    {
        await using var monitor = Monitor(); var tools = new MacTools(monitor);
        foreach (var query in new[] {
            tools.GetResourceTrendSummary([], Start, Start.AddHours(1)),
            tools.GetResourceTrendSummary(["Cpu", "cpu"], Start, Start.AddHours(1)),
            tools.GetResourceTrendSummary(["PagingReadsPerSecond"], Start, Start.AddHours(1)),
            tools.GetResourceTrendSummary(["0"], Start, Start.AddHours(1)),
            tools.GetResourceTrendSummary(["Cpu"], Start.AddSeconds(1), Start.AddHours(1)),
            tools.GetResourceTrendSummary(["Cpu"], Start, Start.AddMinutes(90)),
            tools.GetRecorderStatus("relative.gz") })
            Assert.That((await query).StructuredContent!.Value.GetProperty("status").GetString(), Is.EqualTo("invalidInput"));
        Assert.That((await tools.GetRecorderStatus()).StructuredContent!.Value.GetProperty("status").GetString(), Is.EqualTo("unavailable"));
        Assert.That(Directory.GetFiles(_folder), Is.Empty);
        var path = Path.Combine(_folder, "resource-trends.json.gz"); File.WriteAllText(path, "invalid saved evidence");
        Assert.That((await tools.GetResourceTrendSummary(["Cpu"], Start, Start.AddHours(1))).StructuredContent!.Value.GetProperty("status").GetString(), Is.EqualTo("unavailable"));
        Assert.That(File.ReadAllText(path), Is.EqualTo("invalid saved evidence"));
    }

    [Test]
    public async Task IncidentComparisonReturnsNumericEvidenceWithoutPrivateAttribution()
    {
        var first = SaveIncident(); var second = Path.Combine(_folder, "second.mmincident");
        File.Copy(first, second);
        await using var monitor = Monitor(); var tools = new MacTools(monitor);
        var response = (await tools.CompareIncidentBundles(first, second)).StructuredContent!.Value;
        Assert.That(response.GetProperty("status").GetString(), Is.EqualTo("ok"));
        Assert.That(response.GetProperty("data").GetProperty("peakChange").GetDouble(), Is.Zero);
        Assert.That(response.GetRawText(), Does.Not.Contain(_folder).And.Not.Contain("private/path").And.Not.Contain("secret event"));
        Assert.That((await tools.CompareIncidentBundles(first, first)).StructuredContent!.Value.GetProperty("status").GetString(), Is.EqualTo("invalidInput"));
        Assert.That((await tools.CompareIncidentBundles(first, second, "ApplicationCpu")).StructuredContent!.Value.GetProperty("status").GetString(), Is.EqualTo("invalidInput"));
    }

    [TestCase(CaptureMetric.CpuTemperature, "celsius", 90)]
    [TestCase(CaptureMetric.GpuTemperature, "celsius", 85)]
    [TestCase(CaptureMetric.PrimaryDiskTemperature, "celsius", 60)]
    [TestCase(CaptureMetric.SecondaryDiskTemperature, "celsius", 55)]
    [TestCase(CaptureMetric.PrimaryDiskLatency, "milliseconds", 25)]
    [TestCase(CaptureMetric.SecondaryDiskLatency, "milliseconds", 30)]
    public async Task DesktopTriggerMetricSurvivesInspectionAndComparison(CaptureMetric metric, string unit, double value)
    {
        var sample = Sample(Start, 0) with { Resources = new()
        {
            CpuTemperature = new(Guid.NewGuid(), "CPU", "CPU", "cpu", "CPU", 90, "AppleSMC"),
            GpuId = "gpu", GpuThermals = [new("gpu", "GPU", 85, null, null, null, null)],
            DiskName = "Disk A", SecondaryDiskName = "Disk B",
            DiskTemperatureCelsius = 60, SecondaryDiskTemperatureCelsius = 55,
            DiskResponseSeconds = .025, SecondaryDiskResponseSeconds = .030
        } };
        // The desktop saves the general chart metric and the precise trigger separately.
        var chart = metric switch
        {
            CaptureMetric.CpuTemperature => CaptureMetric.Cpu,
            CaptureMetric.GpuTemperature => CaptureMetric.Gpu,
            CaptureMetric.PrimaryDiskTemperature or CaptureMetric.PrimaryDiskLatency => CaptureMetric.PrimaryDisk,
            _ => CaptureMetric.SecondaryDisk
        };
        var recording = new IncidentRecording(IncidentRecording.CurrentVersion, Stopwatch.Frequency,
            [new(sample, null, [], null, null)], chart, 0)
        { Trigger = new(metric, value - 1, 1, value, "", null, null) };
        var first = Path.Combine(_folder, "thermal.mmincident"); var second = Path.Combine(_folder, "copy.mmincident");
        recording.Save(first, false); recording.Save(second, false);
        await using var monitor = Monitor(); await using var tools = new MacTools(monitor);
        var read = (await tools.ReadIncidentBundle(first)).StructuredContent!.Value;
        Assert.That(read.GetProperty("status").GetString(), Is.EqualTo("ok"));
        Assert.That(read.GetProperty("data").GetProperty("metric").GetString(), Is.EqualTo(metric.ToString()));
        var comparison = (await tools.CompareIncidentBundles(first, second)).StructuredContent!.Value;
        Assert.That(comparison.GetProperty("status").GetString(), Is.EqualTo("ok"));
        var data = comparison.GetProperty("data");
        Assert.That(data.GetProperty("metric").GetString(), Is.EqualTo(metric.ToString()));
        Assert.That(data.GetProperty("unit").GetString(), Is.EqualTo(unit));
        Assert.That(data.GetProperty("first").GetProperty("peak").GetDouble(), Is.EqualTo(value));
        var output = new StringWriter();
        Assert.That(await CliCommand.Create(Monitor, output, new StringWriter()).Parse(
            ["incident", "inspect", first, "--format", "json"]).InvokeAsync(), Is.Zero);
        using var inspect = JsonDocument.Parse(output.ToString());
        var investigation = inspect.RootElement.GetProperty("data");
        Assert.That(investigation.GetProperty("metric").GetString(), Is.EqualTo(metric.ToString()));
        Assert.That(investigation.GetProperty("resourceUnit").GetString(), Is.EqualTo(unit));
        Assert.That(investigation.GetProperty("selectedValue").GetDouble(), Is.EqualTo(value));
        var explicitCpu = (MacIncidentComparison)(await monitor.Archives.CompareIncidentsAsync(first, second, "Cpu", default)).Data!;
        Assert.That(explicitCpu.Metric, Is.EqualTo("Cpu"));
        Assert.That(explicitCpu.First.Peak, Is.EqualTo(50));
    }

    [Test]
    public void PrivateIncidentPublicationPreservesExistingEvidenceOnFailureAndReplacesPublicPermissions()
    {
        var path = SaveIncident(); var original = File.ReadAllBytes(path); var recording = IncidentRecording.Load(path);
        Assert.Throws<IOException>(() => MacEvidenceFiles.SaveIncident(path, recording, overwrite: false));
        Assert.That(File.ReadAllBytes(path), Is.EqualTo(original));
        Assert.Throws<InvalidDataException>(() => MacEvidenceFiles.SaveIncident(path, recording with { SelectedIndex = -1 }));
        Assert.That(File.ReadAllBytes(path), Is.EqualTo(original));
        Assert.That(Directory.GetDirectories(_folder, ".macmon-recording-*"), Is.Empty);
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.OtherRead);
        MacEvidenceFiles.SaveIncident(path, recording);
        Assert.That(IncidentRecording.Load(path).SelectedIndex, Is.EqualTo(recording.SelectedIndex));
        if (!OperatingSystem.IsWindows())
            Assert.That(File.GetUnixFileMode(path), Is.EqualTo(UnixFileMode.UserRead | UnixFileMode.UserWrite));
    }

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private MacMonitor Monitor() => new(() => throw new InvalidOperationException("Historical reads must not sample"),
        _ => throw new NotSupportedException(), _ => throw new NotSupportedException(), archives: new(_folder));

    private async Task<string> SaveUsage()
    {
        var archive = new UsageArchive(TimeZoneInfo.Utc, ProcessIdentityPolicy.ExactPaths);
        var sample = Sample(Start, 0);
        var process = sample.Processes[0];
        archive.Add(sample with { Processes = [process with { ImagePath = "/private/path/App" }, process with { ProcessId = 43, ImagePath = "/private/path/app" }] });
        var file = Path.Combine(_folder, "usage-history.json");
        await UsageArchive.SaveAsync(file, archive.Export());
        return file;
    }

    private Task SaveTrends(int count, string label = "CPU") => ResourceTrendArchive.SaveAsync(Path.Combine(_folder, "resource-trends.json.gz"),
        new(3, Start.AddMinutes(count), Enumerable.Range(0, count).Select(i => new ResourceTrendBucket(Start.AddMinutes(i),
            new Dictionary<ResourceTrendMetric, ResourceTrendValue> { [ResourceTrendMetric.Cpu] = new(i == 0 ? 5400 : 1200, 60, i == 0 ? 90 : 20,
                i == 0 ? 90 : 20, "cpu", ResourceTrendBreak.None) { DeviceId = "cpu", DeviceLabel = label } })).ToArray()));

    private string SaveIncident(int count = 3, int processes = 1, string name = "worker",
        ProcessLifetimeDomain domain = ProcessLifetimeDomain.UnixMicroseconds)
    {
        var frames = Enumerable.Range(0, count).Select(i => new IncidentObservation(Sample(Start.AddSeconds(i), i) with
        {
            Processes = Enumerable.Range(0, processes).Select(pid => new ProcessUsage(42 + pid, 123 + pid, name, 10, 4096)
            { LifetimeDomain = domain, ImagePath = "/private/path/worker" }).ToArray()
        }, null, [], null, null)).ToArray();
        var recording = new IncidentRecording(IncidentRecording.CurrentVersion, Stopwatch.Frequency, frames, CaptureMetric.Cpu, 1)
        { WindowsEvents = new([new(Start, "test", 1, IncidentEventLevel.Warning, "secret event text")],
            [new("Application", IncidentEventCoverageStatus.Complete), new("System", IncidentEventCoverageStatus.Unknown)], false) };
        var file = Path.Combine(_folder, "test.mmincident");
        recording.Save(file, false);
        return file;
    }

    private static MonitorSample Sample(DateTimeOffset time, int offset) => new(time, 50,
        [new(42, 123, "worker", 10, 4096) { LifetimeDomain = ProcessLifetimeDomain.UnixMicroseconds, ImagePath = "/private/path/worker", IoBytesPerSecond = 20 }],
        0, MonotonicTimestamp: Stopwatch.Frequency * (offset + 1))
    { IntervalSeconds = 1, IntervalCpuTicks = 10_000_000, Resources = new() { TotalMemoryBytes = 8192, UsedMemoryBytes = 4096 } };
}

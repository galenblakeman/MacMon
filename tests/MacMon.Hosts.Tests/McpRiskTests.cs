using System.Text.Json;
using MacMon.Mcp;
using MacMon.Runtime;
using MonCore.Headless;
using MonCore.Mcp;
using NUnit.Framework;

namespace MacMon.Hosts.Tests;

public sealed class McpRiskTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 12, 12, 0, 0, TimeSpan.Zero);
    private static readonly MacProcess Process = new(new(42, "123", "UnixMicroseconds"), "worker", 25, 4096, 0, 1);
    private static readonly MacSystem System = new(25, 4096, 8192, null, "", "", null, null, null, "", null, null);
    private static T[] Rows<T>(T value, int count) => Enumerable.Repeat(value, count).ToArray();
    private static DiagnosticResponse Envelope(object? data) => new(1, Now, "ok", "historical", 1, false, 3, null, data, false, 99);

    private static IEnumerable<TestCaseData> RowShapes()
    {
        yield return Shape("processes", n => Rows(Process, n), d => ((IReadOnlyList<MacProcess>)d).Count);
        yield return Shape("connections", n => new MacConnections(true, true, 3, 4, true, false,
            Rows(new MacConnection(42, Process.Identity, "worker", "tcp", null, null, null, null, null), n)),
            d => ((MacConnections)d).Connections.Count);
        yield return Shape("jobs", n => new MacJobs(Now, "bootstrap", 501, null, true,
            Rows(new MacJob("job", 42, 0, Process.Identity), n), false), d => ((MacJobs)d).Jobs.Count);
        yield return Shape("usage", n => new MacUsage(Now, "session", Rows(new MacUsageEntry("worker", 10, 20, 1, 1), n)),
            d => ((MacUsage)d).Apps.Count);
        yield return Shape("summary", n => new MacTrendSummary(Now, Now.AddHours(1), Rows(Trends(2), n)),
            d => ((MacTrendSummary)d).Metrics.Count);
        yield return Shape("performance", n => new MacPerformance(Now, 1, null, false, [],
            Rows(new PerformanceBucket(0, 1, []), n), []), d => ((MacPerformance)d).Trend.Length);
        yield return Shape("archive", n => new MacArchivedUsage("UTC", default, default, Now, Now, null, null,
            1, 1, 1, 1, Rows(new MacArchivedApp("worker", 10, 20, 1, Now), n)), d => ((MacArchivedUsage)d).Apps.Count);
        yield return Shape("library", n => new MacIncidentList(Rows(new MacIncidentFile("a.mmincident", Now, 100), n), false, 0),
            d => ((MacIncidentList)d).Files.Count);
        yield return Shape("traffic", n => new MacTraffic(Guid.Empty, true, 0, "ok", "", "all",
            Rows(new MacTrafficEntry(Process.Identity, "segment", "worker", true, 1, 2, 3, 4), n)),
            d => ((MacTraffic)d).Processes.Count);
        yield return Shape("events", n => Events(n), d => ((MacHistoricalEvents)d).Events.Count);
    }

    private static TestCaseData Shape(string name, Func<int, object> make, Func<object, int> count) =>
        new TestCaseData(make, count).SetName("{m}_" + name);

    [TestCaseSource(nameof(RowShapes))]
    public void RowTrimmingHalvesRowsPreservesMetadataAndEventuallyStops(Func<int, object> make, Func<object, int> count)
    {
        foreach (var size in new[] { 1, 2, 5 })
        {
            var input = Envelope(make(size));
            var result = McpResponseTrimmer.Trim(input)!;
            Assert.That(count(result.Data!), Is.EqualTo(size / 2));
            AssertEnvelope(input, result, size / 2);
            Assert.That(count(input.Data!), Is.EqualTo(size), "Input must not be mutated.");
            if (result.Data is MacJobs jobs) Assert.That(jobs.Truncated, Is.True);
            if (result.Data is MacHistoricalEvents events) Assert.That(events.NextOffset, Is.EqualTo(7 + size / 2));
        }
        Assert.That(McpResponseTrimmer.Trim(Envelope(make(0))), Is.Null);
    }

    private static void AssertEnvelope(DiagnosticResponse input, DiagnosticResponse result, int count)
    {
        Assert.That(result.Truncated, Is.True);
        Assert.That(result.ReturnedCount, Is.EqualTo(count));
        Assert.That(result with { Data = input.Data, Truncated = input.Truncated, ReturnedCount = input.ReturnedCount }, Is.EqualTo(input));
    }

    [TestCaseSource(nameof(RowShapes))]
    public void OversizedRowShapesFitTheWireBudgetWithAccurateCounts(Func<int, object> make, Func<object, int> count)
    {
        var input = Envelope(make(5000)) with { ReturnedCount = 5000 };
        var result = McpResponseBudget.Fit(input, McpResponseTrimmer.Trim, _ => false, MacTools.Json);
        Assert.That(JsonSerializer.SerializeToUtf8Bytes(result, MacTools.Json).Length, Is.LessThanOrEqualTo(256 * 1024));
        var response = result.StructuredContent!.Value;
        Assert.That(response.GetProperty("status").GetString(), Is.EqualTo("ok"));
        Assert.That(response.GetProperty("truncated").GetBoolean(), Is.True);
        var data = JsonSerializer.Deserialize(response.GetProperty("data"), input.Data!.GetType(), MacTools.Json)!;
        Assert.That(response.GetProperty("returnedCount").GetInt32(), Is.EqualTo(count(data)));
        Assert.That(count(data), Is.InRange(1, 4999));
    }

    [Test]
    public void UnsupportedAndNullDataRequestTheBudgetFallback()
    {
        Assert.That(McpResponseTrimmer.Trim(Envelope(null)), Is.Null);
        Assert.That(McpResponseTrimmer.Trim(Envelope(new { Value = "unknown" })), Is.Null);
    }

    [Test]
    public void SessionTrimmingKeepsEveryTimestampGapAndExistingTruncationFlag()
    {
        var points = new[]
        {
            new MacSessionPoint(Now, 1, true, "collectionFailed", System, Rows(Process, 5), 9, false),
            new MacSessionPoint(Now.AddSeconds(1), 1, false, null, System, [], 0, false),
            new MacSessionPoint(Now.AddSeconds(2), 1, true, null, System, [], 9, true)
        };
        var history = new MacSessionHistory(Now, Now.AddSeconds(3), Now, Now.AddSeconds(2), points);
        var input = Envelope(history);
        var result = McpResponseTrimmer.Trim(input)!;
        var kept = (MacSessionHistory)result.Data!;
        AssertEnvelope(input, result, 3);
        Assert.That(kept.Points.Select(p => p.TimestampUtc), Is.EqualTo(points.Select(p => p.TimestampUtc)));
        Assert.That(kept.Points.Select(p => p.IsGap), Is.EqualTo(points.Select(p => p.IsGap)));
        Assert.That(kept.Points.Select(p => p.Processes.Count), Is.EqualTo(new[] { 2, 0, 0 }));
        Assert.That(kept.Points.Select(p => p.ProcessesTruncated), Is.EqualTo(new[] { true, false, true }));
        Assert.That(kept.Points[0].CollectionError, Is.EqualTo("collectionFailed"));
        while (McpResponseTrimmer.Trim(result) is { } next) result = next;
        Assert.That(((MacSessionHistory)result.Data!).Points, Has.Count.EqualTo(3));
        Assert.That(McpResponseTrimmer.Trim(Envelope(history with { Points = [] })), Is.Null);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void PagedHistoryKeepsPrefixAndAdvancesCursorThenTrimsContributors(bool incident)
    {
        var input = Envelope(incident ? Incident(5, 3) : History(5, 3));
        var result = McpResponseTrimmer.Trim(input)!;
        AssertEnvelope(input, result, 2);
        var json = JsonSerializer.SerializeToElement(result.Data, MacTools.Json);
        Assert.That(json.GetProperty("nextOffset").GetInt32(), Is.EqualTo(9));
        Assert.That(json.GetProperty("points")[0].GetProperty("index").GetInt32(), Is.EqualTo(7));
        result = McpResponseTrimmer.Trim(result)!;
        Assert.That(result.ReturnedCount, Is.EqualTo(1));
        var single = result.Data;
        result = McpResponseTrimmer.Trim(result)!;
        json = JsonSerializer.SerializeToElement(result.Data, MacTools.Json);
        Assert.That(json.GetProperty("points")[0].GetProperty("processes").GetArrayLength(), Is.EqualTo(1));
        Assert.That(json.GetProperty("points")[0].GetProperty("processesTruncated").GetBoolean(), Is.True);
        Assert.That(json.GetProperty("nextOffset").GetInt32(), Is.EqualTo(JsonSerializer.SerializeToElement(single, MacTools.Json).GetProperty("nextOffset").GetInt32()));
        result = McpResponseTrimmer.Trim(result)!;
        Assert.That(McpResponseTrimmer.Trim(result), Is.Null);
        Assert.That(McpResponseTrimmer.Trim(Envelope(incident ? Incident(0, 0) : History(0, 0))), Is.Null);
    }

    [Test]
    public void TrendTrimmingKeepsNewestMinutesAndSetsExclusiveCursor()
    {
        var trends = Trends(5);
        var input = Envelope(trends);
        var result = McpResponseTrimmer.Trim(input)!;
        var kept = (MacResourceTrends)result.Data!;
        AssertEnvelope(input, result, 2);
        Assert.That(kept.Points, Is.EqualTo(trends.Points.TakeLast(2)));
        Assert.That(kept.NextBeforeUtc, Is.EqualTo(kept.Points[0].MinuteUtc));
        Assert.That(kept.WeightedAverage, Is.EqualTo(trends.WeightedAverage));
        Assert.That(McpResponseTrimmer.Trim(Envelope(Trends(0))), Is.Null);
        Assert.That(McpResponseTrimmer.Trim(Envelope(Trends(1))), Is.Null);
    }

    [Test]
    public void DiagnosisCountsMeasurementsAndRemainingEventsWithoutDroppingFindings()
    {
        var events = Events(5);
        var diagnosis = new MacDiagnosis("slow", "observed", "saved", Now, Now, 5, 1, 0, [],
            [new("cpu", "percent", 25, 50, 1, 1)], events.Counts, events.Events, [Process], [new("code", "summary", "check")], "limited");
        var input = Envelope(diagnosis);
        var result = McpResponseTrimmer.Trim(input)!;
        var kept = (MacDiagnosis)result.Data!;
        AssertEnvelope(input, result, 3);
        Assert.That(kept.Measurements, Is.SameAs(diagnosis.Measurements));
        Assert.That(kept.Findings, Is.SameAs(diagnosis.Findings));
        Assert.That(kept.Processes, Is.SameAs(diagnosis.Processes));
        Assert.That(McpResponseTrimmer.Trim(Envelope(diagnosis with { Events = [] })), Is.Null);
    }

    [Test]
    public void DeviceTrimmingCountsAllInventoriesAndMarksNestedTruncation()
    {
        var device = new MacDevice("id", "name");
        var devices = new MacDevices(new(), "auto", "none", true, false, true, true, "if", "gpu",
            Rows(device, 5), Rows(device, 3), Rows(device, 1), false);
        var input = Envelope(devices);
        var result = McpResponseTrimmer.Trim(input)!;
        var kept = (MacDevices)result.Data!;
        AssertEnvelope(input, result, 3);
        Assert.That(kept.Truncated, Is.True);
        Assert.That(kept.Disks, Has.Count.EqualTo(2));
        Assert.That(kept.Interfaces, Has.Count.EqualTo(1));
        Assert.That(kept.Gpus, Is.Empty);
        Assert.That(McpResponseTrimmer.Trim(Envelope(devices with { Disks = [], Interfaces = [], Gpus = [] })), Is.Null);
    }

    private static MacHistoricalEvents Events(int count) => new(Now, Now.AddHours(1), [], false, new(1, 2, 3, 4, 5),
        count, 7, 20, "private", Rows(new MacHistoricalEvent(Now, "report", "crash", "error", "worker", "1"), count));
    private static MacResourceTrends Trends(int count) => new("Cpu", "percent", "mean", Now, Now.AddHours(1),
        Now, Now.AddMinutes(5), 60, 1, 25, false, null, null, Enumerable.Range(0, count)
            .Select(i => new MacTrendPoint(Now.AddMinutes(i), 25, 20, 50, 60, Now, "cpu", "continuous")).ToArray());
    private static MacDetailedHistory History(int count, int processes) => new(Now, Now.AddHours(1), Now, Now, count, 7, 20,
        "saved", "private", Enumerable.Range(7, count).Select(i => new MacHistoryPoint(i, Now.AddSeconds(i), 1, true, 1, 2,
            System, Rows(Process, processes), 9, false)).ToArray());
    private static MacIncident Incident(int count, int processes) => new(1, "Cpu", 7, count, Now, Now, 7, 20,
        true, true, false, 1, false, [], "private", Enumerable.Range(7, count).Select(i => new MacIncidentPoint(i,
            Now.AddSeconds(i), 1, true, 1, System, Rows(Process, processes), 9, false, true)).ToArray());

    [TestCase("--help")]
    [TestCase("-h")]
    public async Task StartupHelpDoesNotStartTheServer(string flag)
    {
        var output = new StringWriter(); var error = new StringWriter();
        var exit = await McpStartup.RunAsync([flag], output, error, _ => throw new AssertionException("Server started for help"));
        Assert.That(exit, Is.Zero);
        Assert.That(output.ToString(), Does.Contain("MacMon MCP:").And.Contain("--traffic"));
        Assert.That(error.ToString(), Is.Empty);
    }

    [TestCase("--unknown")]
    [TestCase("--disk")]
    [TestCase("--help --traffic")]
    [TestCase("--traffic --traffic")]
    public async Task StartupInvalidOptionsStayOffStdoutAndDoNotStartServer(string command)
    {
        var output = new StringWriter(); var error = new StringWriter();
        var exit = await McpStartup.RunAsync(command.Split(' '), output, error, _ => throw new AssertionException("Server started for invalid input"));
        Assert.That(exit, Is.EqualTo(2));
        Assert.That(output.ToString(), Is.Empty);
        Assert.That(error.ToString(), Is.EqualTo("Invalid startup options. Use --help." + Environment.NewLine));
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task StartupPassesValidatedOptionsAndWaitsForServer(bool configured)
    {
        var output = new StringWriter(); var error = new StringWriter();
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        MacMonitorOptions? captured = null;
        var args = configured ? new[] { "--disk", "disk1", "--disk2", "disk2", "--interface", "en0", "--gpu", "gpu0", "--sensors", "--traffic" } : [];
        var pending = McpStartup.RunAsync(args, output, error, options => { captured = options; return completion.Task; });
        Assert.That(captured, Is.EqualTo(MacMonitorOptions.Parse(args)));
        Assert.That(pending.IsCompleted, Is.False);
        completion.SetResult();
        Assert.That(await pending, Is.Zero);
        Assert.That(output.ToString() + error, Is.Empty);
    }

    [Test]
    public void ServerFailuresAreNotMisreportedAsInvalidOptions() => Assert.ThrowsAsync<InvalidOperationException>(() =>
        McpStartup.RunAsync([], new StringWriter(), new StringWriter(), _ => throw new InvalidOperationException("server failed")));
}

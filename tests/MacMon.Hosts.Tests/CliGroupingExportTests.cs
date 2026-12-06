using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using MacMon.Cli;
using MacMon.Runtime;
using Microsoft.VisualBasic.FileIO;
using MonCore.Headless;
using MonCore.Monitoring;
using NUnit.Framework;

namespace MacMon.Hosts.Tests;

[TestFixture]
public sealed class CliGroupingExportTests
{
    private string _folder = null!;
    private static readonly DateTimeOffset Start = new(2026, 12, 6, 12, 0, 0, TimeSpan.Zero);
    [SetUp] public void Setup() { _folder = Path.Combine(Path.GetTempPath(), "MacMon grouping CSV " + Guid.NewGuid()); Directory.CreateDirectory(_folder); }
    [TearDown] public void Cleanup() => Directory.Delete(_folder, true);
    private MacMonitor Monitor(bool collect = false) => new(() => collect ? new Source() : throw new InvalidOperationException("Archive export must not collect"),
        _ => throw new NotSupportedException(), _ => throw new NotSupportedException(), interval: TimeSpan.FromMilliseconds(10), archives: new(_folder));

    [Test]
    public async Task GroupedCliJsonUsesCaseSensitiveExecutableGroupsAndResidentSumsWithoutSyntheticPid()
    {
        var output = new StringWriter();
        var exit = await CliCommand.Create(() => Monitor(true), output, new StringWriter()).Parse(
            ["processes", "--group", "--sort", "memory", "--format", "json"]).InvokeAsync();
        using var json = JsonDocument.Parse(output.ToString());
        var groups = json.RootElement.GetProperty("data").GetProperty("groups").EnumerateArray().ToArray();
        Assert.That(exit, Is.Zero);
        Assert.That(groups, Has.Length.EqualTo(4)); // /App, /app, two unreadable paths
        Assert.That(groups[0].GetProperty("residentBytes").GetUInt64(), Is.EqualTo(12000));
        Assert.That(groups[0].GetProperty("memberCount").GetInt32(), Is.EqualTo(2));
        Assert.That(groups[0].TryGetProperty("identity", out _), Is.False);
        Assert.That(groups[0].GetProperty("members")[0].GetProperty("domain").GetString(), Is.EqualTo("UnixMicroseconds"));
        Assert.That(output.ToString(), Does.Not.Contain("private/path").And.Not.Contain("imagePath"));
    }

    [Test]
    public async Task GroupFilterMatchesAnyPublicMemberAndKeepsWholeGroupTotalsBeforeLimit()
    {
        await using var monitor = Monitor();
        var sample = Sample(0);
        var result = monitor.ProjectProcessGroups([sample], sample, "cpu", "helper", 1);
        var group = ((MacGroupedProcesses)result.Data!).Groups.Single();
        Assert.That(group.MemberCount, Is.EqualTo(2));
        Assert.That(group.ResidentBytes, Is.EqualTo(12000));
        Assert.That(group.CpuPercent, Is.EqualTo(60));
        var byPid = monitor.ProjectProcessGroups([sample], sample, "cpu", "43", 1);
        Assert.That(((MacGroupedProcesses)byPid.Data!).Groups.Single().GroupId, Is.EqualTo(group.GroupId));
        var hidden = monitor.ProjectProcessGroups([sample], sample, "cpu", "private/path", 20);
        Assert.That(((MacGroupedProcesses)hidden.Data!).Groups, Is.Empty);
    }

    [Test]
    public async Task GroupUnknownResidentRemainsNullAndMemberListsHaveExplicitBounds()
    {
        await using var monitor = Monitor();
        var missing = Sample(0); missing = missing with { Processes = missing.Processes.Select(process => process.ProcessId == 43
            ? process with { WorkingSetBytes = null } : process).ToArray() };
        var group = ((MacGroupedProcesses)monitor.ProjectProcessGroups([missing], missing, "memory", "helper", 20).Data!).Groups.Single();
        Assert.That(group.ResidentBytes, Is.Null); Assert.That(group.ResidentComplete, Is.False);
        var crowded = missing with { Processes = Enumerable.Range(1, 201).Select(id => Process(id, 123, "worker", "/one", 1, 1)).ToArray() };
        group = ((MacGroupedProcesses)monitor.ProjectProcessGroups([crowded], crowded, "cpu", "", 20).Data!).Groups.Single();
        Assert.That(group.MemberCount, Is.EqualTo(201)); Assert.That(group.Members, Has.Count.EqualTo(200));
        Assert.That(group.MembersTruncated, Is.True);
    }

    [Test]
    public async Task ExecSegmentsKeepOldActivitySeparateAndDropExitedGroupsBeforeLimit()
    {
        await using var monitor = Monitor();
        var old = Sample(0) with { Processes = [Process(42, 123, "old", "/old", 95, 999)] };
        var current = Sample(1) with { IsGap = false, Processes = [Process(42, 123, "new", "/new", 1, 111)] };
        var result = monitor.ProjectProcessGroups([old, current], current, "cpu", "", 1);
        var group = ((MacGroupedProcesses)result.Data!).Groups.Single();
        Assert.That(group.Name, Is.EqualTo("new")); Assert.That(group.ResidentBytes, Is.EqualTo(111));
        Assert.That(group.CpuPercent, Is.LessThan(5));
    }

    [Test]
    public async Task WatchGroupOptionAndToggleClearProcessSelectionAndRetainOtherTabState()
    {
        WatchOptions? observed = null;
        var exit = await CliCommand.Create(output: new StringWriter(), error: new StringWriter(), runWatch: (options, _) =>
            { observed = options; return Task.FromResult(0); }).Parse(["watch", "--no-settings", "--group"]).InvokeAsync();
        Assert.That(exit, Is.Zero); Assert.That(observed!.Grouped, Is.True);
        var state = new WatchState(observed);
        state.SetTable(new(["Name"], [new("group", ["old"], "")]), 5);
        state.Handle(new('g', ConsoleKey.G, false, false, false), 5);
        Assert.That(state.Grouped, Is.False); Assert.That(state.SelectedKey, Is.Null); Assert.That(state.Table.Rows, Is.Empty);
        state.Handle(new('\0', ConsoleKey.F2, false, false, false), 5);
        state.Handle(new('g', ConsoleKey.G, false, false, false), 5);
        Assert.That(state.Grouped, Is.False);
    }

    [TestCase("snapshot")]
    [TestCase("processes")]
    public async Task GroupedCsvUsesRawSumsAndRetainsQueryMetadata(string command)
    {
        var output = new StringWriter();
        var exit = await CliCommand.Create(() => Monitor(true), output, new StringWriter()).Parse(
            [command, "--group", "--filter", "helper", "--format", "csv"]).InvokeAsync();
        var rows = Parse(output.ToString());
        Assert.That(exit, Is.Zero); Assert.That(rows, Has.Count.EqualTo(1));
        Assert.That(rows[0]["resident_bytes"], Is.EqualTo("12000"));
        Assert.That(rows[0]["member_count"], Is.EqualTo("2"));
        Assert.That(rows[0]["query_status"], Is.EqualTo("ok"));
        Assert.That(rows[0]["query_returned_count"], Is.EqualTo("1"));
        Assert.That(rows[0]["row_present"], Is.EqualTo("true"));
    }

    [Test]
    public void CsvQuotesFormulaNamesAndPreservesOpaqueTokensNullsAndInvariantNumbers()
    {
        var prior = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
            var output = new StringWriter();
            MacProcess[] processes = [new(new(42, "9007199254740993", "UnixMicroseconds"), " =SUM(1,\"2\")\n", 1.25, null, null, null)];
            CliCsv.Write(output, new(null, processes, Count: 1, Historical: true), Start, "historical");
            var row = Parse(output.ToString()).Single();
            Assert.That(row["name"], Is.EqualTo("' =SUM(1,\"2\")"));
            Assert.That(row["cpu_percent"], Is.EqualTo("1.25"));
            Assert.That(row["resident_bytes"], Is.Empty);
            Assert.That(row["identity_start_token"], Is.EqualTo("9007199254740993"));
            Assert.That(row["query_timestamp_utc"], Does.StartWith("2026-12-06T12:00:00"));
            Assert.That(output.ToString(), Does.Not.Contain('\u001b'));
        }
        finally { CultureInfo.CurrentCulture = prior; }
    }

    [Test]
    public async Task EmptyAndUnavailableCsvUseMetadataRowsWithoutFabricatedProcessEntries()
    {
        var output = new StringWriter();
        var exit = await CliCommand.Create(() => Monitor(true), output, new StringWriter()).Parse(
            ["processes", "--filter", "no-such-process", "--format", "csv"]).InvokeAsync();
        var row = Parse(output.ToString()).Single();
        Assert.That(exit, Is.Zero); Assert.That(row["row_present"], Is.EqualTo("false"));
        Assert.That(row["query_returned_count"], Is.EqualTo("0")); Assert.That(row["identity_pid"], Is.Empty);
        output = new StringWriter();
        exit = await CliCommand.Create(() => Monitor(), output, new StringWriter()).Parse(["history", "--start-utc", Start.ToString("O"),
            "--end-utc", Start.AddMinutes(1).ToString("O"), "--format", "csv"]).InvokeAsync();
        row = Parse(output.ToString()).Single();
        Assert.That(exit, Is.Not.Zero); Assert.That(row["query_status"], Is.EqualTo("unavailable"));
        Assert.That(row["row_present"], Is.EqualTo("false"));
    }

    [Test]
    public async Task CsvAndJsonShareOnDemandFreshnessAndAcquisitionTime()
    {
        await using var monitor = Monitor();
        var query = new MacResult(null, new MacJobs(Start, "caller context", 501, "Aqua", true, [], false), Historical: true);
        var csv = new StringWriter(); var json = new StringWriter();
        await CliCommand.WriteAsync(query, monitor, csv, "csv", true);
        await CliCommand.WriteAsync(query, monitor, json, "json", true);
        var row = Parse(csv.ToString()).Single(); using var response = JsonDocument.Parse(json.ToString());
        Assert.That(row["query_freshness"], Is.EqualTo(response.RootElement.GetProperty("freshness").GetString()).And.EqualTo("onDemand"));
        Assert.That(DateTimeOffset.Parse(row["query_timestamp_utc"], CultureInfo.InvariantCulture),
            Is.EqualTo(response.RootElement.GetProperty("timestampUtc").GetDateTimeOffset()));
    }

    [TestCase("history")]
    [TestCase("incident")]
    public async Task SavedCsvExportsAllObservationsAndProcessRowsWithoutPagingOrChangingSource(string source)
    {
        var file = Save(source, 40); var outputPath = Path.Combine(_folder, "processes.csv");
        var bytes = File.ReadAllBytes(file);
        using var lease = new FileStream(file + ".write.lock", FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
        var output = new StringWriter();
        var exit = await CliCommand.Create(() => Monitor(), output, new StringWriter()).Parse(["export", "--source", source,
            "--file", file, "--kind", "processes", "--output", outputPath, "--format", "json"]).InvokeAsync();
        Assert.That(exit, Is.Zero);
        var rows = Parse(File.ReadAllText(outputPath));
        Assert.That(rows, Has.Count.EqualTo(200));
        Assert.That(rows.Select(row => row["index"]).Distinct().ToArray(), Has.Length.EqualTo(40));
        Assert.That(rows.Any(row => row["is_gap"] == "true"), Is.True);
        Assert.That(rows[0]["process_identity_start_token"], Is.EqualTo("123"));
        Assert.That(rows[0]["process_identity_domain"], Is.EqualTo("UnixMicroseconds"));
        Assert.That(File.ReadAllText(outputPath), Does.Not.Contain("private/path").And.Not.Contain("boot-secret"));
        Assert.That(File.ReadAllBytes(file), Is.EqualTo(bytes));
        using var summary = JsonDocument.Parse(output.ToString());
        Assert.That(summary.RootElement.GetProperty("data").GetProperty("rows").GetInt32(), Is.EqualTo(200));
        Assert.That(Directory.GetFiles(_folder, "*.tmp"), Is.Empty);
    }

    [Test]
    public async Task ResourceExportUsesExclusiveEndPreservesGapsAndDoesNotInventMissingValues()
    {
        var file = Save("history", 5); var destination = Path.Combine(_folder, "resource.csv");
        var output = new StringWriter();
        var exit = await CliCommand.Create(() => Monitor(), output, new StringWriter()).Parse(["export", "--file", file,
            "--start-utc", Start.AddSeconds(1).ToString("O"), "--end-utc", Start.AddSeconds(3).ToString("O"), "--output", destination]).InvokeAsync();
        Assert.That(exit, Is.Zero); var rows = Parse(File.ReadAllText(destination));
        Assert.That(rows, Has.Count.EqualTo(2)); Assert.That(rows[0]["is_gap"], Is.EqualTo("true"));
        Assert.That(rows[0]["system_gpu_device_percent"], Is.Empty);
        Assert.That(rows[0]["system_cpu_percent"], Is.EqualTo("25"));
    }

    [Test]
    public void CancellationPreservesExistingDestinationAndRemovesTemporaryFile()
    {
        var destination = Path.Combine(_folder, "keep.csv"); File.WriteAllText(destination, "keep this");
        using var cancellation = new CancellationTokenSource(); cancellation.Cancel();
        Assert.Catch<OperationCanceledException>(() => ExportCommand.Write(destination, new("fixture", [Sample(0)]), "resources", cancellation.Token));
        Assert.That(File.ReadAllText(destination), Is.EqualTo("keep this"));
        Assert.That(Directory.GetFiles(_folder, "*.tmp"), Is.Empty);
    }

    [Test]
    public async Task FailedAndEmptySourcePreserveDestinationAndDoNotCreateExports()
    {
        var destination = Path.Combine(_folder, "keep.csv"); File.WriteAllText(destination, "keep this");
        foreach (var content in new[] { "absent", "corrupt", "empty" })
        {
            var source = Path.Combine(_folder, content + ".gz");
            if (content == "corrupt") File.WriteAllText(source, "broken");
            if (content == "empty") MacHistoryStore.Save(source, []);
            var exit = await CliCommand.Create(() => Monitor(), new StringWriter(), new StringWriter()).Parse(
                ["export", "--file", source, "--output", destination]).InvokeAsync();
            Assert.That(exit, Is.Not.Zero); Assert.That(File.ReadAllText(destination), Is.EqualTo("keep this"));
        }
        Assert.That(Directory.GetFiles(_folder, "*.tmp"), Is.Empty);
    }

    [Test]
    public void ExportRejectsSourceAliasesAndInvalidDestinationBeforeWriting()
    {
        var file = Path.Combine(_folder, "source.csv"); MacHistoryStore.Save(file, [new(Sample(0), "boot")]);
        Assert.Throws<ArgumentException>(() => ExportCommand.GuardSource(file, file));
        Assert.Throws<ArgumentException>(() => ExportCommand.GuardSource(Path.Combine(_folder, "SOURCE.CSV"), file));
        var link = Path.Combine(_folder, "alias.csv"); File.CreateSymbolicLink(link, file);
        Assert.Throws<ArgumentException>(() => ExportCommand.GuardSource(link, file));
        Assert.Throws<ArgumentException>(() => ExportCommand.ValidateDestination(Path.Combine(_folder, "wrong.gz")));
        Assert.Throws<ArgumentException>(() => ExportCommand.ValidateDestination(Path.Combine(_folder, "missing", "output.csv")));
        Assert.That(File.ReadAllBytes(file), Is.Not.Empty);
    }

    private string Save(string source, int count)
    {
        var file = Path.Combine(_folder, source == "history" ? "history.mmh.gz" : "test.mmincident");
        var samples = Enumerable.Range(0, count).Select(i => Sample(i)).ToArray();
        if (source == "history") MacHistoryStore.Save(file, samples.Select(sample => new MacHistoryEntry(sample, "boot-secret")).ToArray());
        else new IncidentRecording(IncidentRecording.CurrentVersion, Stopwatch.Frequency,
            samples.Select(sample => new IncidentObservation(sample, null, [], null, null)).ToArray(), CaptureMetric.Cpu, 0).Save(file);
        return file;
    }
    private static MonitorSample Sample(int index) => new(Start.AddSeconds(index), 25,
        [Process(42, 123, "worker", "/private/path/App", 40, 5000), Process(43, 124, "helper", "/private/path/App", 20, 7000),
            Process(44, 125, "worker", "/private/path/app", 10, 9000), Process(45, 126, "worker", "", 1, 5), Process(46, 127, "worker", "", 1, 5)],
        2, index == 1, (index + 1L) * Stopwatch.Frequency) { IntervalSeconds = 1, IntervalCpuTicks = 100000, CompactedProcesses = 2 };
    private static ProcessUsage Process(int pid, long token, string name, string path, double cpu, ulong? resident) =>
        new(pid, token, name, cpu, resident, 10) { LifetimeDomain = ProcessLifetimeDomain.UnixMicroseconds, ImagePath = path, ThreadCount = 2 };
    private sealed class Source : IFrameSource
    {
        public CapturedFrame Capture(SamplingOptions options) => new(Sample(0) with { Timestamp = DateTimeOffset.UtcNow, MonotonicTimestamp = Stopwatch.GetTimestamp() });
        public void Reset() { }
        public void Dispose() { }
    }
    private static List<Dictionary<string, string>> Parse(string text)
    {
        using var parser = new TextFieldParser(new StringReader(text)) { HasFieldsEnclosedInQuotes = true, TrimWhiteSpace = false };
        parser.SetDelimiters(","); var header = parser.ReadFields()!; var rows = new List<Dictionary<string, string>>();
        while (!parser.EndOfData)
        {
            var fields = parser.ReadFields()!; Assert.That(fields, Has.Length.EqualTo(header.Length));
            rows.Add(header.Zip(fields).ToDictionary(pair => pair.First, pair => pair.Second));
        }
        return rows;
    }
}

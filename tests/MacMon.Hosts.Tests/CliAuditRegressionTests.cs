using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using MacMon.Cli;
using MacMon.Runtime;
using Microsoft.VisualBasic.FileIO;
using MonCore.Headless;
using MonCore.MacOS;
using MonCore.Monitoring;
using NUnit.Framework;

namespace MacMon.Hosts.Tests;

[TestFixture]
public sealed class CliAuditRegressionTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 6, 12, 0, 0, TimeSpan.Zero);
    private static ProcessUsage Process => new(42, 100, "early-app", 0.004, 1024, 0.003)
        { LifetimeDomain = ProcessLifetimeDomain.UnixMicroseconds, ImagePath = "/early-app" };
    private static MonitorSample Sample(int second) => new(Start.AddSeconds(second), 20, [Process], 0,
        MonotonicTimestamp: (second + 1L) * Stopwatch.Frequency)
        { IntervalSeconds = 3, IntervalCpuTicks = 30_000_000 };
    private static MacJobs Jobs(DateTimeOffset at) => new(at, "caller", 501, "Aqua", true,
        [new("early-job", 42, 0, MacIdentity.From(Process.Identity))], false);
    private static List<Dictionary<string, string>> Csv(string text)
    {
        using var parser = new TextFieldParser(new StringReader(text)) { HasFieldsEnclosedInQuotes = true };
        parser.SetDelimiters(",");
        var header = parser.ReadFields()!;
        var rows = new List<Dictionary<string, string>>();
        while (!parser.EndOfData) rows.Add(header.Zip(parser.ReadFields()!).ToDictionary(pair => pair.First, pair => pair.Second));
        return rows;
    }

    [Test]
    public async Task UsageExportIncludesTheWholeSelectedTwoHourArchive()
    {
        var directory = Path.Combine(Path.GetTempPath(), "MacMon-audit-" + Guid.NewGuid());
        Directory.CreateDirectory(directory);
        try
        {
            var samples = Enumerable.Range(0, 2401).Select(i => i < 10 ? Sample(i * 3) : Sample(i * 3) with { Processes = [] }).ToArray();
            var file = Path.Combine(directory, "history.mmh.gz");
            var destination = Path.Combine(directory, "usage.csv");
            MacHistoryStore.Save(file, samples.Select(s => new MacHistoryEntry(s, "boot")).ToArray());
            var code = await CliCommand.Create(output: new StringWriter(), error: new StringWriter()).Parse(
                ["export", "--file", file, "--kind", "usage", "--start-utc", Start.ToString("O"),
                 "--end-utc", Start.AddHours(2).AddSeconds(1).ToString("O"), "--output", destination]).InvokeAsync();
            Assert.That(code, Is.Zero);
            var row = Csv(File.ReadAllText(destination)).Single();
            Assert.Multiple(() =>
            {
                Assert.That(row["name"], Is.EqualTo("early-app"));
                Assert.That(double.Parse(row["cpu_ticks"], CultureInfo.InvariantCulture), Is.EqualTo(12_000).Within(0.001));
                Assert.That(double.Parse(row["io_bytes"], CultureInfo.InvariantCulture), Is.EqualTo(0.09).Within(0.000001));
                Assert.That(DateTimeOffset.Parse(row["context_since_utc"], CultureInfo.InvariantCulture), Is.LessThanOrEqualTo(Start));
                Assert.That(row["context_complete"], Is.EqualTo("true"));
            });
        }
        finally { Directory.Delete(directory, true); }
    }

    [Test]
    public void SavedJobCsvPreservesSmallReadingsAndIdentity()
    {
        var sample = Sample(0);
        var saved = new MacSavedSamples("history", [sample]) { Jobs = [new(sample.Timestamp, Jobs(sample.Timestamp))] };
        var writer = new StringWriter();
        CliCsv.WriteSaved(writer, saved, "jobs", default);
        var row = Csv(writer.ToString()).Single();
        Assert.Multiple(() =>
        {
            Assert.That(row["job_cpu_percent"], Is.EqualTo("0.004"));
            Assert.That(row["job_io_bytes_per_second"], Is.EqualTo("0.003"));
            Assert.That(row["job_identity_start_token"], Is.EqualTo("100"));
        });
    }

    private sealed class Source : IFrameSource
    {
        public CapturedFrame Capture(SamplingOptions options) => new(Sample(0) with
            { Timestamp = DateTimeOffset.UtcNow, MonotonicTimestamp = Stopwatch.GetTimestamp() });
        public void Reset() { }
        public void Dispose() { }
    }

    [TestCase("json")]
    [TestCase("csv")]
    public async Task JobsCommandPreservesSmallReadings(string format)
    {
        var context = new LaunchdContext(Guid.NewGuid(), 501, "Aqua");
        MacMonitor Monitor() => new(() => new Source(), _ => throw new NotSupportedException(),
            _ => Task.FromResult(new LaunchdSnapshot(DateTimeOffset.UtcNow, context,
                [new(new(context, "early-job"), 42, 0, new(42, 100, ProcessLifetimeDomain.UnixMicroseconds))])),
            TimeSpan.FromMilliseconds(20));
        var output = new StringWriter(); var error = new StringWriter();
        var code = await CliCommand.Create(Monitor, output, error).Parse(["jobs", "--duration", "1", "--format", format]).InvokeAsync();
        Assert.That(code, Is.Zero, error.ToString());
        if (format == "json")
        {
            using var json = JsonDocument.Parse(output.ToString());
            var row = json.RootElement.GetProperty("data").GetProperty("jobs")[0];
            Assert.That(row.GetProperty("cpuPercent").GetDouble(), Is.EqualTo(0.004).Within(0.0000001));
            Assert.That(row.GetProperty("ioBytesPerSecond").GetDouble(), Is.EqualTo(0.003).Within(0.0000001));
        }
        else
        {
            var row = Csv(output.ToString()).Single();
            Assert.That(double.Parse(row["cpu_percent"], CultureInfo.InvariantCulture), Is.EqualTo(0.004).Within(0.0000001));
            Assert.That(double.Parse(row["io_bytes_per_second"], CultureInfo.InvariantCulture), Is.EqualTo(0.003).Within(0.0000001));
        }
    }

    [Test]
    public async Task PausedJobRefreshDoesNotChangeTheDisplayedOrOlderInventory()
    {
        var context = new LaunchdContext(Guid.NewGuid(), 501, "Aqua");
        var reads = 0;
        var later = new TaskCompletionSource<LaunchdSnapshot>(TaskCreationOptions.RunContinuationsAsynchronously);
        LaunchdSnapshot Inventory(string label) => new(DateTimeOffset.UtcNow, context, [new(new(context, label), null, 0)]);
        await using var monitor = new MacMonitor(() => new Source(), _ => throw new NotSupportedException(),
            _ => Interlocked.Increment(ref reads) == 1 ? Task.FromResult(Inventory("early-job")) : later.Task,
            TimeSpan.FromMilliseconds(20));
        await using var lease = await monitor.Runtime.AcquireAsync(default);
        await monitor.Runtime.CurrentAsync(default);
        var state = new WatchState(new(Tab: "jobs"));
        var view = new InteractiveWatch.WatchView(monitor, state, false);
        for (var i = 0; i < 100 && !state.Table.Rows.Any(row => row.Key == "early-job"); i++)
        { view.Poll(default); view.Render(140, 35); await Task.Delay(5); }
        Assert.That(state.Table.Rows.Single().Key, Is.EqualTo("early-job"));
        var oldSequence = monitor.Runtime.ReadAfter(0)[^1].Sequence;
        state.Handle(new(' ', ConsoleKey.Spacebar, false, false, false), 5);
        state.Handle(new('r', ConsoleKey.NoName, false, false, false), 5);
        view.Poll(default);
        await Task.Delay(60);
        later.SetResult(Inventory("later-job"));
        for (var i = 0; i < 20; i++) { await Task.Delay(5); view.Poll(default); }
        view.Render(140, 35);
        Assert.That(state.Table.Rows.Single().Key, Is.EqualTo("early-job"));
        state.HistoricalSequence = oldSequence;
        view.Render(140, 35);
        Assert.That(state.Table.Rows.Any(row => row.Key == "later-job"), Is.False);
        state.Handle(new(' ', ConsoleKey.Spacebar, false, false, false), 5);
        view.Poll(default); view.Render(140, 35);
        Assert.That(state.Table.Rows.Single().Key, Is.EqualTo("later-job"));
        await view.FinishAsync();
    }
}

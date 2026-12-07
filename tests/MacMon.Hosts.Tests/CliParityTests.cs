using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using MacMon.Cli;
using MacMon.Runtime;
using MonCore.Headless;
using MonCore.Monitoring;
using MonCore.Terminal;
using NUnit.Framework;
using Spectre.Console;

namespace MacMon.Hosts.Tests;

[TestFixture]
public sealed class CliParityTests
{
    private static ConsoleKeyInfo Key(char value) => new(value, ConsoleKey.NoName, false, false, false);
    private static ConsoleKeyInfo Special(ConsoleKey key) => new('\0', key, false, false, false);
    private static string Render(Spectre.Console.Rendering.IRenderable view, int width, int height, bool colors = false)
    {
        var output = new StringWriter();
        var console = AnsiConsole.Create(new AnsiConsoleSettings { Out = new AnsiConsoleOutput(output), Ansi = colors ? AnsiSupport.Yes : AnsiSupport.No,
            ColorSystem = colors ? ColorSystemSupport.TrueColor : ColorSystemSupport.NoColors });
        console.Profile.Capabilities.Ansi = colors; console.Profile.Width = width; console.Profile.Height = height; console.Write(view);
        return output.ToString();
    }

    [Test]
    public void FunctionTabsNumericSortsAndIndependentControlsMatchTerminalConventions()
    {
        var state = new WatchState(new(Top: 0, AppsOnly: true, Filter: "app"));
        state.Handle(Key('2'), 4); Assert.That(state.ProcessSort, Is.EqualTo("memory"));
        state.Handle(Special(ConsoleKey.F4), 4);
        Assert.Multiple(() => { Assert.That(state.Tab, Is.EqualTo("usage")); Assert.That(state.Filter, Is.Empty); Assert.That(state.AppsOnly, Is.False); });
        state.Handle(Key('3'), 4); state.Handle(Key('t'), 4);
        state.Handle(Special(ConsoleKey.F1), 4);
        Assert.Multiple(() => { Assert.That(state.Top, Is.Zero); Assert.That(state.Filter, Is.EqualTo("app")); Assert.That(state.AppsOnly, Is.True); Assert.That(state.UsageSort, Is.EqualTo("processes")); });
        var saved = state.CapturePreferences().Validated();
        Assert.That(saved.Views["usage"].Top, Is.EqualTo(15));
    }

    [Test]
    public void DetailsFreezeSelectedRowAndScrollingCannotBecomeHiddenActions()
    {
        var state = new WatchState(new());
        state.SetTable(new(["Name", "Value"], [new("first", ["original", "123"], "extra\nlast")]), 3);
        state.Handle(Special(ConsoleKey.Enter), 3);
        state.SetTable(new(["Name", "Value"], [new("second", ["replacement", "456"], "")]), 3);
        state.Handle(Key('g'), 3); state.Handle(Key('p'), 3); state.Handle(Key('a'), 3);
        state.Handle(Special(ConsoleKey.End), 3); state.Handle(Special(ConsoleKey.RightArrow), 3);
        Assert.Multiple(() => { Assert.That(state.DetailLines[0], Is.EqualTo("Name: original")); Assert.That(state.Grouped, Is.False); Assert.That(state.PinCount, Is.Zero); Assert.That(state.AppsOnly, Is.False); Assert.That(state.DetailOffset, Is.GreaterThan(0)); });
        state.Handle(Special(ConsoleKey.Escape), 3); Assert.That(state.Quit, Is.False); Assert.That(state.Details, Is.False);
    }

    [Test]
    public void InteractiveSavesMergeIndependentSessionsWithoutSavingLaunchOverrides()
    {
        var directory = Path.Combine(Path.GetTempPath(), "MacMon-parity-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new CliSettingsStore(Path.Combine(directory, "prefs.json"));
            var baseline = new CliPreferences { Top = 50, ProcessSort = "memory" };
            store.SaveChanges(baseline, baseline with { UsageSort = "io" });
            store.SaveChanges(baseline, baseline with { Grouped = true });
            var actual = store.Load().Preferences;
            Assert.Multiple(() => { Assert.That(actual.UsageSort, Is.EqualTo("io")); Assert.That(actual.Grouped, Is.True); Assert.That(actual.Top, Is.EqualTo(10)); Assert.That(actual.ProcessSort, Is.EqualTo("cpu")); });
            File.WriteAllText(store.FilePath, "{invalid}");
            Assert.Throws<IOException>(() => store.SaveChanges(baseline, baseline with { Top = 0 }));
            Assert.That(File.ReadAllText(store.FilePath), Is.EqualTo("{invalid}"));
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, true); }
    }

    [Test]
    public void JobMetricsRejectReusedLifetimesAndExcludeOtherJobRootsFromWorkers()
    {
        var host = Process(42, 100, 2, "/app");
        var worker = Process(43, 110, 3, "/worker") with { ParentProcessId = 42 };
        var otherRoot = Process(44, 120, 50, "/other") with { ParentProcessId = 42 };
        var sample = Sample([host, worker, otherRoot]);
        var jobs = new MacJobs(sample.Timestamp, "caller", 501, "Aqua", true,
            [new("a", 42, 0, MacIdentity.From(host.Identity)), new("b", 44, 0, MacIdentity.From(otherRoot.Identity)), new("reused", 42, 0, new(42, "99", "UnixMicroseconds"))], false);
        var ranked = sample.Processes.Select(MacProcess.From).ToDictionary(p => p.Identity);
        var table = InteractiveWatch.JobsTable(jobs, sample, ranked, "cpu", 0, true, "", 0);
        var first = table.Rows.Single(row => row.Key == "a");
        Assert.Multiple(() => { Assert.That(first.Cells[3], Is.EqualTo("5")); Assert.That(first.Cells[6], Is.EqualTo("1")); Assert.That(first.Details, Does.Not.Contain("PID 44")); Assert.That(table.Rows.Single(row => row.Key == "reused").Cells[3], Is.EqualTo("—")); });
    }

    [TestCase(48, 13)]
    [TestCase(80, 20)]
    [TestCase(100, 28)]
    [TestCase(140, 40)]
    public async Task WatchLayoutFitsBothDimensionsAndDetailsKeepHiddenColumnsReachable(int width, int height)
    {
        await using var monitor = Monitor(); await using var lease = await monitor.Runtime.AcquireAsync(default);
        await monitor.Runtime.CurrentAsync(default);
        var state = new WatchState(new()); var view = new InteractiveWatch.WatchView(monitor, state, false); view.Poll(default);
        var text = Render(view.Render(width, height), width, height);
        var lines = text.TrimEnd('\r', '\n').Split('\n');
        Assert.That(lines.Length, Is.LessThanOrEqualTo(height));
        Assert.That(lines.Max(line => line.TrimEnd('\r').Length), Is.LessThanOrEqualTo(width));
        Assert.That(text, Does.Contain("[Q] quit"));
        state.Handle(Special(ConsoleKey.Enter), 3);
        Assert.That(state.DetailLines, Has.Some.Contains("Start token: 100"));
        if (width >= 120) Assert.That(text, Does.Contain("60 seconds").And.Contain("1 CPU %"));
    }

    [Test]
    public async Task HistoryUsesRetainedFramesAndSpaceReturnsToLatestObservation()
    {
        await using var monitor = Monitor(); await using var lease = await monitor.Runtime.AcquireAsync(default);
        await monitor.Runtime.CurrentAsync(default);
        var state = new WatchState(new()); var view = new InteractiveWatch.WatchView(monitor, state, false);
        await Task.Delay(60); view.Poll(default); view.Render(140, 40);
        state.Handle(Key('['), 4); var history = Render(view.Render(140, 40), 140, 40);
        var selected = state.HistoricalSequence;
        Assert.That(selected, Is.Not.Null); Assert.That(history, Does.Contain("HISTORY"));
        await Task.Delay(60); view.Poll(default); view.Render(140, 40);
        Assert.That(state.HistoricalSequence, Is.EqualTo(selected));
        state.Handle(Special(ConsoleKey.F4), 4); var usage = Render(view.Render(140, 40), 140, 40);
        Assert.That(usage, Does.Contain("Historical Usage"));
        state.Handle(new(' ', ConsoleKey.Spacebar, false, false, false), 4);
        Assert.That(state.HistoricalSequence, Is.Null);
    }

    [Test]
    public async Task WideSummaryUsesExactResourcePaletteAndNoColorKeepsMarkers()
    {
        await using var monitor = Monitor(); await using var lease = await monitor.Runtime.AcquireAsync(default);
        await monitor.Runtime.CurrentAsync(default);
        var state = new WatchState(new()); var view = new InteractiveWatch.WatchView(monitor, state, false); view.Poll(default);
        var ansi = Render(view.Render(140, 40), 140, 40, true);
        foreach (var rgb in new[] { "253;108;15", "17;149;253", "252;234;29", "220;119;251", "0;242;195", "38;79;120" }) Assert.That(ansi, Does.Contain(rgb));
        var plain = Render(view.Render(140, 40), 140, 40);
        Assert.That(plain.Contains("\x1b", StringComparison.Ordinal), Is.False);
        Assert.That(plain, Does.Contain(">F1 Processes"));
        Assert.That(plain, Does.Contain("> "));
        var capture = Environment.GetEnvironmentVariable("MACMON_TERMINAL_PREVIEW");
        if (capture is not null) File.WriteAllText(capture, ansi);
    }

    [Test]
    public async Task AllAndAppFilterApplyBeforeLimitsAndJobsCanBePinned()
    {
        await using var monitor = Monitor(); await using var lease = await monitor.Runtime.AcquireAsync(default); await monitor.Runtime.CurrentAsync(default);
        var state = new WatchState(new(Top: 0, AppsOnly: true)); var view = new InteractiveWatch.WatchView(monitor, state, false); view.Poll(default); view.Render(140, 40);
        Assert.That(state.Table.Rows, Has.Count.EqualTo(1)); Assert.That(state.Table.Rows[0].Cells[1], Is.EqualTo("app"));
        state.Handle(Special(ConsoleKey.F2), 5);
        state.SetTable(new(["Label", "PID", "State"], [new("job", ["job", "42", "Running"], "")]), 4);
        state.Handle(Key('p'), 4); state.Handle(Key('n'), 4);
        state.SetTable(new(["Label", "PID", "State"], [new("job", ["job", "42", "Running"], "")]), 4);
        Assert.That(state.Table.Rows.Single().Cells[0], Is.EqualTo("* job"));
        Assert.That(state.CapturePreferences().JobPins, Is.EqualTo(new[] { "job" }));
    }

    [Test]
    public void WideUnicodeNamesUseTerminalCellWidthsAndPanningPreservesTextElements()
    {
        var fitted = TerminalAppearance.Fit("日本語😀", 12);
        Assert.That(new Spectre.Console.Rendering.Segment(fitted).CellCount(), Is.EqualTo(12));
        Assert.That(TerminalAppearance.Pan("日本語😀suffix", 6), Is.EqualTo("😀suffix"));
    }

    [TestCase("snapshot")]
    [TestCase("processes")]
    public async Task ScriptAllAndAppOnlyPreserveNativeMetricsAndMcpBounds(string command)
    {
        var output = new StringWriter();
        var result = await CliCommand.Create(Monitor, output, new StringWriter()).Parse([command, "--top", "0", "--apps-only", "--format", "json"]).InvokeAsync();
        Assert.That(result, Is.Zero);
        using var json = JsonDocument.Parse(output.ToString());
        Assert.That(json.RootElement.GetProperty("returnedCount").GetInt32(), Is.EqualTo(1));
        Assert.That(output.ToString(), Does.Contain("residentBytes"));
        await using var monitor = Monitor();
        Assert.ThrowsAsync<ArgumentException>(async () => await monitor.SnapshotAsync("cpu", "", 0, default));
    }

    [Test]
    public async Task EvictedHistoryDoesNotFallBackToLiveProcesses()
    {
        await using var monitor = Monitor(); await using var lease = await monitor.Runtime.AcquireAsync(default); await monitor.Runtime.CurrentAsync(default);
        var state = new WatchState(new()); var view = new InteractiveWatch.WatchView(monitor, state, false); view.Poll(default);
        state.HistoricalSequence = -1;
        var text = Render(view.Render(140, 40), 140, 40);
        Assert.That(text, Does.Contain("HISTORY").And.Contain("Resources unavailable"));
        Assert.That(state.Table.Rows.All(row => row.Cells.All(cell => cell != "app")), Is.True);
    }

    [Test]
    public void PerTabFieldMergesPreserveConcurrentChangesAndLaunchOnlyLimits()
    {
        var directory = Path.Combine(Path.GetTempPath(), "MacMon-parity-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new CliSettingsStore(Path.Combine(directory, "prefs.json"));
            var before = new CliPreferences { Views = new() { ["processes"] = new(50) } };
            store.SaveChanges(before, before with { Views = new() { ["processes"] = new(50, "needle") } });
            store.SaveChanges(before, before with { Views = new() { ["processes"] = new(50, "", true) } });
            var actual = store.Load().Preferences.Views["processes"];
            Assert.That(actual, Is.EqualTo(new CliViewPreferences(10, "needle", true)));
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, true); }
    }

    private static MacMonitor Monitor() => new(() => new Source(), _ => throw new NotSupportedException(), _ => throw new NotSupportedException(), TimeSpan.FromMilliseconds(10));
    private static ProcessUsage Process(int pid, long start, double cpu, string path) => new(pid, start, pid == 42 ? "app" : "worker", cpu, 1024 * 1024, 1000) { LifetimeDomain = ProcessLifetimeDomain.UnixMicroseconds, ImagePath = path, ThreadCount = 3 };
    private static MonitorSample Sample(ProcessUsage[] processes) => new(DateTimeOffset.UtcNow, 25, processes, 0, MonotonicTimestamp: Stopwatch.GetTimestamp()) { IntervalSeconds = .01,
        Resources = new() { UsedMemoryBytes = 8UL * 1024 * 1024 * 1024, TotalMemoryBytes = 16UL * 1024 * 1024 * 1024, GpuPercent = 10, DiskActivePercent = 20, ReceiveBytesPerSecond = 12000, SendBytesPerSecond = 1000 } };
    private sealed class Source : IFrameSource
    {
        public CapturedFrame Capture(SamplingOptions options) => new(Sample([Process(42, 100, 2, "/Applications/Demo.app/Contents/MacOS/Demo"), Process(43, 101, 1, "/usr/bin/worker")]));
        public void Reset() { }
        public void Dispose() { }
    }
}

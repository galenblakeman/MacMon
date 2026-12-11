using System.Diagnostics;
using System.Net;
using MacMon.Cli;
using MacMon.Runtime;
using MonCore.Headless;
using MonCore.Monitoring;
using MonCore.Terminal;
using NUnit.Framework;
using Spectre.Console;

namespace MacMon.Hosts.Tests;

[TestFixture]
public sealed class WatchTests
{
    [Test]
    public async Task RedirectedWatchExplainsTerminalRequirementBeforeCreatingCollector()
    {
        var created = false;
        var error = new StringWriter();
        var result = await CliCommand.Create(() => { created = true; throw new InvalidOperationException(); },
            new StringWriter(), error).Parse(["watch", "--no-settings"]).InvokeAsync();
        Assert.Multiple(() =>
        {
            Assert.That(result, Is.EqualTo(1));
            Assert.That(created, Is.False);
            Assert.That(error.ToString(), Does.Contain("interactive terminal").And.Contain("snapshot --format json"));
        });
    }

    [Test]
    public async Task WatchParserPassesOptionsAndRejectsSortForWrongTab()
    {
        WatchOptions? observed = null;
        var root = CliCommand.Create(output: new StringWriter(), error: new StringWriter(),
            runWatch: (options, _) => { observed = options; return Task.FromResult(0); });
        var good = await root.Parse(["watch", "--no-settings", "--top", "50", "--tab", "usage", "--sort", "io", "--filter", "worker", "--no-color"]).InvokeAsync();
        Assert.That(good, Is.Zero);
        Assert.That(observed, Is.EqualTo(new WatchOptions(50, "io", "worker", "usage", true, Monitoring: new(Traffic: true))));
        observed = null;
        var bad = await root.Parse(["watch", "--no-settings", "--tab", "hardware", "--sort", "cpu"]).InvokeAsync();
        Assert.Multiple(() => { Assert.That(bad, Is.Not.Zero); Assert.That(observed, Is.Null); });
    }

    [Test]
    public void SearchConsumesQuitKeysAndEscapeRestoresAppliedFilter()
    {
        var state = new WatchState(new(Filter: "initial"));
        state.Handle(Key('/'), 5);
        state.Handle(Key('q'), 5);
        Assert.That(state.Quit, Is.False);
        Assert.That(state.Filter, Is.EqualTo("initial"));
        state.Handle(new('\r', ConsoleKey.Enter, false, false, false), 5);
        Assert.That(state.Filter, Is.EqualTo("initialq"));
        state.Handle(Key('/'), 5); state.Handle(Key('x'), 5);
        state.Handle(new('\u001b', ConsoleKey.Escape, false, false, false), 5);
        Assert.Multiple(() => { Assert.That(state.Draft, Is.EqualTo("initialq")); Assert.That(state.Editing, Is.False); });
    }

    [Test]
    public void SelectionFollowsFullLifetimeAndCannotTransferToReusedPid()
    {
        var state = new WatchState(new());
        state.SetTable(Rows("UnixMicroseconds:42:100", "UnixMicroseconds:50:300"), 1);
        state.SetTable(Rows("UnixMicroseconds:50:300", "UnixMicroseconds:42:200"), 1);
        Assert.That(state.SelectedKey, Is.EqualTo("UnixMicroseconds:50:300"));
        state.Handle(new('\0', ConsoleKey.End, false, false, false), 1);
        Assert.That(state.SelectedKey, Is.EqualTo("UnixMicroseconds:42:200"));
        Assert.That(state.Offset, Is.EqualTo(1));
        state.SetTable(Rows("UnixMicroseconds:42:200", "UnixMicroseconds:50:300"), 10);
        Assert.That(state.Offset, Is.Zero);
        Assert.That(state.SelectedKey, Is.EqualTo("UnixMicroseconds:42:200"));
    }

    [Test]
    public void TabSelectionAndSortsAreIndependentAndPauseDoesNotQuit()
    {
        var state = new WatchState(new());
        state.SetTable(Rows("a", "b"), 1);
        state.Handle(new('\0', ConsoleKey.DownArrow, false, false, false), 1);
        state.Handle(Key('s'), 1);
        state.Handle(new('\0', ConsoleKey.F4, false, false, false), 1);
        state.SetTable(Rows("usage-a", "usage-b"), 1);
        state.Handle(Key('s'), 1);
        state.Handle(new(' ', ConsoleKey.Spacebar, false, false, false), 1);
        state.Handle(new('\0', ConsoleKey.F1, false, false, false), 1);
        state.SetTable(Rows("a", "b"), 1);
        Assert.Multiple(() =>
        {
            Assert.That(state.ProcessSort, Is.EqualTo("memory"));
            Assert.That(state.UsageSort, Is.EqualTo("io"));
            Assert.That(state.SelectedKey, Is.EqualTo("b"));
            Assert.That(state.Paused, Is.True);
            Assert.That(state.Quit, Is.False);
        });
    }

    [Test]
    public void LiveProcessRankingDropsExitedLifetimesBeforeApplyingTopLimit()
    {
        var old = new ProcessUsage(42, 100, "old", 90, 4096) { LifetimeDomain = ProcessLifetimeDomain.UnixMicroseconds };
        var current = old with { CreationTicks = 200, Name = "current", CpuPercent = 1 };
        var before = Frame(1, [old]);
        var after = Frame(2, [current]);
        var selected = InteractiveWatch.Processes([before, after], after, "cpu", "", 1);
        Assert.That(selected.Single().Identity.StartToken, Is.EqualTo("200"));
    }

    [Test]
    public void ConnectionSearchAppliesBeforeRowLimitAndUsesFullOwnerIdentity()
    {
        var process = new ProcessUsage(42, 100, "wanted", 1) { LifetimeDomain = ProcessLifetimeDomain.UnixMicroseconds };
        var matching = new NetworkConnection(42, 100, TransportProtocol.Tcp, new(IPAddress.Loopback, 80))
            { LifetimeDomain = ProcessLifetimeDomain.UnixMicroseconds };
        var wrongDomain = matching with { LifetimeDomain = ProcessLifetimeDomain.WindowsFileTime };
        var current = Frame(1, [process]);
        current = current with { Frame = current.Frame with { Connections = new([wrongDomain, matching], new(true), new(true)) } };
        var selected = InteractiveWatch.Connections(current, "wanted", 1);
        Assert.Multiple(() =>
        {
            Assert.That(selected.Connections, Has.Count.EqualTo(1));
            Assert.That(selected.Connections[0].Connection.LifetimeDomain, Is.EqualTo(ProcessLifetimeDomain.UnixMicroseconds));
        });
    }

    [TestCase(48, 12)]
    [TestCase(80, 24)]
    [TestCase(140, 40)]
    [TestCase(20, 6)]
    public async Task WatchRendersWithinTerminalSizesAndPauseFreezesPublishedState(int width, int height)
    {
        await using var monitor = new MacMonitor(() => new Source(), _ => throw new NotSupportedException(),
            _ => throw new NotSupportedException(), TimeSpan.FromMilliseconds(10));
        await using var lease = await monitor.Runtime.AcquireAsync(default);
        await monitor.Runtime.CurrentAsync(default);
        var state = new WatchState(new());
        var view = new InteractiveWatch.WatchView(monitor, state, false);
        view.Poll(default);
        var output = new StringWriter();
        var console = AnsiConsole.Create(new AnsiConsoleSettings { Out = new AnsiConsoleOutput(output), Ansi = AnsiSupport.No });
        console.Profile.Capabilities.Ansi = false; console.Profile.Width = width;
        console.Profile.Height = height;
        console.Write(view.Render(width, height));
        Assert.That(output.ToString(), Does.Contain("MacMon"));
        Assert.That(output.ToString().Split('\n').Max(line => line.TrimEnd('\r').Length), Is.LessThanOrEqualTo(width));
        state.Handle(new(' ', ConsoleKey.Spacebar, false, false, false), 1);
        Assert.That(view.Poll(default), Is.False);
    }

    private static ConsoleKeyInfo Key(char c) => new(c, ConsoleKey.NoName, false, false, false);
    private static TerminalTable Rows(params string[] keys) => new(["Name"], keys.Select(key => new TerminalRow(key, [key], "")).ToArray());
    private static PublishedFrame Frame(long sequence, ProcessUsage[] processes) => new(sequence,
        new(new MonitorSample(DateTimeOffset.UtcNow, 20, processes, 0, MonotonicTimestamp: Stopwatch.GetTimestamp())
            { IntervalSeconds = 1 }), Stopwatch.GetTimestamp());
    private sealed class Source : IFrameSource
    {
        public CapturedFrame Capture(SamplingOptions options) => Frame(1,
            [new(42, 123, "worker", 25, 4096) { LifetimeDomain = ProcessLifetimeDomain.UnixMicroseconds }]).Frame;
        public void Reset() { }
        public void Dispose() { }
    }
}

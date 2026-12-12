using MacMon.Cli;
using MacMon.Runtime;
using MonCore.Monitoring;
using MonCore.MacOS;
using MonCore.Terminal;
using Spectre.Console;
using NUnit.Framework;

namespace MacMon.Hosts.Tests;

[TestFixture]
public sealed class CliRefactoringTests
{
    // RFC 8032, Ed25519 test vector 1: an empty message with a valid detached signature.
    [TestCase(false)]
    [TestCase(true)]
    public async Task NativeUpdateVerificationRejectsTamperedSignatures(bool tampered)
    {
        if (!OperatingSystem.IsMacOS()) Assert.Ignore("The update verifier is a macOS helper.");
        var key = Convert.FromHexString("d75a980182b10ab7d54bfed3c964073a0ee172f3daa62325af021a68f707511a");
        var signature = Convert.FromHexString("e5564300c360ac729086e2cc806e828a84877f1eb8e5d974d873e065224901555fb8821590a33bacc61e39701cf9b46bd25bf5f0595bbe24655141438e7a100b");
        if (tampered) signature[0] ^= 1;
        var valid = await UpdateCommand.VerifyAsync(Convert.ToBase64String(key), Convert.ToBase64String(signature), [], default);
        Assert.That(valid, Is.EqualTo(!tampered));
    }

    [Test]
    public void CancelledUpdateVerificationRemovesTemporaryManifest()
    {
        if (!OperatingSystem.IsMacOS()) Assert.Ignore("The update verifier is a macOS helper.");
        var before = Directory.GetFiles(Path.GetTempPath(), "MacMon-cli-update-*.json");
        using var stop = new CancellationTokenSource(); stop.Cancel();
        Assert.That(async () => await UpdateCommand.VerifyAsync("invalid", "invalid", [], stop.Token), Throws.InstanceOf<OperationCanceledException>());
        Assert.That(Directory.GetFiles(Path.GetTempPath(), "MacMon-cli-update-*.json"), Is.EquivalentTo(before));
    }
    private sealed class Source : IFrameSource
    {
        internal bool Disposed;
        public CapturedFrame Capture(SamplingOptions options) => new(new MonitorSample(DateTimeOffset.UtcNow, 10, [], 0));
        public void Reset() { }
        public void Dispose() => Disposed = true;
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task WatchSessionDisposesSourcesAndReleasesRecordingAndPreferenceWriters(bool persist)
    {
        var folder = Directory.CreateTempSubdirectory("MacMon-cli-lifecycle-").FullName;
        try
        {
            var source = new Source();
            var store = persist ? new CliSettingsStore(Path.Combine(folder, "preferences.json")) : null;
            var options = new WatchOptions(Recording: persist ? new(Path.Combine(folder, "capture")) : null);
            var output = new StringWriter(); var errors = new StringWriter();
            var console = AnsiConsole.Create(new AnsiConsoleSettings { Out = new AnsiConsoleOutput(output), Ansi = AnsiSupport.No });
            var result = await InteractiveWatch.RunSessionAsync(options,
                () => new MacMonitor(() => source, _ => throw new NotSupportedException(), _ => throw new NotSupportedException()),
                console, errors, default, store, store?.Load(), (_, state, view, preferences, _) =>
                {
                    state.Handle(new('g', ConsoleKey.NoName, false, false, false), 5);
                    Assert.That(InteractiveWatch.FlushPreferences(preferences, view), Is.False);
                    Assert.That(view.SettingsSaveFailed, Is.False);
                });
            Assert.That(result, Is.Zero);
            Assert.That(source.Disposed, Is.True);
            Assert.That(errors.ToString(), Is.Empty);
            if (persist)
            {
                Assert.That(store!.Load().Preferences.Grouped, Is.True);
                Assert.That(File.Exists(Path.Combine(folder, "capture", ".macmon-cli-recording.json")), Is.True);
                using var released = File.Open(Path.Combine(folder, "capture", ".macmon-cli-recording.lock"), FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            }
        }
        finally { Directory.Delete(folder, true); }
    }

    [Test]
    public async Task NativeDetailsRejectUnverifiedLifetimeAndHistoricalDetailsNeverReadCurrentMetadata()
    {
        await using var monitor = new MacMonitor(() => throw new AssertionException("No sampling needed"), _ => throw new NotSupportedException(), _ => throw new NotSupportedException());
        var state = new WatchState(new());
        var process = new ProcessUsage(1, 100, "unverified", 0) { LifetimeDomain = ProcessLifetimeDomain.UnixMicroseconds };
        state.SetTable(new(["Name"], [new TerminalRow("target", ["unverified"], "") { Process = process }]), 5);
        state.Handle(new('\r', ConsoleKey.Enter, false, false, false), 5);
        var view = new InteractiveWatch.WatchView(monitor, state, false);
        for (var i = 0; i < 100 && !state.DetailLines.Any(line => line.Contains("lifetime/path verification", StringComparison.Ordinal)); i++)
        { view.Poll(default); await Task.Delay(5); }
        Assert.That(state.DetailLines.Any(line => line.Contains("lifetime/path verification", StringComparison.Ordinal)), Is.True);
        state.Handle(new('\u001b', ConsoleKey.Escape, false, false, false), 5);
        state.HistoricalSequence = 1;
        state.Handle(new('\r', ConsoleKey.Enter, false, false, false), 5);
        view.Poll(default);
        Assert.That(state.DetailLines.Last(), Does.StartWith("Historical observation:"));
        var lines = InteractiveWatch.WatchView.NativeDetailLines(new(process.Identity, DateTimeOffset.UnixEpoch, 1024, 3, -5));
        Assert.That(lines, Does.Contain("Open files: 3").And.Contain("Unix nice: -5"));
    }

    [Test]
    public void TableAndCsvProjectionsPreserveUnavailableReadingsAndSourceMetadata()
    {
        var now = DateTimeOffset.UnixEpoch;
        object[] results =
        [
            new MacJobs(now, "caller only", null, null, true, [new("fixture", null, 0, null)], false),
            new MacSensors("unavailable", Guid.Empty, null, false, null, null, "unknown", null, null, [], new("unavailable", null, null, null), new("unavailable", null, null, null)),
            new MacHardware(now, null, null, null, null, null, null, null, null, Array.Empty<object>(), Array.Empty<object>(), ["Processor"]),
            new MacHistoricalEvents(now, now, [new("unifiedLog", "partial")], true, new(0, 0, 0, 0, 0), 1, 0, null, "private text omitted", [new(now, "unifiedLog", "error", "error", null, null)]),
            new MacArchivedUsage("UTC", new(2026, 1, 1), new(2026, 1, 1), now, now, null, null, 0, 0, 0, 0, []),
            new MacResourceTrends("Cpu", "%", "average", now, now, null, null, 0, 0, null, false, null, null, []),
            new MacIncidentList([], true, 1),
            new MacIncident(1, "Cpu", 0, 0, null, null, 0, null, false, false, false, 0, false, [], "unavailable", []),
            new MacDetailedHistory(now, now, null, null, 0, 0, null, "unavailable", "omitted", [])
        ];
        foreach (var data in results)
        {
            var table = CliCommand.Table(data, "ok");
            Assert.That(table.Columns, Is.Not.EqualTo(new[] { "Status" }), data.GetType().Name);
            var csv = new StringWriter();
            CliCsv.Write(csv, new(null, data, Historical: true), now, "onDemand");
            Assert.That(csv.ToString(), Does.Contain("row_present").And.Contain("onDemand"), data.GetType().Name);
            Assert.That(csv.ToString().Split(Environment.NewLine)[1], Does.EndWith(data is MacJobs or MacSensors or MacHardware or MacHistoricalEvents ? "\"true\"" : "\"false\""));
        }
    }

    [Test]
    public async Task JobsWatchPublishesCallerInventoryAndRetainsUnavailableMetricsWithoutAHostIdentity()
    {
        var context = new LaunchdContext(Guid.NewGuid(), 501, "fixture");
        await using var monitor = new MacMonitor(() => new Source(), _ => throw new NotSupportedException(),
            _ => Task.FromResult(new LaunchdSnapshot(DateTimeOffset.UtcNow, context, [new(new(context, "fixture.job"), null, 0)])));
        await using var lease = await monitor.Runtime.AcquireAsync(default);
        await monitor.Runtime.CurrentAsync(default);
        var state = new WatchState(new(Tab: "jobs"));
        var view = new InteractiveWatch.WatchView(monitor, state, false);
        for (var i = 0; i < 100 && !state.Table.Rows.Any(row => row.Key == "fixture.job"); i++)
        { view.Poll(default); view.Render(140, 35); await Task.Delay(5); }
        var row = state.Table.Rows.Single(row => row.Key == "fixture.job");
        Assert.That(row.Cells[2], Is.EqualTo("Not running"));
        Assert.That(row.Cells[3..6], Is.EqualTo(new[] { "—", "—", "—" }));
        Assert.That(state.Table.Note, Does.Contain("Caller's bootstrap context only"));
        await view.FinishAsync();
    }

}

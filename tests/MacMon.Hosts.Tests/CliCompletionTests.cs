using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using MacMon.Cli;
using MacMon.Runtime;
using MonCore.Headless;
using MonCore.MacOS;
using MonCore.Monitoring;
using MonCore.Terminal;
using NUnit.Framework;
using Spectre.Console;

namespace MacMon.Hosts.Tests;

[TestFixture]
public sealed class CliCompletionTests
{
    private string _directory = null!;
    private CultureInfo _culture = null!, _uiCulture = null!;
    [SetUp] public void Setup() { _directory = Path.Combine(Path.GetTempPath(), "MacMon-completion-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(_directory); _culture = CultureInfo.CurrentCulture; _uiCulture = CultureInfo.CurrentUICulture; CliText.Apply("en"); }
    [TearDown] public void Cleanup() { CliText.Apply("en"); CultureInfo.CurrentCulture = _culture; CultureInfo.CurrentUICulture = _uiCulture; Directory.Delete(_directory, true); }
    private static ConsoleKeyInfo Key(char c) => new(c, ConsoleKey.NoName, false, false, false);
    private static ConsoleKeyInfo Special(ConsoleKey key) => new('\0', key, false, false, false);
    private static string Render(Spectre.Console.Rendering.IRenderable value, int width, int height, bool color = false)
    {
        var output = new StringWriter(); var console = AnsiConsole.Create(new AnsiConsoleSettings { Out = new AnsiConsoleOutput(output), Ansi = color ? AnsiSupport.Yes : AnsiSupport.No, ColorSystem = color ? ColorSystemSupport.TrueColor : ColorSystemSupport.NoColors });
        console.Profile.Capabilities.Ansi = color; console.Profile.Width = width; console.Profile.Height = height; console.Write(value); return output.ToString();
    }
    private static ProcessUsage Process(int pid, long start, string path, double cpu = 10) => new(pid, start, "demo", cpu, 1024, 1000)
        { LifetimeDomain = ProcessLifetimeDomain.UnixMicroseconds, ImagePath = path, StartedAtUtc = DateTimeOffset.UnixEpoch.AddSeconds(start), ThreadCount = 2 };
    private static PublishedFrame Frame(params ProcessUsage[] processes)
    {
        var sample = new MonitorSample(DateTimeOffset.UtcNow, 30, processes, 0, MonotonicTimestamp: Stopwatch.GetTimestamp()) { IntervalSeconds = 1, IntervalCpuTicks = TimeSpan.TicksPerSecond };
        return new(1, new(sample), sample.MonotonicTimestamp);
    }
    private static MacMonitor Monitor() => new(() => new Source(), _ => throw new NotSupportedException(), _ => Task.FromResult(Jobs()), TimeSpan.FromMilliseconds(20));
    private static LaunchdSnapshot Jobs() => new(DateTimeOffset.UtcNow, new(Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa"), 501, "Aqua"),
        [new(new(new(Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa"), 501, "Aqua"), "test.demo"), 42, 0, new(42, 100, ProcessLifetimeDomain.UnixMicroseconds))]);
    private sealed class Source : IFrameSource
    {
        public CapturedFrame Capture(SamplingOptions options) => Frame(Process(42, 100, "/Applications/Demo.app/Contents/MacOS/Demo"), Process(43, 101, "/Applications/Demo.app/Contents/MacOS/Demo")).Frame;
        public void Reset() { } public void Dispose() { }
    }

    [Test]
    public async Task ConnectionsShowsAllMetricsAndWrapsAfterHardware()
    {
        await using var monitor = Monitor();
        await using var lease = await monitor.Runtime.AcquireAsync(default);
        await monitor.Runtime.CurrentAsync(default);
        var state = new WatchState(new(Tab: "connections"));
        var view = new InteractiveWatch.WatchView(monitor, state, false);
        view.Poll(default);
        state.Handle(Key('4'), 5);
        var text = Render(view.Render(100, 28), 100, 28);
        Assert.That(text, Does.Contain("TCP").And.Contain("UDP").And.Contain("RX/s").And.Contain("TX/s")
            .And.Contain("Received").And.Contain("Sent"));
        // The header contains the hostname, which may legitimately include "F6".
        var tabs = text.Split('\n')[1];
        Assert.That(tabs, Does.Contain("F1 Processes").And.Contain("F2 Jobs").And.Contain(">F3 Connections")
            .And.Contain("F4 Usage").And.Contain("F5 Hardware").And.Not.Contain("F6"));
        Assert.That(state.ConnectionSort, Is.EqualTo("sent"));
        state.Handle(Special(ConsoleKey.F5), 5);
        state.Handle(Special(ConsoleKey.Tab), 5);
        Assert.That(state.Tab, Is.EqualTo("processes"));
    }

    [Test]
    public async Task HelpScrollsAndShortLayoutsKeepTabsAndQuitWithAnActiveFilter()
    {
        await using var monitor = Monitor(); await using var lease = await monitor.Runtime.AcquireAsync(default); await monitor.Runtime.CurrentAsync(default);
        var state = new WatchState(new(Filter: "demo")); var view = new InteractiveWatch.WatchView(monitor, state, false); view.Poll(default);
        var shortText = Render(view.Render(48, 13), 48, 13);
        Assert.That(shortText, Does.Contain("F1").And.Contain("F5").And.Contain("[Q] quit"));
        state.Handle(Key('?'), 5); view.Render(80, 16); state.Handle(Special(ConsoleKey.End), 5);
        var last = Render(view.Render(80, 16), 80, 16);
        Assert.That(state.DetailOffset, Is.GreaterThan(0)); Assert.That(last, Does.Contain("separate from the GUI"));
        state.Handle(Special(ConsoleKey.Home), 5); Assert.That(Render(view.Render(80, 16), 80, 16), Does.Contain("CLI keyboard help"));
    }

    [Test]
    public async Task ResizeRevealsActiveSortAndEnabledTogglesAreGreen()
    {
        await using var monitor = Monitor(); await using var lease = await monitor.Runtime.AcquireAsync(default); await monitor.Runtime.CurrentAsync(default);
        var state = new WatchState(new(Sort: "threads", Grouped: true)); var view = new InteractiveWatch.WatchView(monitor, state, false); view.Poll(default); view.Render(140, 40);
        Assert.That(Render(view.Render(48, 20), 48, 20), Does.Contain("Threads"));
        var colored = Render(view.Render(140, 40), 140, 40, true);
        Assert.That(colored, Does.Contain("63;185;80").And.Contain("135;149;165"));
    }

    [Test]
    public async Task HardwareRefreshCompletesWhileDisplayIsPaused()
    {
        var reads = 0;
        await using var monitor = new MacMonitor(() => new Source(), _ => { Interlocked.Increment(ref reads); throw new NotSupportedException(); }, _ => Task.FromResult(Jobs()), TimeSpan.FromMilliseconds(20));
        await using var lease = await monitor.Runtime.AcquireAsync(default); await monitor.Runtime.CurrentAsync(default);
        var state = new WatchState(new(Tab: "hardware")); var view = new InteractiveWatch.WatchView(monitor, state, false);
        state.Handle(new(' ', ConsoleKey.Spacebar, false, false, false), 5); state.Handle(Key('r'), 5);
        view.Poll(default); await Task.Delay(30); view.Poll(default);
        Assert.That(reads, Is.GreaterThan(0)); Assert.That(state.Paused, Is.True);
    }

    [Test]
    public async Task NoSaveLoadsExplicitPreferencesAndSettingsSetDoesNotCreateACollector()
    {
        var path = Path.Combine(_directory, "preferences.json"); var store = new CliSettingsStore(path);
        store.Save(new() { Top = 50, TrafficEnabled = true, TrafficSeconds = 60 }, store.Load());
        WatchOptions? observed = null;
        var root = CliCommand.Create(output: new StringWriter(), error: new StringWriter(), runWatch: (o, _) => { observed = o; return Task.FromResult(0); });
        Assert.That(await root.Parse(["watch", "--no-save", "--settings", path]).InvokeAsync(), Is.Zero);
        Assert.That(observed!.Top, Is.EqualTo(50)); Assert.That(observed.Monitoring?.Traffic, Is.True);
        Assert.That(await root.Parse(["watch", "--no-save", "--settings", path, "--traffic", "false"]).InvokeAsync(), Is.Zero);
        Assert.That(new WatchState(observed!, store.Load().Preferences).TrafficEnabled, Is.False);
        var bytes = File.ReadAllBytes(path);
        Assert.That(await root.Parse(["watch", "--no-settings", "--settings", path]).InvokeAsync(), Is.Zero); Assert.That(observed!.Top, Is.EqualTo(10));
        Assert.That(File.ReadAllBytes(path), Is.EqualTo(bytes));
        var created = false; var output = new StringWriter();
        var cli = CliCommand.Create(() => { created = true; throw new Exception(); }, output, new StringWriter());
        Assert.That(await cli.Parse(["settings", "set", "--settings", path, "--network=false", "--traffic-seconds", "1800", "--format", "json"]).InvokeAsync(), Is.Zero);
        Assert.That(created, Is.False); Assert.That(store.Load().Preferences.TrafficEnabled, Is.False); Assert.That(store.Load().Preferences.TrafficSeconds, Is.EqualTo(1800));
    }

    [Test]
    public void ConnectionGroupsSumExactPathsKeepDifferentExecsSeparateAndHonorLifetimeOwnership()
    {
        var first = Process(42, 100, "/App"); var second = Process(43, 101, "/App"); var other = Process(44, 102, "/app");
        var frame = Frame(first, second, other);
        var sockets = new[] { new NetworkConnection(42, 100, TransportProtocol.Tcp, new(IPAddress.Loopback, 80)) { LifetimeDomain = first.LifetimeDomain },
            new NetworkConnection(43, 101, TransportProtocol.Udp, new(IPAddress.Loopback, 53)) { LifetimeDomain = second.LifetimeDomain } };
        var readings = new[] { new ProcessNetworkReading(42, 100, 100, 20, 1, 2) { LifetimeDomain = first.LifetimeDomain, ImagePath = "/App", IsCurrent = true },
            new ProcessNetworkReading(43, 101, 200, 30, 3, 4) { LifetimeDomain = second.LifetimeDomain, ImagePath = "/App", IsCurrent = true },
            new ProcessNetworkReading(44, 102, 400, 50, 5, 6) { LifetimeDomain = other.LifetimeDomain, ImagePath = "/app", IsCurrent = true } };
        var network = new ProcessNetworkFrame(frame.ObservedAt, Stopwatch.Frequency, ProcessNetworkQuality.Provisional, readings) { ObservationSessionId = Guid.NewGuid(), Owners = [first, second, other] };
        frame = frame with { Frame = frame.Frame with { Connections = new(sockets, new(true), new(true)), ObservedNetwork = network } };
        var quality = new MacTraffic(network.ObservationSessionId, true, 0, "Provisional", "", "all", []);
        var table = InteractiveWatch.BuildConnectionGroups(frame, quality, null, 0, false, false, "", "received");
        Assert.That(table.Rows, Has.Count.EqualTo(2)); var combined = table.Rows.Single(row => row.PinIdentity == "path:/App");
        Assert.That(combined.Cells, Is.EqualTo(new[] { "demo (42, 43)", "1", "1", "4", "6", "300", "50" }));
        Assert.That(combined.Details, Does.Not.Contain("127.0.0.1"));
        var limited = InteractiveWatch.BuildConnectionGroups(frame, quality, null, 60, false, false, "", "received");
        Assert.That(limited.Rows.Single(row => row.PinIdentity == "path:/App").Cells[5], Is.EqualTo("—"));
        var state = new WatchState(new(Tab: "connections")); state.SetTable(table, 5); state.Handle(Key('p'), 5);
        Assert.That(state.CapturePreferences().ConnectionPins, Has.Length.EqualTo(1));
    }

    [Test]
    public void ExecutablePinsFollowAllMatchingLifetimesWhileLegacyPinsStayLifetimeBound()
    {
        var p = Process(42, 100, "/App");
        var state = new WatchState(new(), bootScope: Guid.NewGuid().ToString("D"));
        TerminalTable Table(params ProcessUsage[] processes) => new(["PID", "Name"], processes.Select(x => new TerminalRow(x.Identity.ToString(), [x.ProcessId.ToString(), x.Name], "", x) { PinIdentity = "path:" + x.ImagePath, PinName = x.Name }).ToArray());
        state.SetTable(Table(p), 5); state.Handle(Key('p'), 5);
        state.SetTable(Table(p with { CreationTicks = 200 }, Process(43, 201, "/App")), 5);
        Assert.That(state.Table.Rows, Has.Count.EqualTo(2)); Assert.That(state.Table.Rows.All(row => row.Cells[1].StartsWith("* ", StringComparison.Ordinal)), Is.True);
    }

    [TestCase("fr", "Changer de vue")]
    [TestCase("ja", "表示を切り替え")]
    [TestCase("de", "Ansicht wechseln")]
    [TestCase("zh-Hans", "切换视图")]
    public void CliLanguagesTranslateHelpWhileCsvAndIdentifiersRemainInvariant(string language, string translated)
    {
        CliText.Initialize(["--language", language]); Assert.That(CliText.Get("Switch views"), Is.EqualTo(translated));
        if (language == "fr") Assert.That(TerminalAppearance.Bytes(1536), Does.Contain("1,5"));
        var output = new StringWriter(); CliCsv.Write(output, new(null, new MacUsage(DateTimeOffset.UnixEpoch, "", [new("app", 15, 1.5, 1, 1)]), Count: 1), DateTimeOffset.UnixEpoch, "historical");
        Assert.That(output.ToString(), Does.Contain("cpu_ticks").And.Contain("1.5"));
    }

    [Test]
    public async Task JobsJsonIncludesNativeMetricsAndObservedWorkers()
    {
        var output = new StringWriter(); var code = await CliCommand.Create(Monitor, output, new StringWriter()).Parse(["jobs", "--duration", "1", "--workers", "--sort", "memory", "--format", "json"]).InvokeAsync();
        Assert.That(code, Is.Zero); using var json = JsonDocument.Parse(output.ToString()); var job = json.RootElement.GetProperty("data").GetProperty("jobs")[0];
        Assert.That(job.GetProperty("identity").GetProperty("domain").GetString(), Is.EqualTo("UnixMicroseconds"));
        Assert.That(job.GetProperty("residentBytes").GetUInt64(), Is.EqualTo(1024)); Assert.That(job.GetProperty("cpuPercent").GetDouble(), Is.EqualTo(10));
    }

    [Test]
    public async Task InvestigationSelectsPeakAndRejectsNearestTimeOutsideTolerance()
    {
        var path = Path.Combine(_directory, "sample.mmincident"); var first = Frame(Process(42, 100, "/App")).Frame.Full;
        var second = first with { Timestamp = first.Timestamp.AddSeconds(1), MonotonicTimestamp = first.MonotonicTimestamp + Stopwatch.Frequency, TotalCpuPercent = 80 };
        new IncidentRecording(IncidentRecording.CurrentVersion, Stopwatch.Frequency, [new(first, null, [], null, null), new(second, null, [], null, null)], CaptureMetric.Cpu, 0).Save(path);
        var archives = new MacArchives(_directory);
        var result = await archives.InvestigateAsync(path, "incident", "Cpu", null, null, true, default);
        Assert.That(((MacInvestigation)result.Data!).SelectedIndex, Is.EqualTo(1));
        Assert.That((await archives.InvestigateAsync(path, "incident", null, first.Timestamp.AddMinutes(1), null, false, default)).Status, Is.EqualTo("notObserved"));
        var output = new StringWriter();
        Assert.That(await CliCommand.Create(Monitor, output, new StringWriter()).Parse(["incident", "inspect", path, "--peak", "--format", "json"]).InvokeAsync(), Is.Zero);
        Assert.That(output.ToString(), Does.Contain("80"));
    }

    [Test]
    public async Task TargetedCaptureStoresIdentityAndNeverTransfersToAReusedPid()
    {
        var path = Path.Combine(_directory, "target.mmincident");
        var request = new MacRecordingOptions(path, 1, "ProcessCpu", 5, 1, 0, 0) { Target = "42" }.Validated();
        var target = new MacCaptureTarget(request); var frame = Frame(Process(42, 100, "/App", 20));
        Assert.That(target.Evaluate(frame, null).Value, Is.EqualTo(20));
        Assert.That(target.Evaluate(Frame(Process(42, 200, "/App", 99)), null).Value, Is.Null);
        var buffer = new MacIncidentBuffer(request); var reading = new MacCaptureTarget(request); var value = reading.Evaluate(frame, null);
        buffer.Observe(frame, value.Value, value.Identity, reading.SelectedProcess);
        var recorded = buffer.Snapshot(); Assert.That(recorded.Trigger!.Process!.Value.StartToken, Is.EqualTo(100));
        Assert.That(MacIncidentMetric.Value(recorded.Trigger.Metric, frame.Frame.Full, recorded.Trigger), Is.EqualTo(20));
        Assert.That(MacIncidentMetric.Value(recorded.Trigger.Metric, Frame(Process(42, 200, "/App", 99)).Frame.Full, recorded.Trigger), Is.Null);
        await using var monitor = Monitor(); var actual = await monitor.RecordAsync(request, default);
        Assert.That(actual.Status, Is.EqualTo("ok")); Assert.That(File.Exists(path + MacCliEvidence.Suffix), Is.True);
    }

    [Test]
    public void AllExportKindsCarryRetainedDataAndUnavailableMetadataWithoutPrivatePaths()
    {
        var sample = Frame(Process(42, 100, "/private/path")).Frame.Full;
        var jobs = new MacJobs(sample.Timestamp, "caller", 501, "Aqua", true, [new("job", 42, 0, new(42, "100", "UnixMicroseconds"))], false);
        var saved = new MacSavedSamples("history", [sample]) { EvidenceStatus = "matched", Jobs = [new(sample.Timestamp, jobs)],
            Connections = [new(sample.Timestamp, false, new(42, new(42, "100", "UnixMicroseconds"), "app", "Tcp", "Established", null, null, null, null))],
            Traffic = [new(sample.Timestamp, Guid.NewGuid(), "Incomplete", new(new(42, "100", "UnixMicroseconds"), "segment", "app", true, 100, 20, null, null))] };
        foreach (var kind in new[] { "usage", "jobs", "connections", "traffic" })
        {
            var writer = new StringWriter(); Assert.That(CliCsv.WriteSaved(writer, saved, kind, default), Is.GreaterThan(0));
            Assert.That(writer.ToString(), Does.Not.Contain("/private/path"));
        }
        var empty = new StringWriter(); CliCsv.WriteSaved(empty, new("history", [sample]), "jobs", default);
        Assert.That(empty.ToString(), Does.Contain("notRecorded").And.Contain("false"));
    }

    [Test]
    public async Task CrashGroupingKeepsVersionsAndCoverageButOmitsReasonsAndPaths()
    {
        var content = $"Process: Demo [42]\nDate/Time: {DateTimeOffset.UtcNow.AddMinutes(-1):O}\nException Type: EXC_BAD_ACCESS /private/secret\nVersion: 1";
        var item = MacDiagnosticReports.Parse(content, ".crash")!;
        var evidence = new MacEvidence((_, _, _) => Task.FromResult(new IncidentEventResult([item, item with { Timestamp = item.Timestamp.AddSeconds(1) }], [new("Application", IncidentEventCoverageStatus.Complete)], true)));
        var result = await evidence.CrashesAsync(30, "Demo", default); var data = (MacCrashReport)result.Data!;
        Assert.That(data.Groups.Single().Count, Is.EqualTo(2)); Assert.That(data.Limited, Is.True);
        Assert.That(JsonSerializer.Serialize(data), Does.Not.Contain("/private/secret")); Assert.That(data.Groups[0].Category, Is.EqualTo("EXC_BAD_ACCESS"));
    }

    [Test]
    public void IncidentRetentionPreservesUnownedAndIndependentlyChangedFiles()
    {
        var unowned = Path.Combine(_directory, "manual.mmincident"); File.WriteAllText(unowned, "keep");
        using var folder = new CliIncidentFolder(_directory, 1);
        var first = folder.NextPath(); File.WriteAllText(first, "first"); folder.Retain(first); File.WriteAllText(first, "changed");
        var second = folder.NextPath(); File.WriteAllText(second, "second"); folder.Retain(second);
        Assert.That(File.ReadAllText(first), Is.EqualTo("changed")); Assert.That(File.ReadAllText(unowned), Is.EqualTo("keep"));
    }

    [Test]
    public async Task SignedUpdaterRejectsBadMetadataAndPreservesExistingDownloadsOnChecksumFailure()
    {
        var payload = Encoding.UTF8.GetBytes("portable archive");
        var manifest = new CliUpdateManifest("99.0.0", "osx-arm64", CliUpdater.Repository + "/releases/download/v99.0.0/MacMon.Cli-99.0.0-osx-arm64.zip", payload.Length, new string('0', 64));
        using var http = new HttpClient(new Handler(request => request.RequestUri!.AbsolutePath.EndsWith(".sig", StringComparison.Ordinal) ? Encoding.ASCII.GetBytes(Convert.ToBase64String(new byte[64])) : request.RequestUri.AbsolutePath.EndsWith(".json", StringComparison.Ordinal) ? JsonSerializer.SerializeToUtf8Bytes(manifest, new JsonSerializerOptions(JsonSerializerDefaults.Web)) : payload));
        var updater = new CliUpdater(http, Convert.ToBase64String(new byte[32]), (_, _, _, _) => Task.FromResult(true));
        Assert.That((await updater.CheckAsync("osx-arm64", default)).Version, Is.EqualTo("99.0.0"));
        var destination = Path.Combine(_directory, "MacMon.Cli-99.0.0-osx-arm64.zip"); File.WriteAllText(destination, "previous");
        Assert.ThrowsAsync<IOException>(async () => await updater.DownloadAsync(manifest, _directory, default)); Assert.That(File.ReadAllText(destination), Is.EqualTo("previous"));
        Assert.That(Directory.EnumerateFiles(_directory, "*.partial"), Is.Empty);
        Assert.Throws<IOException>(() => CliUpdater.Validate(manifest with { Url = "https://evil.invalid/payload" }, "osx-arm64"));
        var invalid = new CliUpdater(http, Convert.ToBase64String(new byte[32]), (_, _, _, _) => Task.FromResult(false));
        Assert.ThrowsAsync<IOException>(async () => await invalid.CheckAsync("osx-arm64", default));
        var valid = manifest with { Sha256 = Convert.ToHexString(SHA256.HashData(payload)) };
        Assert.That(await updater.DownloadAsync(valid, _directory, default), Is.EqualTo(destination)); Assert.That(File.ReadAllBytes(destination), Is.EqualTo(payload));
    }
    private sealed class Handler(Func<HttpRequestMessage, byte[]> response) : HttpMessageHandler
    { protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(response(request)) }); }
}

using System.Text.Json;
using System.Diagnostics;
using MonCore.Monitoring;
using Spectre.Console;
using MacMon.Cli;
using MonCore.Terminal;
using NUnit.Framework;

namespace MacMon.Hosts.Tests;

[TestFixture]
public sealed class CliPreferencesTests
{
    private string _folder = null!;
    private string FilePath => Path.Combine(_folder, "nested", "preferences.json");
    private const string Boot = "11111111-1111-1111-1111-111111111111";
    private const string OtherBoot = "22222222-2222-2222-2222-222222222222";
    [SetUp] public void Setup() { _folder = Path.Combine(Path.GetTempPath(), "MacMon preferences " + Guid.NewGuid()); Directory.CreateDirectory(_folder); }
    [TearDown] public void Cleanup() => Directory.Delete(_folder, true);
    private CliSettingsStore Store() => new(FilePath);
    private static ConsoleKeyInfo Key(char value) => new(value, ConsoleKey.NoName, false, false, false);

    [Test]
    public void MissingLoadDoesNotCreateDirectoriesAndRoundTripUsesPrivateFiles()
    {
        var store = Store(); var empty = store.Load();
        Assert.That(empty.Status, Is.EqualTo("missing")); Assert.That(empty.Writable, Is.True);
        Assert.That(Directory.Exists(Path.GetDirectoryName(FilePath)), Is.False);
        var preferences = new CliPreferences { Top = 70, Tab = "usage", Grouped = true, Filter = "worker", NoColor = true,
            ProcessSort = "threads", UsageSort = "io", ConnectionSort = "sent", Pins = [Pin(false, "UnixMicroseconds:42:123")] };
        store.Save(preferences, empty); var restored = store.Load();
        Assert.That(restored.Status, Is.EqualTo("ok"));
        Assert.That(JsonSerializer.Serialize(restored.Preferences), Is.EqualTo(JsonSerializer.Serialize(preferences)));
        if (!OperatingSystem.IsWindows())
        {
            Assert.That(File.GetUnixFileMode(FilePath), Is.EqualTo(UnixFileMode.UserRead | UnixFileMode.UserWrite));
            Assert.That(File.GetUnixFileMode(Path.GetDirectoryName(FilePath)!),
                Is.EqualTo(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute));
        }
        Assert.That(Directory.GetFiles(Path.GetDirectoryName(FilePath)!, "*.tmp"), Is.Empty);
    }

    [TestCase("{broken")]
    [TestCase("{\"version\":2,\"identityPolicy\":\"exact-paths\"}")]
    [TestCase("{\"version\":1,\"identityPolicy\":\"windows\"}")]
    [TestCase("{\"version\":1,\"identityPolicy\":\"exact-paths\",\"sensors\":true}")]
    [TestCase("{}")]
    public void InvalidOrFutureSettingsRemainUntouchedAndCannotBeAutomaticallySaved(string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!); File.WriteAllText(FilePath, text);
        var store = Store(); var loaded = store.Load();
        Assert.That(loaded.Status, Is.EqualTo("invalid")); Assert.That(loaded.Writable, Is.False);
        Assert.Throws<IOException>(() => store.Save(new(), loaded));
        Assert.That(File.ReadAllText(FilePath), Is.EqualTo(text));
        Assert.That(Directory.GetFiles(Path.GetDirectoryName(FilePath)!), Has.Length.EqualTo(1));
    }

    [Test]
    public void ConcurrentAndBusySessionsPreserveTheAlreadyCommittedVersion()
    {
        var first = Store(); var second = Store(); var a = first.Load(); var b = second.Load();
        first.Save(new() { Top = 60 }, a);
        Assert.Throws<IOException>(() => second.Save(new() { Top = 80 }, b));
        Assert.That(first.Load().Preferences.Top, Is.EqualTo(60));
        var current = first.Load();
        using var held = new FileStream(FilePath + ".lock", FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.Throws<IOException>(() => first.Save(new() { Top = 90 }, current));
        Assert.That(first.Load().Preferences.Top, Is.EqualTo(60));
    }

    [Test]
    public void ResetBacksUpFutureEvidenceBeforeWritingDefaultsAndRejectsOversizeOrSymlinkInputs()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!); File.WriteAllText(FilePath, "{\"version\":99}");
        var store = Store(); var backup = store.Reset();
        Assert.That(File.ReadAllText(Path.Combine(Path.GetDirectoryName(FilePath)!, backup!)), Is.EqualTo("{\"version\":99}"));
        Assert.That(store.Load().Preferences.Top, Is.EqualTo(10));
        Assert.That(store.Load().Preferences.Pins, Is.Empty);
        File.WriteAllBytes(FilePath, new byte[CliSettingsStore.MaximumBytes + 1]);
        Assert.That(store.Load().Writable, Is.False); Assert.Throws<InvalidDataException>(() => store.Reset());
        Assert.That(new FileInfo(FilePath).Length, Is.EqualTo(CliSettingsStore.MaximumBytes + 1));
        var link = Path.Combine(_folder, "alias.json"); File.CreateSymbolicLink(link, FilePath);
        Assert.That(new CliSettingsStore(link).Load().Writable, Is.False);
    }

    [Test]
    public async Task ExplicitFlagsOverrideSavedViewsIncludingFalseAndEmptyValues()
    {
        Save(new() { Top = 75, Tab = "usage", Filter = "saved", Grouped = true, PinnedOnly = true, NoColor = true,
            ProcessSort = "memory", UsageSort = "io", ConnectionSort = "sent" });
        WatchOptions? observed = null;
        var root = CliCommand.Create(output: new StringWriter(), error: new StringWriter(), runWatch: (options, _) =>
            { observed = options; return Task.FromResult(0); });
        Assert.That(await root.Parse(["watch", "--settings", FilePath]).InvokeAsync(), Is.Zero);
        Assert.That(observed, Is.EqualTo(new WatchOptions(75, "io", "saved", "usage", true, Monitoring: new(Traffic: true), Grouped: true, PinnedOnly: true)));
        var result = await root.Parse(["watch", "--settings", FilePath, "--tab", "processes", "--sort", "threads", "--top", "5",
            "--filter", "", "--group", "false", "--pinned-only", "false", "--no-color", "false"]).InvokeAsync();
        Assert.That(result, Is.Zero); Assert.That(observed, Is.EqualTo(new WatchOptions(5, "threads", Monitoring: new(Traffic: true))));
        Assert.That(Store().Load().Preferences.Top, Is.EqualTo(75)); // parser/callback never writes
    }

    [Test]
    public async Task LegacyTrafficTabMigratesToConnectionsAndRespectsSavedOptOut()
    {
        Save(new() { Top = 80, Tab = "traffic", TrafficEnabled = false, TrafficSort = "sent", Grouped = true, PinnedOnly = true });
        var bytes = File.ReadAllBytes(FilePath); WatchOptions? observed = null;
        var root = CliCommand.Create(output: new StringWriter(), error: new StringWriter(), runWatch: (options, _) =>
            { observed = options; return Task.FromResult(0); });
        Assert.That(await root.Parse(["watch", "--settings", FilePath]).InvokeAsync(), Is.Zero);
        Assert.That(observed!.Tab, Is.EqualTo("connections")); Assert.That(observed.Sort, Is.EqualTo("sent")); Assert.That(observed.Monitoring, Is.Null); Assert.That(observed.IncludeEndpoints, Is.False);
        Assert.That(await root.Parse(["watch", "--settings", FilePath, "--no-settings"]).InvokeAsync(), Is.Zero);
        Assert.That(observed, Is.EqualTo(new WatchOptions(Monitoring: new(Traffic: true))));
        Assert.That(File.ReadAllBytes(FilePath), Is.EqualTo(bytes));
        Assert.That(await root.Parse(["watch", "--settings", "not-json", "--no-settings"]).InvokeAsync(), Is.Zero);
        Assert.That(await root.Parse(["watch", "--settings", FilePath, "--tab", "traffic", "--traffic"]).InvokeAsync(), Is.Zero);
        Assert.That(observed!.Monitoring!.Traffic, Is.True);
    }

    [Test]
    public async Task SettingsCommandsDoNotSampleAndShowOmitsPrivatePinBindings()
    {
        Save(new() { Pins = [Pin(true, "path:/private/path/App"), Pin(false, "UnixMicroseconds:42:123")] });
        var output = new StringWriter();
        var root = CliCommand.Create(() => throw new InvalidOperationException("Settings must not create a monitor"), output, new StringWriter());
        Assert.That(await root.Parse(["settings", "show", "--settings", FilePath, "--format", "json"]).InvokeAsync(), Is.Zero);
        using var show = JsonDocument.Parse(output.ToString());
        Assert.That(show.RootElement.GetProperty("data").GetProperty("pins").GetArrayLength(), Is.EqualTo(2));
        Assert.That(output.ToString(), Does.Not.Contain("private/path").And.Not.Contain(Boot).And.Not.Contain("42:123"));
        output.GetStringBuilder().Clear();
        Assert.That(await root.Parse(["settings", "reset", "--settings", FilePath, "--format", "json"]).InvokeAsync(), Is.Zero);
        Assert.That(Store().Load().Preferences.Pins, Is.Empty);
        Assert.That(Directory.GetFiles(Path.GetDirectoryName(FilePath)!, "*.backup-*"), Has.Length.EqualTo(1));
    }

    [Test]
    public void PinsStayInInsertionOrderAheadOfFilterSortAndLimitAndMissingReadingsAreWithheld()
    {
        var state = new WatchState(new(Top: 2), bootScope: Boot);
        var a = Row("a", "UnixMicroseconds:42:123", "alpha"); var b = Row("b", "UnixMicroseconds:43:124", "beta");
        Set(state, a, b); state.Handle(Key('p'), 5); Set(state, a, b);
        state.Handle(new('\0', ConsoleKey.DownArrow, false, false, false), 5); state.Handle(Key('p'), 5);
        Set(state, a, b);
        Assert.That(state.Table.Rows.First(row => row.Key == state.SelectedKey).PinName, Is.EqualTo("beta"));
        state.Handle(Key('/'), 5); state.Handle(Key('z'), 5); state.Handle(new('\r', ConsoleKey.Enter, false, false, false), 5);
        Set(state, b, a);
        Assert.That(state.Table.Rows.Select(row => row.PinName), Is.EqualTo(new[] { "alpha", "beta" }));
        Set(state, b, Row("reused", "UnixMicroseconds:42:999", "reused"));
        Assert.That(state.Table.Rows[0].Cells[1], Does.Contain("not observed"));
        Assert.That(state.Table.Rows[0].Cells.Where((_, index) => index != 1).All(cell => cell == "—"), Is.True);
        state.Handle(Key('n'), 5); Set(state, b);
        Assert.That(state.PinnedOnly, Is.True); Assert.That(state.Table.Rows, Has.Count.EqualTo(2));
    }

    [Test]
    public void RestoredIndividualPinsNeverFollowAnIdenticalPidAndTokenAcrossBoots()
    {
        var preferences = new CliPreferences { Pins = [Pin(false, "UnixMicroseconds:42:123")] };
        var state = new WatchState(new(), preferences, OtherBoot);
        Set(state, Row("reused", "UnixMicroseconds:42:123", "new process"));
        Assert.That(state.Table.Rows[0].Cells[1], Does.Contain("not observed"));
        Assert.That(state.Table.Rows[1].Cells[1], Is.EqualTo("new process"));
        state.Handle(Key('p'), 5); Set(state, Row("reused", "UnixMicroseconds:42:123", "new process"));
        Assert.That(state.CapturePreferences().Pins, Is.Empty); // expired pin remains removable
    }

    [Test]
    public void GroupPinsFollowExactPathsAcrossBootsButKeepCaseAndLifetimeFallbacksSeparate()
    {
        var prefs = new CliPreferences { Grouped = true, Pins = [Pin(true, "path:/App"), Pin(true, "lifetime:UnixMicroseconds:42:123")] };
        var state = new WatchState(new(Grouped: true), prefs, OtherBoot);
        Set(state, Row("new-host-id", "path:/App", "current app", true), Row("lower-case", "path:/app", "distinct app", true),
            Row("fallback", "lifetime:UnixMicroseconds:42:123", "new fallback", true));
        Assert.That(state.Table.Rows[0].Cells[0], Is.EqualTo("* current app"));
        Assert.That(state.Table.Rows[1].Cells[0], Does.Contain("not observed"));
        Assert.That(state.Table.Rows[2].Cells[0], Is.EqualTo("distinct app"));
        state.Handle(Key('g'), 5); Assert.That(state.PinCount, Is.Zero);
        state.Handle(Key('g'), 5); Assert.That(state.PinCount, Is.EqualTo(2));
    }

    [Test]
    public void SearchAndHelpConsumePinKeysAndNonProcessTabsDoNotMutatePins()
    {
        var state = new WatchState(new(), bootScope: Boot);
        Set(state, Row("a", "UnixMicroseconds:42:123", "alpha"));
        state.Handle(Key('/'), 5); state.Handle(Key('p'), 5); state.Handle(Key('n'), 5);
        Assert.That(state.PinCount, Is.Zero); Assert.That(state.Draft, Is.EqualTo("pn"));
        state.Handle(new('\u001b', ConsoleKey.Escape, false, false, false), 5);
        state.Handle(Key('?'), 5); state.Handle(Key('p'), 5); Assert.That(state.PinCount, Is.Zero);
        state.Handle(Key('?'), 5); state.Handle(new('\0', ConsoleKey.F5, false, false, false), 5); state.Handle(Key('p'), 5); state.Handle(Key('n'), 5);
        Assert.That(state.PinCount, Is.Zero); Assert.That(state.PinnedOnly, Is.False);
    }

    [Test]
    public void PreferencesRetainIndependentSortsAndNeverPersistPauseSelectionOrProviderOptions()
    {
        var saved = new CliPreferences { ProcessSort = "threads", UsageSort = "io", ConnectionSort = "sent", Pins = [Pin(false, "UnixMicroseconds:42:123")] };
        var state = new WatchState(new(Top: 50, NoColor: true), saved, Boot);
        state.Handle(Key('s'), 5); state.Handle(new('\0', ConsoleKey.F4, false, false, false), 5); state.Handle(Key('s'), 5);
        state.Handle(new(' ', ConsoleKey.Spacebar, false, false, false), 5);
        var next = state.CapturePreferences();
        Assert.That(next.ProcessSort, Is.EqualTo("cpu")); Assert.That(next.UsageSort, Is.EqualTo("processes"));
        Assert.That(next.ConnectionSort, Is.EqualTo("sent")); Assert.That(next.NoColor, Is.True);
        var text = JsonSerializer.Serialize(next, CliSettingsStore.Json);
        Assert.That(text, Does.Not.Contain("paused").And.Not.Contain("selected").And.Not.Contain("sensors").And.Not.Contain("endpoints"));
    }

    [Test]
    public void PinBoundsAndCanonicalIdentitiesAreValidatedBeforeRestoring()
    {
        Assert.Throws<InvalidDataException>(() => (new CliPreferences { Pins = [Pin(false, "UnixMicroseconds:42:00123")] }).Validated());
        Assert.Throws<InvalidDataException>(() => (new CliPreferences { Pins = [Pin(false, "WindowsFileTime:42:123")] }).Validated());
        Assert.Throws<InvalidDataException>(() => (new CliPreferences { Pins = [Pin(true, "relative/path")] }).Validated());
        var pin = Pin(false, "UnixMicroseconds:42:123");
        Assert.Throws<InvalidDataException>(() => (new CliPreferences { Pins = [pin, pin] }).Validated());
        Assert.Throws<InvalidDataException>(() => (new CliPreferences { Pins = Enumerable.Range(0, 257).Select(id => Pin(false, $"UnixMicroseconds:{id + 1}:123")).ToArray() }).Validated());
    }

    [Test]
    public void PinsRemainAccessibleWhenTheirCountExceedsTheUnpinnedRowLimit()
    {
        var prefs = new CliPreferences { Pins = [Pin(false, "UnixMicroseconds:42:123"), Pin(false, "UnixMicroseconds:43:124")] };
        var state = new WatchState(new(Top: 1), prefs, Boot);
        Set(state, Row("a", "UnixMicroseconds:42:123", "alpha"), Row("b", "UnixMicroseconds:43:124", "beta"),
            Row("c", "UnixMicroseconds:44:125", "gamma"));
        Assert.That(state.Table.Rows, Has.Count.EqualTo(3));
        Assert.That(state.Table.Rows.Take(2).All(row => row.Key.StartsWith("pin:", StringComparison.Ordinal)), Is.True);
        Assert.That(state.Table.Rows[^1].PinName, Is.EqualTo("gamma"));
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task WatchViewResolvesPinsOutsideSearchAndRankingLimitsBeforeBuildingTheTable(bool grouped)
    {
        var target = grouped ? "path:/private/low" : "UnixMicroseconds:999:999";
        var prefs = new CliPreferences { Pins = [Pin(grouped, target)] };
        await using var monitor = new MacMon.Runtime.MacMonitor(() => new ManyProcesses(), _ => throw new NotSupportedException(),
            _ => throw new NotSupportedException(), interval: TimeSpan.FromMilliseconds(10));
        await using var lease = await monitor.Runtime.AcquireAsync(default); await monitor.Runtime.CurrentAsync(default);
        var state = new WatchState(new(Top: 1, Filter: "no public match", Grouped: grouped), prefs, Boot);
        var view = new InteractiveWatch.WatchView(monitor, state, false); view.Poll(default);
        var visible = new StringWriter();
        var console = AnsiConsole.Create(new AnsiConsoleSettings { Out = new AnsiConsoleOutput(visible), Ansi = AnsiSupport.No });
        console.Profile.Capabilities.Ansi = false; console.Profile.Width = 160; console.Profile.Height = 40; console.Write(view.Render(160, 40));
        Assert.That(state.Table.Rows, Has.Count.EqualTo(1));
        Assert.That(state.Table.Rows[0].PinName, Is.EqualTo("low"));
        Assert.That(state.Table.Rows[0].Cells[grouped ? 0 : 1], Is.EqualTo("* low"));
        Assert.That(visible.ToString(), Does.Contain("* low").And.Contain("Pins 1").And.Not.Contain("busy"));
    }

    private sealed class ManyProcesses : IFrameSource
    {
        public CapturedFrame Capture(SamplingOptions options)
        {
            var processes = Enumerable.Range(1, 201).Select(id => new ProcessUsage(id, id, "busy", .1, (ulong)(1000 + id))
                { LifetimeDomain = ProcessLifetimeDomain.UnixMicroseconds, ImagePath = "/private/busy/" + id })
                .Append(new(999, 999, "low", .001, 1) { LifetimeDomain = ProcessLifetimeDomain.UnixMicroseconds, ImagePath = "/private/low" }).ToArray();
            return new(new MonitorSample(DateTimeOffset.UtcNow, 25, processes, 0, MonotonicTimestamp: Stopwatch.GetTimestamp()) { IntervalSeconds = .01 });
        }
        public void Reset() { }
        public void Dispose() { }
    }

    private void Save(CliPreferences preferences) { var store = Store(); store.Save(preferences, store.Load()); }
    private static CliPin Pin(bool grouped, string key) => new(Guid.NewGuid().ToString("D"), grouped, key, "saved target", Boot);
    private static TerminalRow Row(string key, string target, string name, bool grouped = false) => new(key,
        grouped ? [name, "1", "10", "100", "20", "2"] : ["42", name, "10", "100", "20", "2", "123"], "")
        { PinIdentity = target, PinName = name, Grouped = grouped };
    private static void Set(WatchState state, params TerminalRow[] rows) => state.SetTable(new(state.Grouped
        ? ["Name", "Members", "CPU", "Resident", "I/O", "Threads"]
        : ["PID", "Name", "CPU", "Resident", "I/O", "Threads", "Token"], rows), 5);
}

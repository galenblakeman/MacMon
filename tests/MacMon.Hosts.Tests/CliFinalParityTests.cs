using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using MacMon.Cli;
using MacMon.Runtime;
using MonCore.MacOS;
using MonCore.Monitoring;
using MonCore.Terminal;
using NUnit.Framework;
using Spectre.Console;

namespace MacMon.Hosts.Tests;

[TestFixture]
public sealed class CliFinalParityTests
{
    private string _directory = null!;
    private CultureInfo _culture = null!, _ui = null!;
    private static readonly DateTimeOffset Start = new(2026, 12, 6, 12, 0, 0, TimeSpan.Zero);
    [SetUp] public void Setup() { _directory = Path.Combine(Path.GetTempPath(), "MacMon final parity " + Guid.NewGuid()); Directory.CreateDirectory(_directory); _culture = CultureInfo.CurrentCulture; _ui = CultureInfo.CurrentUICulture; CliText.Apply("en"); }
    [TearDown] public void Cleanup() { CliText.Apply("en"); CultureInfo.CurrentCulture = _culture; CultureInfo.CurrentUICulture = _ui; Directory.Delete(_directory, true); }
    private static string Render(Spectre.Console.Rendering.IRenderable value, int width = 140, int height = 35, bool color = false)
    {
        var output = new StringWriter(); var console = AnsiConsole.Create(new AnsiConsoleSettings { Out = new AnsiConsoleOutput(output), Ansi = color ? AnsiSupport.Yes : AnsiSupport.No, ColorSystem = color ? ColorSystemSupport.TrueColor : ColorSystemSupport.NoColors });
        console.Profile.Capabilities.Ansi = color; console.Profile.Width = width; console.Profile.Height = height; console.Write(value); return output.ToString();
    }
    private static ProcessUsage Process(long token, ulong memory) => new(42, token, "Memory", 20, memory, 400)
        { LifetimeDomain = ProcessLifetimeDomain.UnixMicroseconds, ImagePath = "/private/secret/Memory" };
    private static MonitorSample Sample(int second, long token, ulong memory) => new(Start.AddSeconds(second), 30, [Process(token, memory)], 0, MonotonicTimestamp: (second + 1) * 1000L) { IntervalSeconds = 1 };

    [Test]
    public async Task HardwareUsesWideValuesHumanDetailsAndSelectedPinsKeepGoldMarkers()
    {
        var hardware = new MacHardwareInventory(Start, "A long readable model description", "model", "26", "build", "Apple M2 Pro with ten CPU cores", 8, 10, 16UL << 30,
            [], [new("Apple GPU", "Apple", null, 16, null)], [new("Apple SSD", 512UL << 30)], [], [], []);
        var details = InteractiveWatch.HardwareDetails(new[] { new { Capacity = 16UL << 30, Writable = true } });
        Assert.That(details, Does.Contain("16 GiB").And.Not.Contain("{\n"));
        await using var monitor = new MacMonitor(() => throw new AssertionException("No collection needed"), _ => Task.FromResult(hardware), _ => throw new NotSupportedException());
        var state = new WatchState(new(Tab: "hardware")); var view = new InteractiveWatch.WatchView(monitor, state, false);
        view.Poll(default); for (var i = 0; i < 50 && !Render(view.Render(100, 28), 100, 28).Contains("Apple M2 Pro with ten CPU cores", StringComparison.Ordinal); i++) { await Task.Delay(5); view.Poll(default); }
        Assert.That(Render(view.Render(100, 28), 100, 28), Does.Contain("Apple M2 Pro with ten CPU cores"));
        var header = new Paragraph(); TerminalAppearance.AppendHeading(header, "1 CPU % ↓", 18, true, true);
        Assert.That(Render(header, color: true), Does.Contain("135;149;165").And.Contain("0;216;219"));
        Assert.That(Render(TerminalAppearance.Keys("Enter details · Q quit", 100)), Does.Contain("[Enter] details").And.Contain("[Q] quit"));
    }

    private sealed class Source : IFrameSource
    {
        public CapturedFrame Capture(SamplingOptions options) => new(Sample(0, 10, 1024) with { Timestamp = DateTimeOffset.UtcNow, MonotonicTimestamp = Stopwatch.GetTimestamp() });
        public void Reset() { }
        public void Dispose() { }
    }
    [Test]
    public async Task SelectedPinKeepsOnlyItsMarkerGoldAndLocalizedFiltersKeepPublicNames()
    {
        await using var monitor = new MacMonitor(() => new Source(), _ => throw new NotSupportedException(), _ => throw new NotSupportedException());
        await using var lease = await monitor.Runtime.AcquireAsync(default); await monitor.Runtime.CurrentAsync(default);
        var state = new WatchState(new(Filter: "Memory")); var view = new InteractiveWatch.WatchView(monitor, state, false); view.Poll(default); view.Render(140, 35);
        state.Handle(new('p', ConsoleKey.NoName, false, false, false), 5);
        var plain = Render(view.Render(140, 35)); Assert.That(plain, Does.Contain(">* Memory"));
        var ansi = Render(view.Render(140, 35), color: true);
        var gold = System.Text.RegularExpressions.Regex.Match(ansi, @"\x1b\[[^m]*38;2;210;153;34[^m]*m([^\x1b]*)");
        Assert.That(gold.Groups[1].Value, Is.EqualTo("*"), "Gold must remain on the pin marker rather than the full row");
        CliText.Apply("fr"); Assert.That(Render(view.Render(140, 35)), Does.Contain("Filtre: Memory").And.Contain("Memory"));
    }

    [TestCase("fr")][TestCase("de")][TestCase("es")][TestCase("ja")][TestCase("ko")][TestCase("pl")][TestCase("pt-BR")][TestCase("ru")][TestCase("zh-Hans")]
    public void HelpDescriptionsAreLocalizedAndOsValuesAreNotTranslated(string language)
    {
        CliText.Apply(language); var root = CliCommand.Create(output: new StringWriter(), error: new StringWriter());
        var watch = root.Subcommands.Single(c => c.Name == "watch");
        Assert.That(watch.Description, Is.EqualTo(CliText.Get("Interactive monitoring")));
        Assert.That(watch.Options.Single(o => o.Name == "--disk2").Description, Is.EqualTo(CliText.Get("Secondary disk")));
        Assert.That(CliText.DetailLine("Name: Memory"), Is.EqualTo(CliText.Get("Name") + ": Memory"));
        Assert.That(root.Subcommands.Single(c => c.Name == "jobs").Description, Is.EqualTo(CliText.Get("Jobs")));
        Assert.That(CliText.Get("Interactive monitoring"), Is.Not.EqualTo("Interactive monitoring"));
    }

    [Test]
    public async Task CliArchiveShortcutsReadExplicitRecordingDirectoryWithoutStartingSources()
    {
        MacHistoryStore.Save(Path.Combine(_directory, "cli-history.mmh.gz"), [new(Sample(0, 10, 100), "boot")]);
        var output = new StringWriter(); var created = 0;
        MacMonitor Monitor() => new(() => { created++; throw new AssertionException("Saved queries must not sample"); }, _ => throw new NotSupportedException(), _ => throw new NotSupportedException());
        var root = CliCommand.Create(Monitor, output, new StringWriter()); var csv = Path.Combine(_directory, "saved.csv");
        var code = await root.Parse(["export", "--cli", "--record-directory", _directory, "--output", csv, "--format", "json"]).InvokeAsync();
        Assert.That(code, Is.Zero); Assert.That(File.Exists(csv), Is.True); Assert.That(created, Is.Zero);
        Assert.That(root.Parse(["history", "trends", "--cli", "--record-directory", _directory, "--metric", "Cpu"]).Errors, Is.Empty);
        Assert.Throws<ArgumentException>(() => InvestigationCommands.ResolveRecordingFile("explicit", true, null, "history"));
        Assert.Throws<ArgumentException>(() => InvestigationCommands.ResolveRecordingFile(null, false, _directory, "history"));
    }

    [Test]
    public async Task InvestigationUsesMetricContributorsSavedFrequencyLifetimeBoundariesAndPrivateEventProjection()
    {
        var file = Path.Combine(_directory, "evidence.mmincident");
        var samples = new[] { Sample(0, 10, 100), Sample(10, 10, 300), Sample(20, 11, 200) };
        var item = new IncidentEvent(Start.AddSeconds(10), "macOS Unified log", 17, IncidentEventLevel.Error, "/private/secret/Memory", 42, 10);
        new IncidentRecording(IncidentRecording.CurrentVersion, 1000, samples.Select(s => new IncidentObservation(s, null, [], null, null)).ToArray(), CaptureMetric.Memory, 1)
        { WindowsEvents = new([item], [new("Application", IncidentEventCoverageStatus.Unknown), new("System", IncidentEventCoverageStatus.Complete)], false) }.Save(file);
        var result = await new MacArchives().InvestigateAsync(file, "incident", "Memory", null, 1, false, default);
        Assert.That(result.Status, Is.EqualTo("ok")); var data = (MacInvestigation)result.Data!;
        Assert.That(data.ContributorUnit, Is.EqualTo("residentBytes")); Assert.That(data.Contributors.Single().Value, Is.EqualTo(300));
        var old = data.ProcessChanges.Single(row => row.Process.Identity.StartToken == "10");
        Assert.That(old.Before.Average, Is.EqualTo(100)); Assert.That(old.During.Average, Is.EqualTo(300)); Assert.That(old.After.Average, Is.Null); Assert.That(old.Change, Is.EqualTo(200));
        var reused = data.ProcessChanges.Single(row => row.Process.Identity.StartToken == "11"); Assert.That(reused.Before.Average, Is.Null); Assert.That(reused.After.Average, Is.EqualTo(200));
        Assert.That(data.Events.Single().ObservationIndex, Is.EqualTo(1)); Assert.That(data.Events.Single().LinkedProcess, Is.Null, "Events without a lifetime domain cannot establish a native process link"); Assert.That(data.Coverage.Single(c => c.Source == "unifiedLog").Status, Is.EqualTo("Complete"));
        Assert.That(JsonSerializer.Serialize(data), Does.Not.Contain("/private/secret"));
        var output = new StringWriter(); InvestigationReport.Render(data, output, true);
        Assert.That(output.ToString(), Does.Contain("Contributors").And.Contain("Process changes").And.Contain("Coverage").And.Contain("Before"));
        var gpu = (MacInvestigation)(await new MacArchives().InvestigateAsync(file, "incident", "Gpu", null, 1, false, default)).Data!;
        Assert.That(gpu.Contributors, Is.Empty, "Device GPU must not become per-process attribution");
    }

    [Test]
    public async Task CrashLookbackAcceptsNinetyDaysAndFreshWorkerPreferencesMatchParityDefaults()
    {
        var days = 0d; var evidence = new MacEvidence((start, end, _) => { days = (end - start).TotalDays; return Task.FromResult(new IncidentEventResult([], [new("Application", IncidentEventCoverageStatus.Complete)], false)); });
        Assert.That((await evidence.CrashesAsync(90, "", default)).Status, Is.EqualTo("ok")); Assert.That(days, Is.EqualTo(90));
        Assert.That(new CliPreferences().IncludeWorkers, Is.True);
        Assert.That(new WatchState(new()).IncludeWorkers, Is.True);
    }
}

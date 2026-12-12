using MacMon.Cli;
using NUnit.Framework;

namespace MacMon.Hosts.Tests;

public sealed class SettingsPersistenceTests
{
    private string _folder = null!;
    private CliSettingsStore _store = null!;
    private const string Boot = "11111111-1111-1111-1111-111111111111";
    [SetUp] public void Setup()
    {
        _folder = Directory.CreateTempSubdirectory("MacMon-settings-persistence-").FullName;
        _store = new(Path.Combine(_folder, "preferences.json"));
    }
    [TearDown] public void Cleanup() => Directory.Delete(_folder, true);
    private static CliPin Pin(string path) => new(Guid.NewGuid().ToString("D"), false, "path:" + path, "app", Boot);

    [Test]
    public void UnchangedAndDebouncedViewsDoNotWriteUntilTheFinalFlush()
    {
        var state = new WatchState(new(), bootScope: Boot);
        var session = new WatchSettingsSession(_store, state);
        Assert.That(session.Flush(), Is.False);
        Assert.That(File.Exists(_store.FilePath), Is.False);
        state.Handle(new('t', ConsoleKey.T, false, false, false), 5);
        Assert.That(session.Flush(), Is.False);
        Assert.That(File.Exists(_store.FilePath), Is.False);
        session.Flush(force: true);
        Assert.That(session.Failed, Is.False);
        Assert.That(_store.Load().Preferences.Top, Is.EqualTo(15));
        var revision = _store.Load().Revision;
        Assert.That(session.Flush(), Is.False);
        Assert.That(_store.Load().Revision, Is.EqualTo(revision));
    }

    [Test]
    public void WriterContentionReportsFailureThenRetriesTheUnsavedChanges()
    {
        _store.Save(new(), _store.Load());
        var state = new WatchState(new(), bootScope: Boot);
        var session = new WatchSettingsSession(_store, state);
        state.Handle(new('g', ConsoleKey.G, false, false, false), 5);
        var original = File.ReadAllBytes(_store.FilePath);
        using (var held = new FileStream(_store.FilePath + ".lock", FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.That(session.Flush(force: true), Is.True);
            Assert.That(session.Failed, Is.True);
            Assert.That(session.Flush(force: true), Is.False, "Repeated failures do not repeat the status transition");
            Assert.That(File.ReadAllBytes(_store.FilePath), Is.EqualTo(original));
        }
        Assert.That(session.Flush(force: true), Is.True, "Recovery clears the failure notice");
        Assert.That(session.Failed, Is.False);
        Assert.That(_store.Load().Preferences.Grouped, Is.True);
        Assert.That(Directory.GetFiles(_folder, "*.tmp"), Is.Empty);
    }

    [Test]
    public void AnInvalidConcurrentFileIsPreservedUntilExplicitlyReset()
    {
        _store.Save(new(), _store.Load());
        var state = new WatchState(new(), bootScope: Boot);
        var session = new WatchSettingsSession(_store, state);
        state.Handle(new('g', ConsoleKey.G, false, false, false), 5);
        File.WriteAllText(_store.FilePath, "independent future evidence");
        Assert.That(session.Flush(force: true), Is.True);
        Assert.That(session.Failed, Is.True);
        Assert.That(File.ReadAllText(_store.FilePath), Is.EqualTo("independent future evidence"));
        var backup = _store.Reset();
        Assert.That(File.ReadAllText(Path.Combine(_folder, backup!)), Is.EqualTo("independent future evidence"));
        Assert.That(session.Flush(force: true), Is.True);
        Assert.That(session.Failed, Is.False);
        Assert.That(_store.Load().Preferences.Grouped, Is.True);
    }

    [Test]
    public void ConcurrentPinAndViewDeltasPreserveIndependentEdits()
    {
        var removed = Pin("/removed"); var retained = Pin("/retained"); var concurrent = Pin("/concurrent");
        var baseline = new CliPreferences { Pins = [removed, retained], JobPins = ["removed.job", "retained.job"],
            ConnectionPins = ["path:/removed", "path:/retained"], Views = new() { ["connections"] = new() } };
        _store.Save(baseline, _store.Load());
        var latest = baseline with { Pins = [removed, retained, concurrent], JobPins = [.. baseline.JobPins, "concurrent.job"],
            ConnectionPins = [.. baseline.ConnectionPins, "path:/concurrent"], Views = new() { ["connections"] = new(50, "remote", true, true) } };
        _store.Save(latest, _store.Load());
        var replacement = retained with { Id = Guid.NewGuid().ToString("D"), Name = "renamed" };
        var result = _store.SaveChanges(baseline, baseline with { Pins = [replacement], JobPins = ["retained.job", "new.job"],
            ConnectionPins = ["path:/retained", "path:/new"], Views = new() { ["connections"] = new(Filter: "local") } });
        Assert.That(result.Preferences.Pins, Is.EqualTo(new[] { concurrent, replacement }));
        Assert.That(result.Preferences.JobPins, Is.EqualTo(new[] { "retained.job", "concurrent.job", "new.job" }));
        Assert.That(result.Preferences.ConnectionPins, Is.EqualTo(new[] { "path:/retained", "path:/concurrent", "path:/new" }));
        Assert.That(result.Preferences.Views["connections"], Is.EqualTo(new CliViewPreferences(50, "local", true, true)));
        Assert.That(_store.Load().Revision, Is.EqualTo(result.Revision));
    }
}

using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.NUnit;
using Avalonia.Threading;
using MacMon;
using MonCore.MacOS;
using MonCore.Monitoring;
using NUnit.Framework;

namespace MonCore.MacOS.Tests;

public sealed class ProductWorkflowTests
{
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    private static T Field<T>(object instance, string name) => (T)instance.GetType().GetField(name, Private)!.GetValue(instance)!;
    private static void Set(object instance, string name, object value) => instance.GetType().GetField(name, Private)!.SetValue(instance, value);
    private static object? Call(object instance, string name, params object?[] args) => instance.GetType().GetMethod(name, Private)!.Invoke(instance, args);
    private static Task InvokeAsync(object instance, string name, params object?[] args) => (Task)Call(instance, name, args)!;

    [Test]
    public void CommandRoutingPreservesPriorityAndDesktopArguments()
    {
        string[] flags = ["--runtime-smoke", "--disk-sensors-smoke", "--sensors-smoke", "--probes-smoke", "--connections-smoke",
            "--traffic-smoke", "--application-smoke", "--process-details-smoke", "--hardware-smoke", "--launchd-smoke",
            "--history-benchmark", "--collector-benchmark", "--presentation-benchmark", "--smoke"];
        foreach (var flag in flags)
        {
            Assert.That(Program.SelectCommand([flag]), Is.EqualTo(flag));
            Assert.That(Program.Run([flag], selected => selected == flag ? 17 : -1, _ => -2), Is.EqualTo(17));
        }
        Assert.That(Program.SelectCommand(flags.Reverse().ToArray()), Is.EqualTo("--runtime-smoke"));
        string[] desktop = ["--unknown", "argument"];
        Assert.That(Program.Run(desktop, _ => -1, args => ReferenceEquals(args, desktop) ? 23 : -2), Is.EqualTo(23));
    }

    [TestCase("2", "1", true)]
    [TestCase("42", "300", true)]
    [TestCase("1", "1", false)]
    [TestCase("42", "0", false)]
    [TestCase("42", "301", false)]
    [TestCase("bad", "10", false)]
    [TestCase("42", "bad", false)]
    public void ProcessMeasurementRequiresValidPositionalArguments(string pid, string seconds, bool valid)
    {
        Assert.That(Program.SelectCommand(["--measure-process", pid, seconds]), Is.EqualTo(valid ? "--measure-process" : null));
        Assert.That(Program.SelectCommand([pid, "--measure-process", seconds]), Is.Null);
        Assert.That(Program.SelectCommand(["--measure-process", pid]), Is.Null);
    }

    [AvaloniaTest]
    public void NativeMenuLocalizationRetainsActionsAndUpdatesLanguage()
    {
        var headers = new[] { "Settings", "Settings...", "Settings…", "Services", "Hide MacMon", "Hide Others", "Show All", "Quit", "Custom command" };
        var keys = new[] { "Preferences…", "Preferences…", "Preferences…", "Services", "Hide MacMon", "Hide Others", "Show All", "Quit MacMon", "Custom command" };
        var menu = new NativeMenu();
        foreach (var header in headers) menu.Items.Add(new NativeMenuItem(header));
        menu.Items.Add(new NativeMenuItemSeparator());
        menu.Items.Add(new NativeMenuItem());
        var items = menu.Items.OfType<NativeMenuItem>().ToArray();
        var command = new TestCommand();
        items[0].Command = command;
        try
        {
            UiText.Apply("en"); App.LocalizeNativeSystemMenu(menu);
            UiText.Apply("de"); Dispatcher.UIThread.RunJobs();
            Assert.That(items.Take(headers.Length).Select(i => i.Header), Is.EqualTo(keys.Select(UiText.Get)));
            Assert.That(items[0].Command, Is.SameAs(command));
            App.LocalizeNativeSystemMenu(menu);
            Assert.That(items[0].Header, Is.EqualTo(UiText.Get("Preferences…")));
        }
        finally { UiText.Apply("en"); }
    }

    [Test]
    public void ExportSnapshotWritesEveryKindAndPreservesUsageAvailability()
    {
        var directory = Directory.CreateTempSubdirectory("macmon-export-workflow-");
        var sample = TablePresentationTests.Sample();
        var period = new UsagePeriod([], 100, 25, sample.Timestamp.AddSeconds(-1), sample.Timestamp, true);
        try
        {
            foreach (var kind in Enum.GetValues<CsvExportKind>())
            {
                var snapshot = new ExportSnapshot(kind, [sample], [], [], period, DateTimeOffset.UnixEpoch);
                var path = Path.Combine(directory.FullName, kind + ".csv");
                Assert.That(snapshot.Available, Is.True);
                snapshot.Write(path);
                var csv = File.ReadAllText(path);
                Assert.That(csv.Length, Is.GreaterThan(20));
                if (kind == CsvExportKind.ResourceHistory) Assert.That(csv, Does.Contain("cpu_temperature_celsius"));
                if (kind == CsvExportKind.Services) Assert.That(csv, Does.Contain("bootstrap_manager"));
                Assert.That(snapshot.Success(path), Does.Contain(path));
                var picker = ExportSnapshot.PickerOptions(kind);
                Assert.That(picker.SuggestedFileName, Does.StartWith($"MacMon-{kind}-").And.EndsWith(".csv"));
                Assert.That(picker.DefaultExtension, Is.EqualTo("csv"));
                Assert.That((snapshot with { Period = null }).Available, Is.EqualTo(kind != CsvExportKind.UsageTotals));
            }
        }
        finally { directory.Delete(true); }
    }

    [Test]
    public async Task ExportCancellationAndInvalidDestinationsPreserveExistingFiles()
    {
        var directory = Directory.CreateTempSubdirectory("macmon-export-destination-");
        var snapshot = new ExportSnapshot(CsvExportKind.ResourceHistory, [TablePresentationTests.Sample()], [], [], null, DateTimeOffset.UnixEpoch);
        try
        {
            var path = Path.Combine(directory.FullName, "chosen.csv"); File.WriteAllText(path, "existing");
            Assert.That(await snapshot.Save(_ => Task.FromResult<ExportDestination?>(null)), Is.Null);
            Assert.That(File.ReadAllText(path), Is.EqualTo("existing"));
            Assert.That(await snapshot.Save(_ => Task.FromResult<ExportDestination?>(new(null))), Does.Contain("local file"));
            Assert.That(await snapshot.Save(_ => Task.FromResult<ExportDestination?>(new(path))), Does.Contain(path));
            Assert.That(File.ReadAllText(path), Does.Contain("cpu_temperature_celsius"));
            var missing = Path.Combine(directory.FullName, "missing", "chosen.csv");
            Assert.That(await snapshot.Save(_ => Task.FromResult<ExportDestination?>(new(missing))), Does.StartWith("Export failed:"));
            var unavailable = snapshot with { Kind = CsvExportKind.UsageTotals };
            Assert.That(await unavailable.Save(_ => throw new AssertionException("Unavailable usage must not open a picker")), Does.Contain("Usage unavailable"));
        }
        finally { directory.Delete(true); }
    }

    [AvaloniaTest]
    public async Task PaletteEditingCancelsWithoutMutationAndCommitsDuplicatesWithUniqueNames()
    {
        var original = CustomPaletteTests.Palette("Original");
        var entry = original with { Colors = original.Colors.Normalize()! };
        var preferences = new MacPreferences { CustomPalettes = [entry], Palette = entry.Selection };
        var window = new SettingsWindow(preferences, [], 1, true, _ => Task.FromResult<string?>(null)); window.Show();
        try
        {
            var cancelled = InvokeAsync(window, "EditPalette", entry, false);
            var editor = window.OwnedWindows.OfType<PaletteEditor>().Single();
            Assert.That(editor.Value!.Id, Is.EqualTo(entry.Id)); editor.Close(); await cancelled;
            Assert.That(Field<List<NamedChartPalette>>(window, "_customPalettes"), Is.EqualTo(new[] { entry }));
            var editing = InvokeAsync(window, "EditPalette", entry, true);
            editor = window.OwnedWindows.OfType<PaletteEditor>().Single();
            var draft = editor.Value!;
            Assert.That(draft.Id, Is.Not.EqualTo(entry.Id)); Assert.That(draft.Colors, Is.EqualTo(entry.Colors.Normalize()));
            editor.Close(draft with { Name = entry.Name }); await editing;
            var library = Field<List<NamedChartPalette>>(window, "_customPalettes");
            Assert.That(library, Has.Count.EqualTo(2)); Assert.That(library.Select(p => p.Name).Distinct().Count(), Is.EqualTo(2));
            Assert.That(window.FindControl<ComboBox>("PaletteChoice")!.SelectedItem, Is.EqualTo(entry.Selection));
            Assert.That(preferences.CustomPalettes, Has.Length.EqualTo(1));
            var changed = entry with { Name = "Renamed" }; window.ApplyEditedPalette(changed, entry);
            Assert.That(library[0], Is.EqualTo(changed));
            Assert.That(window.CreatePaletteDraft(null, false).Colors, Is.EqualTo(changed.Colors));
        }
        finally { window.Close(); }
    }

    [AvaloniaTest]
    public async Task PreferencesSaveAppliesRuntimeStateAndProtectsUnwritableFiles()
    {
        await using var harness = new MainHarness(); var main = harness.Window;
        var values = SettingsValues.From(new MacPreferences { Theme = "Light", Palette = "Classic", AlwaysOnTop = true,
            KeepHistory = false, KeepResourceTrends = false, RetentionSeconds = 600, GaugePeakWindowSeconds = 60,
            Captures = MacCaptureOptions.Default with { Folder = Path.Combine(harness.Directory, "captures") } });
        var saved = (Task<string?>)Call(main, "SaveSettingsCore", values)!;
        Assert.That(await saved, Is.Null);
        Assert.That(main.Topmost, Is.True);
        Assert.That(Field<MonitorSession>(main, "_session").History.Capacity, Is.EqualTo(600));
        Assert.That(MacPreferenceStore.Load(Path.Combine(harness.Directory, "settings.json"), null).Preferences.Theme, Is.EqualTo("Light"));
        var before = File.ReadAllText(Path.Combine(harness.Directory, "settings.json"));
        Set(main, "_preferencesWritable", false);
        var rejected = (Task<string?>)Call(main, "SaveSettingsCore", values with { Theme = "Dark" })!;
        Assert.That(await rejected, Does.Contain("protected"));
        Assert.That(File.ReadAllText(Path.Combine(harness.Directory, "settings.json")), Is.EqualTo(before));
        Assert.That(Field<MacPreferences>(main, "_preferences").Theme, Is.EqualTo("Light"));
    }

    [AvaloniaTest]
    public async Task SettingsDialogRejectsReentryAndRemembersSectionAfterCancellation()
    {
        await using var harness = new MainHarness(); var main = harness.Window;
        var task = InvokeAsync(main, "ShowSettings", 1, null);
        Assert.That(main.OwnedWindows.OfType<SettingsWindow>().ToArray(), Has.Length.EqualTo(1));
        await InvokeAsync(main, "ShowSettings", 2, null);
        Assert.That(main.OwnedWindows.OfType<SettingsWindow>().ToArray(), Has.Length.EqualTo(1));
        var settings = main.OwnedWindows.OfType<SettingsWindow>().Single();
        settings.Close(); await task;
        Assert.That(Field<bool>(main, "_settingsOpen"), Is.False);
        Assert.That(Field<int>(main, "_settingsSection"), Is.EqualTo(1));
        Assert.That(File.Exists(Path.Combine(harness.Directory, "settings.json")), Is.False);
    }

    [AvaloniaTest]
    public async Task MenuActionsChangeWindowStateAndRespectDisabledOwner()
    {
        await using var harness = new MainHarness(); var main = harness.Window;
        Call(main, "ExecuteTopMenu", TopMenuAction.AlwaysOnTop);
        Assert.That(main.Topmost, Is.True);
        main.IsEnabled = false; Call(main, "ExecuteTopMenu", TopMenuAction.AlwaysOnTop);
        Assert.That(main.Topmost, Is.True); main.IsEnabled = true;
        Call(main, "ExecuteTopMenu", TopMenuAction.Compact);
        Assert.That(Field<WindowViewState>(main, "_viewState").CompactMode, Is.True);
        Call(main, "ExecuteTopMenu", TopMenuAction.Full);
        Assert.That(Field<WindowViewState>(main, "_viewState").CompactMode, Is.False);
        foreach (var action in new[] { TopMenuAction.About, TopMenuAction.Shortcuts, TopMenuAction.Preferences })
        {
            var task = InvokeAsync(main, "RunTopMenuAction", action);
            main.OwnedWindows.Single().Close(); await task;
        }
    }

    [AvaloniaTest]
    public async Task ProcessGroupingUsesExecutableIdentityAndMissingSelectionDoesNothing()
    {
        await using var harness = new MainHarness(); var main = harness.Window;
        var sample = TablePresentationTests.Sample(); var selected = sample.Processes[1];
        var sameExecutable = selected with { ProcessId = 300, CreationTicks = 500 };
        sample = sample with { Processes = [selected, sameExecutable, sample.Processes[2]] };
        main.FindControl<RadioButton>("GroupProcesses")!.IsChecked = false;
        Assert.That((ProcessUsage[])Call(main, "SelectedProcessMembers", selected, sample)!, Is.EqualTo(new[] { selected }));
        main.FindControl<RadioButton>("GroupProcesses")!.IsChecked = true;
        Assert.That((ProcessUsage[])Call(main, "SelectedProcessMembers", selected, sample)!, Is.EqualTo(new[] { selected, sameExecutable }));
        await InvokeAsync(main, "EndSelectedProcesses");
        Assert.That(Field<bool>(main, "_processActionPending"), Is.False);
        Assert.That(MainWindow.TerminationStatus([null, "denied", "other"]), Does.Contain("1 of 3").And.Contain("denied").And.Not.Contain("other"));
        Assert.That(MainWindow.TerminationStatus([null]), Does.Contain("1 of 1"));
    }

    [AvaloniaTest]
    public async Task TerminationRequiresConfirmationAndUsesOnlyCapturedLifetimes()
    {
        await using var harness = new MainHarness(); var main = harness.Window;
        var process = new ProcessUsage(123, 100_000_456, "worker", 0)
        { LifetimeDomain = ProcessLifetimeDomain.UnixMicroseconds, ImagePath = "/test" };
        var sample = TablePresentationTests.Sample() with { Processes = [process] };
        var session = Field<MonitorSession>(main, "_session"); session.Record(sample, sample);
        Set(session, "<HasLiveSample>k__BackingField", true);
        main.FindControl<RadioButton>("GroupProcesses")!.IsChecked = false;
        Field<ProcessSelection>(main, "_selection").Select(process, false);
        var api = new SignalApi(); main.ProcessActions = new MacProcessActions(api);
        var cancelled = InvokeAsync(main, "EndSelectedProcesses");
        var dialog = main.OwnedWindows.OfType<ProcessDialog>().Single(); dialog.Close(false); await cancelled;
        Assert.That(api.Signalled, Is.Empty); Assert.That(Field<bool>(main, "_processActionPending"), Is.False);
        var confirmed = InvokeAsync(main, "EndSelectedProcesses");
        dialog = main.OwnedWindows.OfType<ProcessDialog>().Single();
        await InvokeAsync(main, "EndSelectedProcesses"); // Reentry while the confirmation is pending is ignored.
        var later = process with { ProcessId = 124 };
        session.Record(sample with { Processes = [process, later], MonotonicTimestamp = sample.MonotonicTimestamp + 1 }, sample);
        dialog.Close(true); await confirmed;
        Assert.That(api.Signalled, Is.EqualTo(new[] { 123u }));
        Assert.That(Field<string>(main, "_operationStatus"), Does.Contain("1 of 1"));
        Assert.That(Field<bool>(main, "_processActionPending"), Is.False);
    }

    private sealed class SignalApi : IMacSignalApi
    {
        public uint UserId => 501;
        public int SelfPid => 999;
        public List<uint> Signalled { get; } = [];
        public MacActionSnapshot ReadTarget(int pid) => new(new(pid, 1, 100, 456, "worker", null, null, null)
        { EffectiveUserId = 501 }, new AuditToken { Value5 = (uint)pid, Value7 = 1 }, "/test");
        public int Signal(AuditToken token, int signal) { Signalled.Add(token.Value5); Assert.That(signal, Is.EqualTo(15)); return 0; }
    }

    [AvaloniaTest]
    public async Task LiveCaptureObservationAndGaugeUpdatesRetainTheirOutputs()
    {
        await using var harness = new MainHarness(); var main = harness.Window;
        var sample = TablePresentationTests.Sample();
        Call(main, "ObserveCaptures", sample);
        Set(main, "_captureOptions", MacCaptureOptions.Default with { Enabled = true });
        Call(main, "ObserveCaptures", sample);
        foreach (var sensors in new[] { false, true })
        {
            var preferences = new MacPreferences { HardwareSensorsEnabled = sensors };
            var descriptions = ResourceGaugeDescriptions.Create(sample, new(null, null, 1024, "Normal"), preferences);
            Assert.That(descriptions, Has.Length.EqualTo(6)); Assert.That(descriptions[1], Does.Contain("Normal"));
            Set(main, "_preferences", preferences); Call(main, "UpdateResourceGauges", sample);
        }
        Set(main, "_captureRules", new CaptureRules([new(CaptureMetric.Cpu, true, 1, 1)], TimeSpan.Zero, 1));
        var session = Field<MonitorSession>(main, "_session");
        session.Record(sample, sample);
        Call(main, "ObserveCaptures", sample);
        var next = sample with { Timestamp = sample.Timestamp.AddSeconds(1), MonotonicTimestamp = sample.MonotonicTimestamp + System.Diagnostics.Stopwatch.Frequency };
        session.Record(next, next);
        Call(main, "ObserveCaptures", next);
        var captures = Field<List<MacCaptureRecord>>(main, "_captures");
        Assert.That(captures, Has.Count.EqualTo(1));
        Assert.That(captures[0].Metric, Is.EqualTo(CaptureMetric.Cpu));
        await InvokeAsync(main, "ApplyCapturePreferences", new MacPreferences(), "different-folder");
        Assert.That(Call(main, "ResumeTerminationTargets", new object[] { Array.Empty<ProcessUsage>() }), Is.Null);
        Assert.That(Field<AutomaticIncidentRecorder?>(main, "_incidentRecorder"), Is.Null);
        Assert.That(captures, Has.Count.EqualTo(1));
        var snapshot = (ExportSnapshot)Call(main, "CaptureExportSnapshot", CsvExportKind.Services, true)!;
        Assert.That(snapshot.Kind, Is.EqualTo(CsvExportKind.Services));
    }

    private sealed class TestCommand : System.Windows.Input.ICommand
    {
        public event EventHandler? CanExecuteChanged { add { } remove { } }
        public bool CanExecute(object? parameter) => true;
        public void Execute(object? parameter) { }
    }

    internal sealed class MainHarness : IAsyncDisposable
    {
        private readonly string? _previous = MacPaths.DiagnosticAppSupport;
        internal string Directory { get; } = System.IO.Directory.CreateTempSubdirectory("macmon-product-workflow-").FullName;
        internal MainWindow Window { get; }
        internal MainHarness()
        {
            MacPaths.DiagnosticAppSupport = Directory;
            Window = new MainWindow();
            Set(Window, "_openedOnce", true); // Exercise UI workflows without starting native sampling.
            Set(Window, "_historyWritable", false);
            Window.Show(); Dispatcher.UIThread.RunJobs();
        }
        public async ValueTask DisposeAsync()
        {
            foreach (var owned in Window.OwnedWindows.ToArray()) owned.Close();
            Set(Window, "_preferencesWritable", false);
            var closed = new TaskCompletionSource(); Window.Closed += (_, _) => closed.TrySetResult();
            Window.Close(); await closed.Task.WaitAsync(TimeSpan.FromSeconds(10));
            MacPaths.DiagnosticAppSupport = _previous;
            UiText.Apply("en"); ((App)Application.Current!).ApplyAppearance("Dark", "Classic");
            System.IO.Directory.Delete(Directory, true);
        }
    }
}

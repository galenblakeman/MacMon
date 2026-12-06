using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Headless.NUnit;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Threading;
using MacMon;
using MonCore.MacOS;
using MonCore.Monitoring;
using NUnit.Framework;

namespace MonCore.MacOS.Tests;

[NonParallelizable]
public sealed class ProductActionWorkflowTests
{
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    private static T Field<T>(object target, string name) => (T)target.GetType().GetField(name, Private)!.GetValue(target)!;
    private static void Set(object target, string name, object? value) => target.GetType().GetField(name, Private)!.SetValue(target, value);
    private static object? Call(object target, string name, params object?[] args) => target.GetType().GetMethod(name, Private)!.Invoke(target, args);
    private static Task InvokeAsync(object target, string name, params object?[] args) => (Task)Call(target, name, args)!;
    private static ProcessUsage Process => new(123, 100_000_456, "Observed worker", 12)
    { LifetimeDomain = ProcessLifetimeDomain.UnixMicroseconds, ImagePath = "/test/worker", WorkingSetBytes = 1024 };
    private static MonitorSample Sample(ProcessUsage process) => TablePresentationTests.Sample() with { Processes = [process] };
    private static MonitorSession Record(MainWindow main, MonitorSample sample)
    {
        var session = Field<MonitorSession>(main, "_session"); session.Record(sample, sample);
        Set(session, "<HasLiveSample>k__BackingField", true);
        main.ExecuteDesktopMenu(DesktopMenuAction.Full, false);
        main.FindControl<RadioButton>("GroupProcesses")!.IsChecked = false;
        Field<ProcessSelection>(main, "_selection").Select(sample.Processes[0], false);
        Call(main, "Update"); return session;
    }

    [AvaloniaTest]
    public async Task CaptureReportCompletionUpdatesRetainedRecordsAndIgnoresRemovedOrClosingRecords()
    {
        await using var harness = new ProductWorkflowTests.MainHarness(); var main = harness.Window;
        Set(main, "_captureOptions", MacCaptureOptions.Default with { Notify = false });
        var peak = SampleKey.Of(TablePresentationTests.Sample());
        var saved = new MacCaptureRecord(Guid.NewGuid(), peak, CaptureMetric.Cpu, "CPU", Path.Combine(harness.Directory, "saved.txt"));
        var blocker = Path.Combine(harness.Directory, "blocked"); File.WriteAllText(blocker, "existing file");
        var failed = saved with { Id = Guid.NewGuid(), ReportPath = Path.Combine(blocker, "failed.txt") };
        var removed = saved with { Id = Guid.NewGuid(), ReportPath = Path.Combine(harness.Directory, "removed.txt") };
        var captures = Field<List<MacCaptureRecord>>(main, "_captures"); captures.AddRange([saved, failed]);
        var writer = Field<CaptureReportWriter>(main, "_reportWriter");
        Assert.That(writer.Enqueue(saved, "saved report"), Is.True);
        Assert.That(writer.Enqueue(failed, "failed report"), Is.True);
        Assert.That(writer.Enqueue(removed, "removed report"), Is.True);
        await writer.Complete(); Dispatcher.UIThread.RunJobs();
        Assert.That(File.ReadAllText(saved.ReportPath), Is.EqualTo("saved report"));
        Assert.That(captures.Single(record => record.Id == saved.Id).State, Is.EqualTo("Saved"));
        Assert.That(captures.Single(record => record.Id == failed.Id).State, Is.EqualTo("Failed"));
        Assert.That(Field<string>(main, "_operationStatus"), Does.StartWith("Capture report failed:"));
        Assert.That(captures, Has.Count.EqualTo(2), "A removed record must not be reinserted by completion.");
        Set(main, "_closing", true);
        try
        {
            Call(main, "CompleteCaptureReport", saved, "late error");
            Assert.That(captures.Single(record => record.Id == saved.Id).State, Is.EqualTo("Saved"));
        }
        finally { Set(main, "_closing", false); }
    }

    [AvaloniaTest]
    public async Task MainWindowCheckpointsOnlyReadyWritableHistoryAndRecoversItsRetainedSample()
    {
        await using var harness = new ProductWorkflowTests.MainHarness(); var main = harness.Window;
        await Field<HistoryCheckpointWriter>(main, "_checkpointWriter").Complete();
        long clock = 0;
        var path = Path.Combine(harness.Directory, "checkpoint.gz");
        var writer = new HistoryCheckpointWriter(path, clock: () => clock);
        Set(main, "_checkpointWriter", writer);
        await writer.SetEnabled(true); clock = 61 * Stopwatch.Frequency;
        var sample = TablePresentationTests.Sample() with
        { Timestamp = DateTimeOffset.UtcNow, MonotonicTimestamp = Stopwatch.GetTimestamp() };
        Field<MonitorSession>(main, "_session").Record(sample, sample);
        Set(main, "_historyReady", false);
        Call(main, "CheckpointHistory", sample);
        Assert.That(File.Exists(path), Is.False);
        Set(main, "_historyReady", true);
        Call(main, "CheckpointHistory", sample);
        Assert.That(File.Exists(path), Is.False, "The existing history is not writable.");
        Set(main, "_historyWritable", true); Set(main, "_preferencesWritable", true);
        try
        {
            Call(main, "CheckpointHistory", sample); await writer.Complete();
            var recovered = MacHistoryStore.Load(path, 1800, DateTimeOffset.UtcNow, Stopwatch.GetTimestamp());
            Assert.That(recovered.Error, Is.Null);
            Assert.That(recovered.Entries, Has.Count.EqualTo(1));
            Assert.That(recovered.Entries[0].Sample.Timestamp, Is.EqualTo(sample.Timestamp));
            Assert.That(recovered.Entries[0].Sample.Processes.Select(process => process.Identity),
                Is.EqualTo(sample.Processes.Select(process => process.Identity)));
        }
        finally { Set(main, "_historyWritable", false); }
    }

    [Test]
    public void BuiltInCatalogKeepsAliasesAndReturnsIndependentEditableCopies()
    {
        var catalog = new Dictionary<string, Dictionary<string, string[]>>();
        foreach (var name in Appearance.Palettes)
        {
            var variants = new Dictionary<string, string[]>();
            foreach (var light in new[] { false, true })
            {
                var colors = WinMonAppearanceCatalog.Colors(name, light);
                variants[light ? "light" : "dark"] = [.. colors, WinMonAppearanceCatalog.Temperature(name, light)];
                Assert.That(colors, Has.Length.EqualTo(6));
                colors[0] = "modified";
                Assert.That(WinMonAppearanceCatalog.Colors(name, light)[0], Is.Not.EqualTo("modified"));
            }
            catalog[name] = variants;
        }
        foreach (var light in new[] { false, true })
        {
            Assert.That(WinMonAppearanceCatalog.Colors("High contrast", light), Is.EqualTo(WinMonAppearanceCatalog.Colors("High-Contrast & Inclusive", light)));
            Assert.That(WinMonAppearanceCatalog.Colors("unknown", light), Is.EqualTo(WinMonAppearanceCatalog.Colors(null, light)));
            Assert.That(WinMonAppearanceCatalog.Temperature(null, light), Is.EqualTo(WinMonAppearanceCatalog.Temperature("Classic", light)));
        }
        var output = Environment.GetEnvironmentVariable("MACMON_CATALOG_OUTPUT");
        if (output is not null) File.WriteAllText(output, JsonSerializer.Serialize(catalog));
    }

    [Test]
    public void PreferenceNormalizationKeepsBootPinsAndLegacyLayoutDependenciesTogether()
    {
        var pins = new ProcessPins(MacFrameSource.IdentityPolicy); pins.Toggle(Process, false); pins.Toggle(Process, true);
        var original = new MacPreferences { BootId = "old", Pins = pins.Snapshot(), ActionsHidden = null, ProcessActionsHidden = true,
            CloseToMenuBar = true, MinimizeToMenuBar = true, MenuBarEnabled = false, Theme = "invalid", Palette = "High contrast",
            ChartMode = ResourceChartMode.Focus, VisibleMetrics = 0, FocusMetric = 9, PrimaryDiskId = "disk0", SecondaryDiskId = "disk0",
            ConnectionTrafficLayoutVersion = 0, ConnectionTrafficDisplay = 1, ConnectionSort = 3, Width = double.NaN,
            RetentionSeconds = 2, GaugePeakWindowSeconds = 2 };
        var migrated = original.Normalized("new");
        Assert.That(migrated.BootId, Is.EqualTo("new"));
        Assert.That(migrated.Pins, Has.Length.EqualTo(1)); Assert.That(migrated.Pins[0].Grouped, Is.True);
        Assert.That(original.Normalized("old").Pins, Has.Length.EqualTo(2));
        Assert.That(migrated.ActionsHidden, Is.True); Assert.That(migrated.ProcessActionsHidden, Is.True);
        Assert.That(migrated.CloseToMenuBar || migrated.MinimizeToMenuBar, Is.False);
        Assert.That(migrated.Palette, Is.EqualTo("High-Contrast & Inclusive"));
        Assert.That(migrated.FocusMetric, Is.EqualTo(5)); Assert.That(migrated.VisibleMetrics, Is.EqualTo(32));
        Assert.That(migrated.SecondaryDiskId, Is.Null);
        Assert.That(migrated.ConnectionSort, Is.EqualTo(5)); Assert.That(migrated.ConnectionTrafficDisplay, Is.EqualTo(3));
        Assert.That(migrated.ConnectionTrafficLayoutVersion, Is.EqualTo(2));
        Assert.That(migrated.Width, Is.EqualTo(836)); Assert.That(migrated.RetentionSeconds, Is.EqualTo(1800));
        Assert.That(migrated.GaugePeakWindowSeconds, Is.EqualTo(120));
        Assert.That(original.BootId, Is.EqualTo("old")); Assert.That(original.Pins, Has.Length.EqualTo(2));
    }

    [AvaloniaTest]
    public void ConnectionPinClickAddsRemovesAndRespectsCapacityAndUnreadablePaths()
    {
        var capture = TrafficIntegrationTests.Capture(1, 100);
        var view = new ConnectionsView(); view.Update(capture, capture.Sample, true);
        var row = ConnectionsPresentation.All(capture, []).Single();
        var button = new Button { DataContext = row };
        var args = new RoutedEventArgs(Button.ClickEvent);
        Call(view, "OnPinClick", button, args);
        Assert.That(args.Handled, Is.True); Assert.That(view.Pins, Is.EqualTo(new[] { row.Path }));
        Call(view, "OnPinClick", button, new RoutedEventArgs(Button.ClickEvent)); Assert.That(view.Pins, Is.Empty);
        Set(view, "_pins", Enumerable.Range(0, 256).Select(i => "/full/" + i).ToArray());
        Call(view, "OnPinClick", button, new RoutedEventArgs(Button.ClickEvent)); Assert.That(view.Pins, Has.Length.EqualTo(256));
        var invalid = new Button { DataContext = row with { Owner = row.Owner with { ImagePath = "" } } };
        args = new RoutedEventArgs(Button.ClickEvent); Call(view, "OnPinClick", invalid, args);
        Assert.That(args.Handled, Is.False); Assert.That(view.Pins, Has.Length.EqualTo(256));
    }

    [AvaloniaTest]
    public async Task JobProcessAndWorkerActionsRejectChangedLifetimesAndKeepCapturedSamples()
    {
        var process = Process; var sample = Sample(process) with { MonotonicTimestamp = Stopwatch.GetTimestamp() };
        var context = new LaunchdContext(Guid.NewGuid(), 501, "Aqua");
        var job = new LaunchdJob(new(context, "example.worker"), process.ProcessId, 0, process.Identity);
        var snapshot = new LaunchdSnapshot(sample.Timestamp, context, [job]);
        var view = new LaunchdView(_ => Task.FromResult(snapshot));
        var owner = new Window { Content = view, Width = 900, Height = 600 }; owner.Show();
        var navigated = new List<(ProcessUsage Process, MonitorSample Sample, bool Historical)>();
        view.ProcessRequested += (p, s, historical) => navigated.Add((p, s, historical));
        try
        {
            view.ObserveLiveSample(sample); await view.Refresh();
            Call(view, "ShowProcess", job); Assert.That(navigated, Has.Count.EqualTo(1));
            Call(view, "ShowProcess", job with { ObservedIdentity = (process with { CreationTicks = process.CreationTicks + 1 }).Identity });
            Assert.That(navigated, Has.Count.EqualTo(1));
            var tree = InvokeAsync(view, "ShowWorkerTree", job);
            var dialog = owner.OwnedWindows.OfType<JobWorkersWindow>().Single(); dialog.Close(); await tree;
            await InvokeAsync(view, "ShowWorkerTree", job with { ObservedIdentity = null });
            Assert.That(owner.OwnedWindows, Is.Empty);
            Set(view, "_liveAt", 0L); Call(view, "ShowProcess", job); Assert.That(navigated, Has.Count.EqualTo(1));
            var captured = sample with { MonotonicTimestamp = Stopwatch.GetTimestamp() };
            Field<LaunchdHistory>(view, "_jobHistory").Record(snapshot, captured.MonotonicTimestamp);
            view.SetInspection(captured, true); Call(view, "ShowProcess", job);
            Assert.That(navigated[^1].Historical, Is.True); Assert.That(navigated[^1].Sample, Is.SameAs(captured));
        }
        finally { await view.Stop(); owner.Close(); }
    }

    [AvaloniaTest]
    public async Task CopyProcessUsesTheSelectedObservationAndLeavesClipboardAloneWithoutSelection()
    {
        await using var harness = new ProductWorkflowTests.MainHarness(); var main = harness.Window;
        Record(main, Sample(Process));
        Assert.That(main.Clipboard, Is.Not.Null);
        var clipboard = main.Clipboard!;
        await clipboard.SetTextAsync("original");
        await InvokeAsync(main, "CopyProcess");
        var copied = await clipboard.TryGetTextAsync();
        Assert.That(copied, Does.Contain(Process.Name).And.Contain(Process.ImagePath));
        Assert.That(Field<string>(main, "_operationStatus"), Is.EqualTo("Process details copied."));
        Set(main, "_selection", new ProcessSelection(MacFrameSource.IdentityPolicy));
        await InvokeAsync(main, "CopyProcess"); Assert.That(await clipboard.TryGetTextAsync(), Is.EqualTo(copied));
    }

    [AvaloniaTest]
    public async Task SuspensionRequiresConfirmationAndResumesOnlyTheOwnedLifetime()
    {
        await using var harness = new ProductWorkflowTests.MainHarness(); var main = harness.Window;
        var api = new Signals(); Set(main, "_suspensions", new MacProcessSuspensions(api)); Record(main, Sample(Process));
        var cancelled = InvokeAsync(main, "SuspendSelectedProcess");
        main.OwnedWindows.OfType<ProcessDialog>().Single().Close(false); await cancelled;
        Assert.That(api.Sent, Is.Empty); Assert.That(Field<bool>(main, "_processActionPending"), Is.False);
        var confirmed = InvokeAsync(main, "SuspendSelectedProcess");
        main.OwnedWindows.OfType<ProcessDialog>().Single().Close(true); await confirmed;
        Assert.That(api.Sent, Is.EqualTo(new[] { 17 }));
        Assert.That(Field<string>(main, "_operationStatus"), Is.EqualTo("Process suspended."));
        await InvokeAsync(main, "SuspendSelectedProcess"); Assert.That(api.Sent, Has.Count.EqualTo(1));
        await InvokeAsync(main, "ResumeSelectedProcess"); Assert.That(api.Sent, Is.EqualTo(new[] { 17, 19 }));
        Assert.That(Field<MacProcessSuspensions>(main, "_suspensions").Count, Is.Zero);
    }

    private sealed class Signals : IMacSignalApi
    {
        private uint _status = 2;
        public uint UserId => 501;
        public int SelfPid => 999;
        public List<int> Sent { get; } = [];
        public MacActionSnapshot? ReadTarget(int pid) => pid != Process.ProcessId ? null : new(
            new(pid, 1, 100, 456, "Observed worker", 0, 0, 1) { EffectiveUserId = 501, Status = _status },
            new AuditToken { Value5 = (uint)pid, Value7 = 1 }, Process.ImagePath);
        public int Signal(AuditToken token, int signal) { Sent.Add(signal); _status = signal == 17 ? 4u : 2u; return 0; }
    }

    [AvaloniaTest]
    public async Task ObservedProcessNavigationUsesCapturedLifetimeAndRejectsPidOrPathSubstitutes()
    {
        await using var harness = new ProductWorkflowTests.MainHarness(); var main = harness.Window;
        var past = Sample(Process); var session = Record(main, past);
        var replacement = Process with { CreationTicks = Process.CreationTicks + 1 };
        var live = past with { Processes = [replacement], Timestamp = past.Timestamp.AddSeconds(1), MonotonicTimestamp = past.MonotonicTimestamp + Stopwatch.Frequency };
        session.Record(live, live);
        Call(main, "NavigateObservedProcess", Process, past, true);
        Assert.That(Field<HistoryInspection>(main, "_inspection").IsHistorical, Is.True);
        Assert.That(Field<ProcessSelection>(main, "_selection").Resolve([past], false, true, ProcessSort.Cpu)!.Usage.Identity, Is.EqualTo(Process.Identity));
        Call(main, "NavigateObservedProcess", Process, past, false);
        Assert.That(Field<HistoryInspection>(main, "_inspection").IsHistorical, Is.True, "A reused live PID cannot change the current selection");
        Call(main, "NavigateObservedProcess", replacement, live, false);
        Assert.That(Field<HistoryInspection>(main, "_inspection").IsHistorical, Is.False);
        Call(main, "NavigateObservedProcess", replacement with { ImagePath = "/different" }, live, true);
        Assert.That(Field<HistoryInspection>(main, "_inspection").IsHistorical, Is.False);
    }
}

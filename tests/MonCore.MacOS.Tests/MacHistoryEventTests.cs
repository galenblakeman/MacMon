using System.Diagnostics;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.NUnit;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using MacMon;
using MonCore.MacOS;
using MonCore.Monitoring;
using NUnit.Framework;

namespace MonCore.MacOS.Tests;

public sealed class MacHistoryEventTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 5, 12, 0, 0, TimeSpan.Zero);
    private static string Ips(int second = 20, string? id = null, string bug = "309", bool simulated = false, bool nonfatal = false) =>
        JsonSerializer.Serialize(new { bug_type = bug, timestamp = Start.AddYears(-1).ToString("O"), name = "Worker" }) + "\n" +
        JsonSerializer.Serialize(new { captureTime = Start.AddSeconds(second).ToString("O"), procName = "Worker", pid = 42,
            procLaunch = Start.AddMinutes(-1).ToString("O"), incident = id ?? Guid.NewGuid().ToString(), bundleInfo = new { CFBundleShortVersionString = "2.1" },
            exception = new { type = "EXC_BAD_ACCESS", signal = "SIGSEGV" }, termination = new { @namespace = "SIGNAL", code = 11 }, isSimulated = simulated, isNonFatal = nonfatal });
    private static IncidentEvent Crash(int second = 20) => MacDiagnosticReports.Parse(Ips(second), ".ips")!;
    private static IncidentWorkspace Workspace(int step = 1) => IncidentWorkspace.Capture(Enumerable.Range(0, 41).Where(i => i % step == 0)
        .Select(i => new MonitorSample(Start.AddSeconds(i), 20, [new(42, 100, "Worker", 2) { LifetimeDomain = ProcessLifetimeDomain.UnixMicroseconds }],
            0, MonotonicTimestamp: (i + 1L) * Stopwatch.Frequency)).ToArray(), [], null);
    private static IncidentEventResult Result(params IncidentEvent[] events) => new(events,
        [new("Application", IncidentEventCoverageStatus.Complete), new("System", IncidentEventCoverageStatus.Complete)], false);
    private static string Log(int second, string kind = "Error") => JsonSerializer.Serialize(new { timestamp = Start.AddSeconds(second).ToString("O"),
        messageType = kind, eventMessage = "Native\nmessage", processImagePath = "/Applications/Worker.app/Contents/MacOS/Worker" });

    [Test]
    public void ModernReportsUseCaptureTimeAndNeverInventWindowsProcessLifetimesOrCrashCodes()
    {
        var item = Crash(); var summary = MacDiagnosticReports.Summary(item)!;
        Assert.That(item.Timestamp, Is.EqualTo(Start.AddSeconds(20)));
        Assert.That(summary.App, Is.EqualTo("Worker")); Assert.That(summary.Version, Is.EqualTo("2.1"));
        Assert.That(summary.Reason, Does.Contain("EXC_BAD_ACCESS").And.Contain("SIGSEGV"));
        Assert.That(item.ProcessId, Is.Null); Assert.That(item.CreationTicks, Is.Null); Assert.That(item.CrashSignature, Is.Null);
        Assert.That(item.Message.Length, Is.LessThanOrEqualTo(300)); Assert.That(item.Message, Does.Not.Contain("\n"));
        Assert.That(MacDiagnosticReports.Parse(Ips(bug: "288"), ".ips"), Is.Null, "A stackshot does not prove a crash or hang");
        Assert.That(MacDiagnosticReports.Summary(MacDiagnosticReports.Parse(Ips(simulated: true), ".ips")!)!.Kind, Is.EqualTo("Diagnostic"));
        Assert.That(MacDiagnosticReports.Summary(MacDiagnosticReports.Parse(Ips(nonfatal: true), ".ips")!)!.Kind, Is.EqualTo("Diagnostic"));
        var mapped = IncidentEventMapper.Map(Result(item), Workspace().Samples).Single();
        Assert.That(mapped.ObservationIndex, Is.EqualTo(20)); Assert.That(mapped.LinkedProcess, Is.Null);
    }

    [Test]
    public void LegacyCrashAndExplicitHangReportsAreSupportedButGenericSpinsAreNotHangs()
    {
        var text = "Process: Worker [42]\nVersion: 1.2 (15)\nDate/Time: " + Start.ToString("yyyy-MM-dd HH:mm:ss.fff zzz") +
            "\nException Type: EXC_CRASH (SIGABRT)\n";
        Assert.That(MacDiagnosticReports.Summary(MacDiagnosticReports.Parse(text, ".crash")!)!.Kind, Is.EqualTo("Crash"));
        Assert.That(MacDiagnosticReports.Summary(MacDiagnosticReports.Parse(text, ".hang")!)!.Kind, Is.EqualTo("Hang"));
        Assert.That(MacDiagnosticReports.Parse(text, ".spin"), Is.Null);
        Assert.That(MacDiagnosticReports.Summary(MacDiagnosticReports.Parse(text + "Event: hang\n", ".spin")!)!.Kind, Is.EqualTo("Hang"));
        Assert.That(MacDiagnosticReports.Parse("not a report", ".crash"), Is.Null);
    }

    [Test]
    public async Task ReadersFilterTimeDeduplicateReportsAndExposeMalformedOrUnavailableSources()
    {
        var folder = Directory.CreateTempSubdirectory("diagnostic-reader-"); var id = Guid.NewGuid().ToString();
        try
        {
            File.WriteAllText(Path.Combine(folder.FullName, "one.ips"), Ips(id: id));
            File.WriteAllText(Path.Combine(folder.FullName, "duplicate.ips"), Ips(id: id));
            File.WriteAllText(Path.Combine(folder.FullName, "outside.ips"), Ips(70));
            File.WriteAllText(Path.Combine(folder.FullName, "bad.ips"), "bad\n{");
            var reader = new MacHistoryEventReader([folder.FullName], (_, _, _) => Task.FromResult(Log(21) + "\ninvalid\n" + Log(22, "Fault") + "\n" + Log(25, "Info") + "\n" + Log(90)));
            var result = await reader.ReadAsync(Start, Start.AddSeconds(40), CancellationToken.None);
            Assert.That(result.Events, Has.Count.EqualTo(3));
            Assert.That(result.Coverage.All(row => row.Status == IncidentEventCoverageStatus.Unreadable), Is.True);
            Assert.That(result.Events.Where(item => item.Provider == "macOS Unified log").All(item => item.Message == "Worker · Nativemessage"), Is.True);
            Assert.That(result.Events.All(item => item.Message.Length <= 300 && item.ProcessId is null), Is.True);
            var unavailable = new MacHistoryEventReader([folder.FullName], (_, _, _) => Task.FromException<string>(new UnauthorizedAccessException()));
            var partial = await unavailable.ReadAsync(Start, Start.AddSeconds(40), CancellationToken.None);
            Assert.That(partial.Events, Has.Count.EqualTo(1));
            Assert.That(partial.Coverage.Single(row => row.Log == "System").Status, Is.EqualTo(IncidentEventCoverageStatus.Unreadable));
        }
        finally { folder.Delete(true); }
    }

    [Test]
    public async Task CollectionLimitsTimeoutsAndCancellationRemainExplicitAndSavedEventsRoundTrip()
    {
        var folder = Directory.CreateTempSubdirectory("event-bounds-");
        try
        {
            File.WriteAllText(Path.Combine(folder.FullName, "report.ips"), Ips());
            var reader = new MacHistoryEventReader([folder.FullName], (_, _, _) => Task.FromResult(string.Join('\n', Enumerable.Range(0, 300).Select(_ => Log(21)))));
            var result = await reader.ReadAsync(Start, Start.AddSeconds(40), CancellationToken.None);
            Assert.That(result.LimitReached, Is.True); Assert.That(result.Events.Count, Is.LessThanOrEqualTo(500));
            var timeout = new MacHistoryEventReader([folder.FullName], (_, _, _) => Task.FromException<string>(new TimeoutException()));
            var partial = await timeout.ReadAsync(Start, Start.AddSeconds(40), CancellationToken.None);
            Assert.That(partial.Events, Has.Count.EqualTo(1));
            Assert.That(partial.Coverage.Single(row => row.Log == "System").Status, Is.EqualTo(IncidentEventCoverageStatus.TimedOut));
            var oversized = new MacHistoryEventReader([folder.FullName], (_, _, _) => Task.FromResult(new string('x', 1024 * 1024 + 1)));
            Assert.That((await oversized.ReadAsync(Start, Start.AddSeconds(40), CancellationToken.None)).LimitReached, Is.True);
            using var cancelled = new CancellationTokenSource(); cancelled.Cancel();
            Assert.CatchAsync<OperationCanceledException>(async () => await reader.ReadAsync(Start, Start.AddSeconds(40), cancelled.Token));
            var file = Path.Combine(folder.FullName, "roundtrip.mmincident");
            (Workspace().Snapshot() with { WindowsEvents = partial }).Save(file);
            var loaded = IncidentRecording.Load(file);
            Assert.That(MacDiagnosticReports.Summary(loaded.WindowsEvents.Events.Single())!.App, Is.EqualTo("Worker"));
            var sliced = IncidentSaveRange.Slice(loaded, 30);
            Assert.That(sliced.WindowsEvents.Events, Has.Count.EqualTo(1));
        }
        finally { folder.Delete(true); }
    }

    [Test]
    public async Task ReportLimitPrioritizesNewestReportsAcrossFolders()
    {
        var folder = Directory.CreateTempSubdirectory("recent-diagnostics-");
        var other = Directory.CreateTempSubdirectory("system-diagnostics-");
        try
        {
            var old = Ips(90);
            for (var i = 0; i < 512; i++)
            {
                var file = Path.Combine(folder.FullName, i + ".ips"); File.WriteAllText(file, old);
                File.SetLastWriteTimeUtc(file, DateTime.UnixEpoch);
            }
            File.WriteAllText(Path.Combine(other.FullName, "newest.ips"), Ips(20));
            var result = await new MacHistoryEventReader([folder.FullName, other.FullName], (_, _, _) => Task.FromResult("")).ReadAsync(Start, Start.AddSeconds(40), CancellationToken.None);
            Assert.That(result.LimitReached, Is.True);
            Assert.That(result.Events.Single().Timestamp, Is.EqualTo(Start.AddSeconds(20)));
        }
        finally { folder.Delete(true); other.Delete(true); }
    }

    [AvaloniaTest]
    public async Task SidebarCollapsesGroupsCrashesSelectsEventsAndPreservesThemInTheFrozenRecording()
    {
        var first = Crash(20); var second = Crash(30); var diagnostic = MacDiagnosticReports.Parse(Ips(25, simulated: true), ".ips")!;
        var workspace = Workspace();
        var window = new HistoryWindow(workspace, eventReader: (_, _, _) => Task.FromResult(Result(first, second, diagnostic)));
        window.Show(); await window.EventsTask; Dispatcher.UIThread.RunJobs();
        try
        {
            Assert.That(window.FindControl<ScrollViewer>("EventsBody")!.IsVisible, Is.False);
            var changed = false;
            window.EventsSidebarChanged += (collapsed, _) => changed = !collapsed;
            window.FindControl<Button>("EventsToggle")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.That(changed, Is.True); Assert.That(window.FindControl<ScrollViewer>("EventsBody")!.IsVisible, Is.True);
            var crashes = window.FindControl<ListBox>("CrashList")!;
            var group = crashes.ItemsSource!.Cast<HistoryCrashRow>().Single();
            Assert.That(group.Events, Has.Count.EqualTo(2)); Assert.That(group.Label, Does.Contain("2 reports"));
            crashes.SelectedItem = group;
            Assert.That(workspace.Index, Is.EqualTo(30));
            Assert.That(window.FindControl<TextBlock>("SelectedEventDetails")!.Text, Does.Contain("EXC_BAD_ACCESS"));
            Assert.That(window.FindControl<CpuChart>("Timeline")!.SelectedHistoryEvent, Is.EqualTo(second));
            Assert.That(workspace.Snapshot().WindowsEvents.Events, Has.Count.EqualTo(3));
            Dispatcher.UIThread.RunJobs();
            var chart = window.FindControl<CpuChart>("Timeline")!;
            var plot = ResourceCharts.Plot(chart.Panels.Single());
            var x = plot.Right - (ProcessRanking.Moment(workspace.Samples[^1]) - ProcessRanking.Moment(workspace.Samples[20])) / chart.RangeSeconds * plot.Width;
            var point = chart.TranslatePoint(new Point(x, plot.Y + 18), window)!.Value;
            window.MouseDown(point, MouseButton.Left); window.MouseUp(point, MouseButton.Left);
            Assert.That(workspace.Index, Is.EqualTo(20));
            Assert.That(chart.SelectedHistoryEvent, Is.EqualTo(first));
            window.ConfigureEventsSidebar(false, double.NaN);
            Assert.That(window.FindControl<Grid>("EventPanels")!.ColumnDefinitions[2].Width.Value, Is.EqualTo(.5));
        }
        finally { window.Close(); }
    }

    [AvaloniaTest]
    public async Task SavedIncidentDoesNotReadLocalEventsAndPendingLiveReadsCannotReplaceOpenedEvents()
    {
        var folder = Directory.CreateTempSubdirectory("saved-events-"); var native = Result(Crash(20));
        var file = Path.Combine(folder.FullName, "saved.mmincident"); (Workspace().Snapshot() with { WindowsEvents = native }).Save(file);
        var pending = new TaskCompletionSource<IncidentEventResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var window = new HistoryWindow(Workspace(), eventReader: (_, _, _) => pending.Task);
        window.Show(); var read = window.EventsTask;
        try
        {
            await window.LoadSavedIncident(file); await read;
            pending.TrySetResult(Result(Crash(30))); Dispatcher.UIThread.RunJobs();
            var group = window.FindControl<ListBox>("CrashList")!.ItemsSource!.Cast<HistoryCrashRow>().Single();
            Assert.That(group.Events.Single().Timestamp, Is.EqualTo(Start.AddSeconds(20)));
            var calls = 0;
            var saved = new HistoryWindow(new IncidentWorkspace(IncidentRecording.Load(file)), openedRecording: true,
                eventReader: (_, _, _) => { calls++; return Task.FromResult(Result()); });
            try { await saved.EventsTask; Assert.That(calls, Is.Zero); }
            finally { saved.Close(); }
        }
        finally { pending.TrySetResult(native); window.Close(); folder.Delete(true); }
    }

    [AvaloniaTest]
    public async Task RefreshAndCloseCancelStaleEventsAndMissingObservationsDoNotInventASelection()
    {
        var pending = new TaskCompletionSource<IncidentEventResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var empty = IncidentWorkspace.Capture([], [], null);
        var window = new HistoryWindow(Workspace(), reload: () => new(empty, null, null), eventReader: (_, _, _) => pending.Task);
        window.Show(); var read = window.EventsTask;
        try
        {
            await window.Reload(); await read;
            pending.TrySetResult(Result(Crash())); Dispatcher.UIThread.RunJobs();
            Assert.That(empty.Snapshot().WindowsEvents.Events, Is.Empty);
            Assert.That(window.FindControl<TextBlock>("EventCoverage")!.Text, Does.Contain("Not collected").And.Not.Contain("Reading"));
        }
        finally { pending.TrySetResult(Result()); window.Close(); }
        var sparse = Workspace(10); sparse.Select(0);
        var between = new HistoryWindow(sparse, eventReader: (_, _, _) => Task.FromResult(Result(Crash(25))));
        between.Show(); await between.EventsTask;
        try
        {
            between.FindControl<ListBox>("CrashList")!.SelectedItem = between.FindControl<ListBox>("CrashList")!.ItemsSource!.Cast<HistoryCrashRow>().Single();
            Assert.That(sparse.Index, Is.Zero);
            Assert.That(between.FindControl<TextBlock>("SelectedEventDetails")!.Text, Does.Contain("Between retained observations"));
        }
        finally { between.Close(); }
        var late = new TaskCompletionSource<IncidentEventResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var closingWorkspace = Workspace();
        var closing = new HistoryWindow(closingWorkspace, eventReader: (_, _, _) => late.Task);
        closing.Show(); var closingRead = closing.EventsTask; closing.Close();
        await closingRead.WaitAsync(TimeSpan.FromSeconds(5));
        late.SetResult(Result(Crash())); Dispatcher.UIThread.RunJobs();
        Assert.That(closingWorkspace.Snapshot().WindowsEvents.Events, Is.Empty);
    }

    [AvaloniaTest]
    public async Task EventsCompletedWhileTheSaveDialogIsOpenAreIncludedWithoutChangingItsFrozenSelection()
    {
        var folder = Directory.CreateTempSubdirectory("save-late-events-");
        var pending = new TaskCompletionSource<IncidentEventResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var workspace = Workspace(); workspace.Select(20);
        var window = new HistoryWindow(workspace, eventReader: (_, _, _) => pending.Task);
        window.Show();
        try
        {
            var path = Path.Combine(folder.FullName, "with-events.mmincident");
            window.ShowIncidentSave = async dialog =>
            {
                try
                {
                    pending.SetResult(Result(Crash(20)));
                    await window.EventsTask;
                    return new(path, 30, false);
                }
                finally { dialog.Close(); }
            };
            await window.Save(folder.FullName);
            var saved = IncidentRecording.Load(path);
            Assert.That(saved.WindowsEvents.Events, Has.Count.EqualTo(1));
            Assert.That(saved.Observations[saved.SelectedIndex].Sample.Timestamp, Is.EqualTo(Start.AddSeconds(20)));
            Assert.That(new MacPreferences { HistoryEventsCollapsed = false, HistoryEventsRatio = double.PositiveInfinity }.Normalized("boot").HistoryEventsRatio, Is.EqualTo(.5));
        }
        finally { pending.TrySetResult(Result()); window.Close(); folder.Delete(true); }
    }

    [AvaloniaTest]
    public async Task EventsSidebarRendersExpandedAndCollapsedInEveryLanguage()
    {
        var output = Environment.GetEnvironmentVariable("MACMON_RENDER_OUTPUT"); if (output is not null) Directory.CreateDirectory(output);
        try
        {
            foreach (var language in LocalizationTests.SupportedLanguages)
            foreach (var theme in new[] { "Light", "Dark" })
            {
                UiText.Apply(language); ((App)Application.Current!).ApplyAppearance(theme, "Classic");
                var workspace = Workspace(); workspace.Select(20);
                var window = new HistoryWindow(workspace, eventReader: (_, _, _) => Task.FromResult(Result(Crash(20), Crash(30)))) { Width = 1000, Height = 760 };
                window.Show(); await window.EventsTask; Dispatcher.UIThread.RunJobs();
                try
                {
                    void Render(string suffix)
                    {
                        Dispatcher.UIThread.RunJobs(); if (output is null) return;
                        using var bitmap = new RenderTargetBitmap(new PixelSize(1000, 760)); bitmap.Render(window);
                        bitmap.Save(Path.Combine(output, $"history-events-{language}-{theme}-{suffix}.png"), PngBitmapEncoderOptions.Default);
                    }
                    Render("collapsed"); window.ConfigureEventsSidebar(false, .4); Render("expanded");
                    var list = window.FindControl<ListBox>("CrashList")!; list.SelectedItem = list.ItemsSource!.Cast<HistoryCrashRow>().Single();
                    Render("selected");
                    Assert.That(window.FindControl<TextBlock>("SelectedEventDetails")!.Text, Does.Contain("Worker"));
                }
                finally { window.Close(); }
            }
        }
        finally { UiText.Apply("en"); ((App)Application.Current!).ApplyAppearance("Dark", "Classic"); }
    }

    [Test]
    public async Task NativeUnifiedLogQueryReturnsABoundedResultWithoutElevation()
    {
        if (!OperatingSystem.IsMacOS()) Assert.Ignore("macOS integration");
        var now = DateTimeOffset.UtcNow;
        var result = await new MacHistoryEventReader([]).ReadAsync(now.AddSeconds(-2), now, CancellationToken.None);
        Assert.That(result.Events.Count, Is.LessThanOrEqualTo(500));
        Assert.That(result.Coverage, Has.Count.EqualTo(2));
        TestContext.WriteLine("Unified log coverage: " + result.Coverage.Single(row => row.Log == "System").Status);
    }
}

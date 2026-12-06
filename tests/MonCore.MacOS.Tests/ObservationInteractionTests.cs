using System.Diagnostics;
using System.Reflection;
using Avalonia.Controls;
using Avalonia.Headless.NUnit;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using MacMon;
using MonCore.MacOS;
using MonCore.Monitoring;
using NUnit.Framework;

namespace MonCore.MacOS.Tests;

[NonParallelizable]
public sealed class ObservationInteractionTests
{
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    private static T Field<T>(object target, string name) => (T)target.GetType().GetField(name, Private)!.GetValue(target)!;
    private static void Set(object target, string name, object? value) => target.GetType().GetField(name, Private)!.SetValue(target, value);
    private static object? Call(object target, string name, params object?[] args) => target.GetType().GetMethod(name, Private)!.Invoke(target, args);
    private static Task InvokeAsync(object target, string name, params object?[] args) => (Task)Call(target, name, args)!;
    private static ProcessUsage Process => new(123, 100_000_456, "Observed properties", 12)
    { LifetimeDomain = ProcessLifetimeDomain.UnixMicroseconds, ImagePath = "/test/observed", WorkingSetBytes = 1024 };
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
    public async Task JobDetailsDescribeOnlyTheSelectedVerifiedObservation()
    {
        var process = Process; var sample = TablePresentationTests.Sample() with { Processes = [process], MonotonicTimestamp = Stopwatch.GetTimestamp() };
        var context = new LaunchdContext(Guid.NewGuid(), 501, "Aqua");
        var job = new LaunchdJob(new(context, "example.details"), process.ProcessId, 0, process.Identity);
        var snapshot = new LaunchdSnapshot(sample.Timestamp, context, [job]);
        var view = new LaunchdView(_ => Task.FromResult(snapshot)); var owner = new Window { Content = view }; owner.Show();
        try
        {
            Assert.That(Call(view, "Details"), Is.Null);
            view.ObserveLiveSample(sample); await view.Refresh(); view.FindControl<ListBox>("JobList")!.SelectedIndex = 0;
            var text = (string)Call(view, "Details")!;
            Assert.That(text, Does.Contain(job.Id.Label).And.Contain(process.ImagePath).And.Contain("Live"));
            Set(view, "_liveAt", 0L);
            Assert.That((string)Call(view, "Details")!, Does.Contain("no fresh matching lifetime"));
        }
        finally { await view.Stop(); owner.Close(); }
    }

    [AvaloniaTest]
    public async Task ProcessRowPinsUseTheClickedLifetimeAndRejectForeignCapturedPins()
    {
        await using var harness = new ProductWorkflowTests.MainHarness(); var main = harness.Window;
        var sample = TablePresentationTests.Sample() with { Processes = [Process] }; Record(main, sample);
        var button = new Button { DataContext = new ProcessRow(Process) };
        var args = new RoutedEventArgs(Button.ClickEvent); Call(main, "OnRowPinClick", button, args);
        Assert.That(args.Handled, Is.True); Assert.That(Field<ProcessPins>(main, "_pins").Contains(Process, false), Is.True);
        Call(main, "OnRowPinClick", button, new RoutedEventArgs(Button.ClickEvent));
        Assert.That(Field<ProcessPins>(main, "_pins").Contains(Process, false), Is.False);
        var mismatch = new Button { DataContext = new ProcessRow(Process, Grouped: true) };
        args = new RoutedEventArgs(Button.ClickEvent); Call(main, "OnRowPinClick", mismatch, args); Assert.That(args.Handled, Is.False);
        Field<HistoryProvenance>(main, "_historyOrigins").Restore([new(sample, "foreign-boot")]);
        Call(main, "InspectSample", sample);
        args = new RoutedEventArgs(Button.ClickEvent); Call(main, "OnRowPinClick", button, args);
        Assert.That(args.Handled, Is.False); Assert.That(Field<ProcessPins>(main, "_pins").Contains(Process, false), Is.False);
    }

    [AvaloniaTest]
    public async Task UsageCopyUsesItsFrozenPeriodAndMissingPeriodKeepsTheClipboard()
    {
        await using var harness = new ProductWorkflowTests.MainHarness(); var main = harness.Window;
        var clipboard = main.Clipboard!; await clipboard.SetTextAsync("original");
        Set(main, "_usagePeriod", null); await InvokeAsync(main, "CopyUsageRows");
        Assert.That(await clipboard.TryGetTextAsync(), Is.EqualTo("original"));
        var since = DateTimeOffset.UnixEpoch; var latest = since.AddSeconds(30);
        main.FindControl<ListBox>("UsageList")!.ItemsSource = Array.Empty<UsageRow>();
        Set(main, "_usagePeriod", new UsagePeriod([], 100, 25, since, latest, true));
        await InvokeAsync(main, "CopyUsageRows");
        var text = await clipboard.TryGetTextAsync();
        Assert.That(text, Does.Contain(since.ToString("O")).And.Contain(latest.ToString("O")).And.Contain("Not attributed"));
        Assert.That(Field<string>(main, "_operationStatus"), Is.EqualTo("Copied 0 usage rows"));
    }

    [AvaloniaTest]
    public async Task ProcessPropertiesRejectReentryAndReleaseTheGuardAfterClosing()
    {
        await using var harness = new ProductWorkflowTests.MainHarness(); var main = harness.Window;
        Record(main, TablePresentationTests.Sample() with { Processes = [Process] });
        var opening = InvokeAsync(main, "ShowProcessDetails");
        var began = Stopwatch.GetTimestamp();
        while (!main.OwnedWindows.OfType<ProcessDialog>().Any() && Stopwatch.GetElapsedTime(began).TotalSeconds < 8)
            await Task.Delay(10);
        var dialog = main.OwnedWindows.OfType<ProcessDialog>().Single();
        Assert.That(dialog.Title, Is.EqualTo("Process properties"));
        Assert.That(dialog.FindControl<TextBox>("Details")!.Text, Does.Contain(Process.Name).And.Contain(Process.ImagePath));
        await InvokeAsync(main, "ShowProcessDetails"); Assert.That(main.OwnedWindows.Count(), Is.EqualTo(1));
        dialog.Close(); await opening;
        Assert.That(Field<bool>(main, "_readingProcessDetails"), Is.False);
    }

    [AvaloniaTest]
    public async Task ConnectionNavigationRejectsReusedPidsAndRetainsCapturedContext()
    {
        await using var harness = new ProductWorkflowTests.MainHarness(); var main = harness.Window;
        var past = TablePresentationTests.Sample() with { Processes = [Process] }; var session = Record(main, past);
        var replacement = Process with { CreationTicks = Process.CreationTicks + 1 };
        var live = past with { Timestamp = past.Timestamp.AddSeconds(1), MonotonicTimestamp = past.MonotonicTimestamp + Stopwatch.Frequency, Processes = [replacement] };
        session.Record(live, live); var tabs = main.FindControl<TabControl>("DataTabs")!; tabs.SelectedIndex = 2;
        Call(main, "NavigateConnectionProcess", Process); Assert.That(tabs.SelectedIndex, Is.EqualTo(2));
        Call(main, "NavigateConnectionProcess", replacement); Assert.That(tabs.SelectedIndex, Is.Zero);
        Assert.That(main.FindControl<RadioButton>("GroupProcesses")!.IsChecked, Is.True);
        Call(main, "InspectSample", past); tabs.SelectedIndex = 2;
        Call(main, "NavigateConnectionProcess", Process); Assert.That(tabs.SelectedIndex, Is.Zero);
        Assert.That(Field<HistoryInspection>(main, "_inspection").IsHistorical, Is.True);
        tabs.SelectedIndex = 2; Call(main, "NavigateConnectionProcess", Process with { ImagePath = "/different" });
        Assert.That(tabs.SelectedIndex, Is.EqualTo(2));
    }

    [Test]
    public async Task LaunchctlJobValidationAndPreCancelledRequestsNeverExecuteACommand()
    {
        var runner = new LaunchctlRunner();
        foreach (var command in new[] { "list", "restart", "--help" })
            Assert.Throws<ArgumentException>(() => runner.RunJob(command, "example.fixture", CancellationToken.None));
        foreach (var label in new[] { "", "-option", "bad\nlabel" })
            Assert.Throws<ArgumentException>(() => runner.RunJob("start", label, CancellationToken.None));
        if (!OperatingSystem.IsMacOS()) return;
        using var cancelled = new CancellationTokenSource(); cancelled.Cancel();
        foreach (var command in new[] { "start", "stop" })
        {
            var task = runner.RunJob(command, "org.macmon.tests.fixture", cancelled.Token);
            try { await task; Assert.Fail("A pre-cancelled request must stop before process launch."); }
            catch (OperationCanceledException) { }
        }
    }

    [Test]
    public void ResourceCsvPreservesMultilineQuotingAndCleansFailedAtomicWrites()
    {
        var directory = Directory.CreateTempSubdirectory("macmon-csv-atomic-");
        var sample = TablePresentationTests.Sample() with { Resources = new()
        {
            NetworkName = "Wi-\"Fi\"\ninterface",
            CpuTemperature = new(Guid.NewGuid(), "cpu", "CPU", "sensor", "=CPU,\"core\"\nsecond line", 70, "fixture")
        } };
        try
        {
            var path = Path.Combine(directory.FullName, "resource.csv"); MacResourceCsv.Write(path, [sample]);
            var csv = File.ReadAllText(path);
            Assert.That(csv, Does.Contain("cpu_temperature_celsius").And.Contain("\"'=CPU,\"\"core\"\"\nsecond line\""));
            var blocked = Path.Combine(directory.FullName, "blocked"); Directory.CreateDirectory(blocked);
            Assert.Throws<IOException>(() => MacResourceCsv.Write(blocked, [sample]));
            Assert.That(Directory.Exists(blocked), Is.True);
            Assert.That(Directory.GetFiles(directory.FullName, "*.tmp"), Is.Empty);
        }
        finally { directory.Delete(true); }
    }
}

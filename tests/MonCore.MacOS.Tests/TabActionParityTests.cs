using System.Diagnostics;
using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using Avalonia.Headless.NUnit;
using Avalonia.Interactivity;
using Avalonia.Threading;
using MacMon;
using MonCore.MacOS;
using MonCore.Monitoring;
using NUnit.Framework;

namespace MonCore.MacOS.Tests;

public sealed class TabActionParityTests
{
    private static T Field<T>(object target, string name) => (T)target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(target)!;
    private static ProcessUsage Process(long start = 100, string path = "/Applications/Exact.app/Contents/MacOS/Exact") =>
        new(42, start, "Exact", 12) { LifetimeDomain = ProcessLifetimeDomain.UnixMicroseconds, ImagePath = path, WorkingSetBytes = 1024, IoBytesPerSecond = 2048, ThreadCount = 2 };
    private static MonitorSample Sample(int second, params ProcessUsage[] processes) => new(DateTimeOffset.UnixEpoch.AddSeconds(second), 10, processes, 0,
        MonotonicTimestamp: second * Stopwatch.Frequency) { IntervalSeconds = 1, IntervalCpuTicks = TimeSpan.TicksPerSecond };

    [Test]
    public void ProcessHistoryRejectsReusedPidsAndDifferentExecutableCaseAndPreservesGaps()
    {
        var target = Process();
        var samples = new[] { Sample(1, target), Sample(2, target with { CreationTicks = 200 }), Sample(3, Process(path: target.ImagePath.ToLowerInvariant())), Sample(4, target) with { IsGap = true } };
        var individual = RowHistoryText.Process(target, false, samples).Split('\n');
        Assert.That(individual.Single(line => line.StartsWith(samples[0].Timestamp.ToString("O"))), Does.Contain("\t12\t1024\t2048\t2"));
        Assert.That(individual.Single(line => line.StartsWith(samples[1].Timestamp.ToString("O"))), Does.Contain("\t—\t—\t—\t—"));
        Assert.That(individual.Single(line => line.StartsWith(samples[2].Timestamp.ToString("O"))), Does.Contain("\t—\t—\t—\t—"));
        Assert.That(individual.Single(line => line.StartsWith(samples[3].Timestamp.ToString("O"))), Does.Contain("\t—\t1024\t—\t2"));
        var grouped = RowHistoryText.Process(target, true, samples).Split('\n');
        Assert.That(grouped.Single(line => line.StartsWith(samples[1].Timestamp.ToString("O"))), Does.Contain("\t12\t1024\t2048\t2"));
    }

    [Test]
    public void JobHistoryUsesEachInventoriesHostLifetimeAndDoesNotProjectTheCurrentHostBackwards()
    {
        var context = new LaunchdContext(Guid.NewGuid(), 501, "Aqua"); var id = new LaunchdJobId(context, "example.job");
        var before = Process(); var after = Process(200);
        var first = Sample(1, before); var second = Sample(2, after);
        var history = new LaunchdHistory();
        history.Record(new(first.Timestamp, context, [new(id, before.ProcessId, 0, before.Identity)]), first.MonotonicTimestamp);
        history.Record(new(second.Timestamp, context, [new(id, after.ProcessId, 0, after.Identity)]), second.MonotonicTimestamp);
        var text = RowHistoryText.Job(id, [first, second], history.At);
        Assert.That(text.Split('\n').Count(line => line.Contains("\t12\t1024\t2048\t2")), Is.EqualTo(2));
        Assert.That(RowHistoryText.Job(new(new(Guid.NewGuid(), 501, "Aqua"), id.Label), [first, second], history.At), Does.Not.Contain("\t12\t1024"));
    }

    [Test]
    public void TrafficHistoryStopsAtTheChosenCaptureAndExcludesDifferentSessionsAndUnavailableReadings()
    {
        var first = TrafficIntegrationTests.Capture(1, 100, 123);
        var end = TrafficIntegrationTests.Capture(3, 300, 456);
        var otherSession = TrafficIntegrationTests.Capture(2, 200, 789);
        otherSession = otherSession with { Network = otherSession.Network! with { ObservationSessionId = Guid.NewGuid() } };
        var future = TrafficIntegrationTests.Capture(4, 999999, 99999);
        var row = ConnectionsPresentation.All(end, []).Single();
        var text = RowHistoryText.Traffic(row, end, [first, otherSession, end, future]);
        Assert.That(text, Does.Contain("\t123\t246\t100\t200"));
        Assert.That(text, Does.Contain("\t456\t912\t300\t600"));
        Assert.That(text, Does.Not.Contain("99999")); Assert.That(text, Does.Not.Contain("789"));
        var unavailable = first with { Network = first.Network! with { Quality = ProcessNetworkQuality.Unavailable } };
        Assert.That(RowHistoryText.Traffic(row, end, [unavailable, end]), Does.Not.Contain("\t123\t246"));
    }

    [AvaloniaTest]
    public void TargetedCaptureShortcutCreatesAReviewableDraftAndCancelDoesNotSave()
    {
        var preferences = new MacPreferences(); var saved = false;
        var window = new SettingsWindow(preferences, [], SettingsSection.General, true, _ => { saved = true; return Task.FromResult<string?>(null); });
        try
        {
            window.PrepareCaptureRule(new(false, Process().ImagePath)); window.Show(); Dispatcher.UIThread.RunJobs();
            Assert.That(window.Section, Is.EqualTo(SettingsSection.AutomaticCaptures));
            var editor = window.FindControl<CaptureSettingsEditor>("CaptureEditor")!;
            var targets = editor.FindControl<TargetCaptureEditor>("TargetEditor")!;
            Assert.That(targets.FindControl<TextBox>("TargetName")!.Text, Is.EqualTo(Process().ImagePath));
            Assert.That(editor.ValidationError, Is.Not.Null, "Review and add the rule before saving");
            targets.FindControl<Button>("ApplyRuleButton")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var draft = editor.Value;
            var rule = draft.Rules.Single(r => r.Metric == CaptureMetric.ApplicationCpu);
            Assert.That(rule.Target, Is.EqualTo(Process().ImagePath)); Assert.That(rule.Enabled, Is.True);
            Assert.That(draft.Enabled, Is.EqualTo(preferences.Captures.Enabled), "The shortcut does not start monitoring automatically");
            Assert.That(preferences.Captures.Rules.Single(r => r.Metric == CaptureMetric.ApplicationCpu).Target, Is.Not.EqualTo(rule.Target));
            window.FindControl<Button>("CancelSettings")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.That(saved, Is.False);
        }
        finally { window.Close(); }
        Assert.That(new CaptureRuleTarget(false, "Exact").Valid, Is.False);
        Assert.That(new CaptureRuleTarget(true, "example.job").Valid, Is.True);
        Assert.That(new CaptureRuleTarget(true, "bad\njob").Valid, Is.False);
    }

    [AvaloniaTest]
    public void ProcessMoreNavigationFindsExactExecutableRowsAndUnavailableUsageLinksAreDisabled()
    {
        var main = new MainWindow(); Field<WindowViewState>(main, "_viewState").SetMode(false);
        main.FindControl<Grid>("MainLayout")!.IsVisible = true; main.FindControl<CompactView>("CompactPanel")!.IsVisible = false;
        var shell = main.Content; main.Content = null;
        var host = new Window { Width = 1100, Height = 800, Content = shell };
        try
        {
            host.Show();
            var capture = TrafficIntegrationTests.Capture(1, 100);
            var session = Field<MonitorSession>(main, "_session");
            session.Record(capture.Sample, capture.Sample, connections: capture.Connections, network: capture.Network);
            typeof(MonitorSession).GetField("<HasLiveSample>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(session, true);
            typeof(MainWindow).GetMethod("UpdateProcesses", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(main, null);
            var processes = main.FindControl<ListBox>("ProcessList")!;
            processes.SelectedItem = ((IEnumerable<ProcessRow>)processes.ItemsSource!).Single();
            Dispatcher.UIThread.RunJobs();
            var rowBorder = processes.GetVisualDescendants().OfType<Border>().Single(border => border.Classes.Contains("dataRow"));
            var point = rowBorder.TranslatePoint(new Point(80, rowBorder.Bounds.Height / 2), host)!.Value;
            host.MouseMove(point); host.MouseDown(point, MouseButton.Right); host.MouseUp(point, MouseButton.Right);
            Dispatcher.UIThread.RunJobs();
            Assert.That(rowBorder.ContextMenu?.IsOpen, Is.True, "A real secondary click opens the process row menu");
            var addCapture = rowBorder.ContextMenu!.Items.OfType<MenuItem>().Single(item => Equals(item.Header, UiText.Get("Add auto capture rule")));
            Assert.That(addCapture.IsEnabled, Is.True);
            rowBorder.ContextMenu.Close();
            Assert.That(main.FindControl<Button>("ShowProcessConnections")!.IsEnabled, Is.True);
            main.FindControl<Button>("ShowProcessConnections")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            Assert.That(main.FindControl<TabControl>("DataTabs")!.SelectedIndex, Is.EqualTo(2));
            var connections = main.FindControl<ConnectionsView>("ConnectionsPanel")!;
            Assert.That(((ConnectionRow)connections.FindControl<ListBox>("ConnectionList")!.SelectedItem!).Path, Is.EqualTo(capture.Owners[0].ImagePath));
            main.FindControl<TabControl>("DataTabs")!.SelectedIndex = 0;
            Assert.That(main.FindControl<Button>("ShowProcessUsage")!.IsEnabled, Is.True);
            main.FindControl<Button>("ShowProcessUsage")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            Assert.That(main.FindControl<TabControl>("DataTabs")!.SelectedIndex, Is.EqualTo(3));
            var usage = main.FindControl<ListBox>("UsageList")!;
            Assert.That(((UsageRow)usage.SelectedItem!).Path, Is.EqualTo(capture.Owners[0].ImagePath));
            var row = (UsageRow)usage.SelectedItem!;
            usage.ItemsSource = new[] { row with { App = row.App with { ImagePath = "/gone", Running = 0, LastActive = null } } };
            usage.SelectedIndex = 0;
            Assert.That(NavigationInteractionTests.UsageProcessMenu(main, (UsageRow)usage.SelectedItem!).IsEnabled, Is.False);
        }
        finally { host.Close(); }
    }
}

using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.NUnit;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using MacMon;
using MonCore.MacOS;
using MonCore.Monitoring;
using NUnit.Framework;

namespace MonCore.MacOS.Tests;

public sealed class HistoryEventNavigationTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 5, 12, 0, 0, TimeSpan.Zero);
    private static readonly ProcessUsage Owner = new(42, 100, "Worker", 2) { ImagePath = "/Applications/Worker.app/Contents/MacOS/Worker" };
    private static MonitorSample Sample(int second, params ProcessUsage[] processes) => new(Start.AddSeconds(second), 20, processes, 0,
        MonotonicTimestamp: (second + 1L) * Stopwatch.Frequency) { IntervalSeconds = 1 };
    private static IncidentEvent Event(int second, int? pid = 42, long? lifetime = 100) => new(Start.AddSeconds(second), "Application", 1,
        IncidentEventLevel.Error, "Recorded failure", pid, lifetime);
    private static IncidentEventResult Events(params IncidentEvent[] events) => new(events, [new("Application", IncidentEventCoverageStatus.Complete), new("System", IncidentEventCoverageStatus.Complete)], false);
    private static IncidentWorkspace Workspace(IncidentEvent[] events, params MonitorSample[] samples) => new(
        IncidentWorkspace.Capture(samples, [], samples[0]).Snapshot() with { WindowsEvents = Events(events) });
    private static void Select(HistoryWindow window, IncidentEvent item)
    {
        var list = window.FindControl<ListBox>("EventsList")!;
        list.SelectedItem = list.ItemsSource!.Cast<HistoryEventRow>().Single(row => row.Mapping.Event == item);
    }
    private static IncidentEvent Crash(int second, string reason = "EXC_BAD_ACCESS") => MacDiagnosticReports.Parse(
        "{\"bug_type\":\"309\"}\n" + System.Text.Json.JsonSerializer.Serialize(new { captureTime = Start.AddSeconds(second).ToString("O"),
            procName = "Worker", incident = Guid.NewGuid().ToString(), exception = new { type = reason } }), ".ips")!;

    [AvaloniaTest]
    public void LinkedEventSelectsTheExactLifetimeInMomentTableAndScrollsToItsRow()
    {
        var item = Event(1);
        var others = Enumerable.Range(100, 100).Select(pid => Owner with { ProcessId = pid, CpuPercent = 80 }).ToArray();
        var workspace = Workspace([item], Sample(0, Owner), Sample(1, [.. others, Owner]));
        var window = new HistoryWindow(workspace, openedRecording: true) { Width = 1100, Height = 850 }; window.Show();
        try
        {
            window.ConfigureEventsSidebar(false, .3); Select(window, item); Dispatcher.UIThread.RunJobs();
            Assert.That(workspace.Index, Is.EqualTo(1));
            Assert.That(window.FindControl<TabControl>("DetailViews")!.SelectedItem, Is.SameAs(window.FindControl<TabItem>("MomentTab")));
            var list = window.FindControl<ListBox>("MomentProcesses")!;
            var row = (HistoryMomentRow)list.SelectedItem!;
            Assert.That(row.Process!.Identity, Is.EqualTo(Owner.Identity)); Assert.That(row.Path, Is.EqualTo(Owner.ImagePath));
            Assert.That(row.Cpu, Is.EqualTo("2.0%"));
            list.UpdateLayout(); Dispatcher.UIThread.RunJobs();
            Assert.That(list.ContainerFromItem(row), Is.Not.Null, "The linked row beyond the initial viewport must be realized by scrolling");
        }
        finally { window.Close(); }
    }

    [AvaloniaTest]
    public void MissingLinkedProcessGetsUnknownMeasurementsAndNeverSelectsAReusedPid()
    {
        var item = Event(1); var reused = Owner with { CreationTicks = 200, CpuPercent = 99 };
        var workspace = Workspace([item], Sample(0, Owner), Sample(1, reused));
        var window = new HistoryWindow(workspace, openedRecording: true); window.Show();
        try
        {
            Select(window, item);
            var list = window.FindControl<ListBox>("MomentProcesses")!;
            var row = (HistoryMomentRow)list.SelectedItem!;
            Assert.That(row.Process!.Identity, Is.EqualTo(Owner.Identity)); Assert.That(row.Process.Identity, Is.Not.EqualTo(reused.Identity));
            Assert.That(new[] { row.Cpu, row.Memory, row.Io, row.Gpu, row.Network }, Is.All.EqualTo("—"));
            Assert.That(list.ItemsSource!.Cast<HistoryMomentRow>().Single(r => r.Process!.Identity == reused.Identity).Cpu, Is.EqualTo("99.0%"));
        }
        finally { window.Close(); }
    }

    [AvaloniaTest]
    public void UnverifiedNativeEventsAndWrongLifetimeDomainsDoNotSelectByNameOrPid()
    {
        var item = Event(1); var pidOnly = Event(2, lifetime: null); var native = Crash(3);
        var unix = Owner with { LifetimeDomain = ProcessLifetimeDomain.UnixMicroseconds };
        var workspace = Workspace([item, pidOnly, native], Sample(0, unix), Sample(1, unix), Sample(2, unix), Sample(3, unix));
        var window = new HistoryWindow(workspace, openedRecording: true); window.Show();
        try
        {
            foreach (var candidate in new[] { item, pidOnly, native })
            {
                Select(window, candidate);
                Assert.That(window.FindControl<TabControl>("DetailViews")!.SelectedIndex, Is.Zero);
                Assert.That(window.FindControl<ListBox>("MomentProcesses")!.SelectedItem, Is.Null);
                Assert.That(workspace.Selected!.Timestamp, Is.EqualTo(candidate.Timestamp));
            }
        }
        finally { window.Close(); }
    }

    [AvaloniaTest]
    public void CrashSelectionHighlightsEveryMemberAndMarkerClicksPreserveTheSelectedGroup()
    {
        var first = Crash(5); var second = Crash(10); var unrelated = Crash(12, "EXC_CRASH");
        var workspace = Workspace([first, second, unrelated], Enumerable.Range(0, 21).Select(i => Sample(i, Owner)).ToArray());
        var window = new HistoryWindow(workspace, openedRecording: true) { Width = 1100, Height = 850 }; window.Show();
        try
        {
            var list = window.FindControl<ListBox>("CrashList")!;
            list.SelectedItem = list.ItemsSource!.Cast<HistoryCrashRow>().Single(row => row.Events.Count == 2);
            var chart = window.FindControl<CpuChart>("Timeline")!;
            Assert.That(chart.HighlightedHistoryEvents, Is.EquivalentTo(new[] { first, second }));
            Assert.That(chart.IsHistoryEventHighlighted(unrelated), Is.False); Assert.That(chart.SelectedHistoryEvent, Is.EqualTo(second));
            Dispatcher.UIThread.RunJobs();
            var plot = ResourceCharts.Plot(chart.Panels.Single());
            var x = plot.Right - (ProcessRanking.Moment(workspace.Samples[^1]) - ProcessRanking.Moment(workspace.Samples[5])) / chart.RangeSeconds * plot.Width;
            var point = chart.TranslatePoint(new Point(x, plot.Y + 18), window)!.Value;
            window.MouseDown(point, MouseButton.Left); window.MouseUp(point, MouseButton.Left);
            Assert.That(chart.SelectedHistoryEvent, Is.EqualTo(first)); Assert.That(chart.HighlightedHistoryEvents.Count, Is.EqualTo(2));
            Assert.That(list.SelectedItem, Is.Not.Null);
            list.SelectedItem = null;
            Assert.That(chart.HighlightedHistoryEvents, Is.Empty); Assert.That(chart.SelectedHistoryEvent, Is.Null);
        }
        finally { window.Close(); }
    }

    [AvaloniaTest]
    public async Task OpeningAnotherRecordingClearsGroupMarkersAndProcessSelectionEvenWhenTheGroupNameMatches()
    {
        var first = Crash(5); var second = Crash(10); var linked = Event(3);
        var workspace = Workspace([first, second, linked], Enumerable.Range(0, 21).Select(i => Sample(i, Owner)).ToArray());
        var folder = Directory.CreateTempSubdirectory("event-navigation-");
        var window = new HistoryWindow(workspace, openedRecording: true); window.Show();
        try
        {
            Select(window, linked);
            Assert.That(window.FindControl<ListBox>("MomentProcesses")!.SelectedItem, Is.Not.Null);
            var crashes = window.FindControl<ListBox>("CrashList")!; crashes.SelectedItem = crashes.ItemsSource!.Cast<HistoryCrashRow>().Single();
            var file = Path.Combine(folder.FullName, "other.mmincident");
            Workspace([Crash(5)], Sample(0, Owner), Sample(5, Owner)).Snapshot().Save(file);
            await window.LoadSavedIncident(file);
            var chart = window.FindControl<CpuChart>("Timeline")!;
            Assert.That(chart.HighlightedHistoryEvents, Is.Empty); Assert.That(chart.SelectedHistoryEvent, Is.Null);
            Assert.That(window.FindControl<ListBox>("MomentProcesses")!.SelectedItem, Is.Null); Assert.That(crashes.SelectedItem, Is.Null);
        }
        finally { window.Close(); folder.Delete(true); }
    }

    [AvaloniaTest]
    public void SelectedGroupMarkersRenderInBothThemes()
    {
        var output = Environment.GetEnvironmentVariable("MACMON_RENDER_OUTPUT"); if (output is not null) Directory.CreateDirectory(output);
        try
        {
            foreach (var theme in new[] { "Light", "Dark" })
            {
                ((App)Application.Current!).ApplyAppearance(theme, "Classic");
                var workspace = Workspace([Crash(5), Crash(10), Crash(15, "EXC_CRASH")], Enumerable.Range(0, 21).Select(i => Sample(i, Owner)).ToArray());
                var window = new HistoryWindow(workspace, openedRecording: true) { Width = 1100, Height = 850 }; window.Show(); window.ConfigureEventsSidebar(false, .4);
                try
                {
                    var list = window.FindControl<ListBox>("CrashList")!; list.SelectedItem = list.ItemsSource!.Cast<HistoryCrashRow>().Single(row => row.Events.Count == 2);
                    Dispatcher.UIThread.RunJobs();
                    if (output is not null)
                    { using var bitmap = new RenderTargetBitmap(new PixelSize(1100, 850)); bitmap.Render(window); bitmap.Save(Path.Combine(output, $"history-crash-group-{theme}.png"), PngBitmapEncoderOptions.Default); }
                }
                finally { window.Close(); }
            }
        }
        finally { ((App)Application.Current!).ApplyAppearance("Dark", "Classic"); }
    }
}

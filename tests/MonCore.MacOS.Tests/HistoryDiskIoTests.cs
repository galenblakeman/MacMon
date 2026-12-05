using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.NUnit;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using MacMon;
using MonCore.Monitoring;
using NUnit.Framework;

namespace MonCore.MacOS.Tests;

public sealed class HistoryDiskIoTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 5, 12, 0, 0, TimeSpan.Zero);
    private static ProcessUsage Process(double? io, long lifetime = 100, string path = "/Applications/Worker/worker") =>
        new(42, lifetime, "Worker", 2) { IoBytesPerSecond = io, LifetimeDomain = ProcessLifetimeDomain.UnixMicroseconds, ImagePath = path };
    private static MonitorSample Sample(int second, double? io = 1000) => new(Start.AddSeconds(second), 10,
        [Process(io)], 0, MonotonicTimestamp: (second + 1L) * Stopwatch.Frequency)
        { IntervalSeconds = 1, Resources = new() { DiskName = "disk0 · SSD", DiskReadBytesPerSecond = 10000, DiskWriteBytesPerSecond = 20000,
            SecondaryDiskName = "disk1 · External", SecondaryDiskReadBytesPerSecond = 30000, SecondaryDiskWriteBytesPerSecond = 40000 } };
    private static IncidentWorkspace Workspace() => IncidentWorkspace.Capture(Enumerable.Range(0, 61).Select(i => Sample(i)).ToArray(), [], Sample(30));
    private static IncidentDiskTrace Trace() => new("C:", IncidentDiskTraceStatus.Shortened, Start.AddSeconds(10), Start.AddSeconds(18),
        5, 500, 1, 0, true, [new(42, 100, "Worker", 3, 100, 200)]);
    private static void DiskTab(HistoryWindow window) => window.FindControl<TabControl>("DetailViews")!.SelectedItem = window.FindControl<TabItem>("DiskIoTab");

    [Test]
    public void SampledDetailsPreserveUnknownValuesExcludeGapsAndReportPartialCoverage()
    {
        var samples = new[] { Sample(0, 100), Sample(1, 200), Sample(2, 0) with { CompactedProcesses = 2 },
            Sample(3, null) with { UnavailableProcesses = 1 }, Sample(4, 1000000) with { IsGap = true } };
        var snapshot = DiskIoInspection.Inspect(samples, 2, DiskIoRange.Entire);
        var row = snapshot.Processes.Single();
        Assert.That(row.Mean, Is.EqualTo(100)); Assert.That(row.Peak, Is.EqualTo(200));
        Assert.That(row.EstimatedBytes, Is.EqualTo(300)); Assert.That(row.Seconds, Is.EqualTo(3));
        Assert.That(row.Readings, Is.EqualTo(3)); Assert.That(row.Missing, Is.EqualTo(1));
        Assert.That(snapshot.Gaps, Is.EqualTo(1)); Assert.That(snapshot.Omitted, Is.EqualTo(3));
        Assert.That(snapshot.Devices[0].Read, Is.EqualTo(10000)); Assert.That(snapshot.Devices[1].Write, Is.EqualTo(40000));
        var unknown = DiskIoInspection.Inspect([Sample(0, null)], 0, DiskIoRange.Selected).Processes.Single();
        Assert.That(unknown.Mean, Is.Null); Assert.That(unknown.EstimatedBytes, Is.Null);
        var zero = DiskIoInspection.Inspect([Sample(0, 0)], 0, DiskIoRange.Selected).Processes.Single();
        Assert.That(zero.Mean, Is.Zero); Assert.That(zero.EstimatedBytes, Is.Zero);
    }

    [Test]
    public void WindowSelectionClipsEstimatedBytesAndDoesNotBridgeMissingIntervalsOrMixLifetimesAndPaths()
    {
        var samples = Enumerable.Range(0, 61).Select(i => Sample(i, 10)).ToArray();
        var around = DiskIoInspection.Inspect(samples, 30, DiskIoRange.AroundSelection);
        Assert.That(around.Observations, Is.EqualTo(31)); Assert.That(around.Processes.Single().EstimatedBytes, Is.EqualTo(300));
        Assert.That(DiskIoInspection.Inspect(samples, 30, DiskIoRange.Selected).Processes.Single().EstimatedBytes, Is.EqualTo(10));
        var invalid = DiskIoInspection.Inspect([Sample(0) with { IntervalSeconds = 20 }, Sample(10)], 1, DiskIoRange.Entire).Processes.Single();
        Assert.That(invalid.Mean, Is.EqualTo(1000)); Assert.That(invalid.EstimatedBytes, Is.Null);
        var identities = new[] { Sample(0) with { Processes = [Process(100, 100, "/A"), Process(100, 100, "/A")] },
            Sample(1) with { Processes = [Process(200, 100, "/B")] }, Sample(2) with { Processes = [Process(300, 200, "/A")] } };
        var separate = DiskIoInspection.Inspect(identities, 1, DiskIoRange.Entire);
        Assert.That(separate.TotalProcesses, Is.EqualTo(3)); Assert.That(separate.Processes.All(row => row.Readings == 1), Is.True);
    }

    [Test]
    public void RowsAreBoundedAndDevicesRemainIndependentAcrossNamesAndSlots()
    {
        var sample = Sample(0) with { Processes = Enumerable.Range(1, 150).Select(pid => Process(pid) with { ProcessId = pid }).ToArray() };
        var snapshot = DiskIoInspection.Inspect([sample], 0, DiskIoRange.Selected);
        Assert.That(snapshot.TotalProcesses, Is.EqualTo(150)); Assert.That(snapshot.Processes, Has.Count.EqualTo(128));
        Assert.That(snapshot.Processes[0].Process.ProcessId, Is.EqualTo(150));
        var changed = Sample(1) with { Resources = Sample(1).Resources with { DiskName = "different disk" } };
        Assert.That(DiskIoInspection.Inspect([Sample(0), changed], 1, DiskIoRange.Entire).Devices, Has.Count.EqualTo(3));
        Assert.That(DiskIoInspection.Inspect([], 0, DiskIoRange.Entire).Processes, Is.Empty);
    }

    [AvaloniaTest]
    public async Task DetailsAreLazyFollowSelectionAndReopenFromSavedOrTrimmedIncidents()
    {
        var folder = Directory.CreateTempSubdirectory("disk-io-history-"); var workspace = Workspace();
        var window = new HistoryWindow(workspace);
        window.Show(); Dispatcher.UIThread.RunJobs();
        try
        {
            Assert.That(window.FindControl<ListBox>("ProcessIoList")!.ItemsSource, Is.Null, "Hidden I/O details must not analyze retained process history");
            DiskTab(window); Dispatcher.UIThread.RunJobs();
            var row = window.FindControl<ListBox>("ProcessIoList")!.ItemsSource!.Cast<HistoryProcessIoRow>().Single();
            Assert.That(row.Estimated, Is.EqualTo("30.0 KB")); Assert.That(row.Mean, Is.EqualTo("1.0 KB/s"));
            Assert.That(window.FindControl<TextBlock>("DeviceIoSummary")!.Text, Does.Contain("disk0").And.Contain("10.0 KB/s").And.Contain("disk1"));
            window.FindControl<ComboBox>("DiskIoRangeChoice")!.SelectedIndex = 0;
            Assert.That(window.FindControl<ListBox>("ProcessIoList")!.ItemsSource!.Cast<HistoryProcessIoRow>().Single().Estimated, Is.EqualTo("1.0 KB"));
            var file = Path.Combine(folder.FullName, "saved.mmincident");
            IncidentSaveRange.Slice(workspace.Snapshot(), 30).Save(file);
            await window.LoadSavedIncident(file);
            Assert.That(window.FindControl<ListBox>("ProcessIoList")!.ItemsSource!.Cast<HistoryProcessIoRow>().Single().Mean, Is.EqualTo("1.0 KB/s"));
            var empty = IncidentWorkspace.Capture([], [], null);
            var cleared = new HistoryWindow(workspace, reload: () => new(empty, null, null)); cleared.Show(); DiskTab(cleared);
            try { await cleared.Reload(); Assert.That(cleared.FindControl<ListBox>("ProcessIoList")!.ItemsSource, Is.Empty); }
            finally { cleared.Close(); }
        }
        finally { window.Close(); folder.Delete(true); }
    }

    [AvaloniaTest]
    public async Task RecordedTracesDisplayRealCountsLossAndUnavailableStatusWithoutInventingZeroMeasurements()
    {
        var folder = Directory.CreateTempSubdirectory("recorded-disk-io-");
        var file = Path.Combine(folder.FullName, "trace.mmincident"); (Workspace().Snapshot() with { DiskTrace = Trace() }).Save(file);
        var window = new HistoryWindow(new IncidentWorkspace(IncidentRecording.Load(file)), openedRecording: true);
        window.Show(); DiskTab(window); Dispatcher.UIThread.RunJobs();
        try
        {
            Assert.That(window.FindControl<ComboBox>("DiskIoSourceChoice")!.SelectedIndex, Is.EqualTo(1));
            var row = window.FindControl<ListBox>("RecordedIoList")!.ItemsSource!.Cast<HistoryTraceIoRow>().Single();
            Assert.That(row.Read, Is.EqualTo("100.0 B")); Assert.That(row.Write, Is.EqualTo("200.0 B")); Assert.That(row.Operations, Is.EqualTo("3"));
            Assert.That(window.FindControl<TextBlock>("DiskIoSummary")!.Text, Does.Contain("3 attributed / 5 observed"));
            Assert.That(window.FindControl<TextBlock>("DiskIoCoverage")!.Text, Does.Contain("Partial trace coverage"));
            (Workspace().Snapshot() with { DiskTrace = IncidentDiskTrace.Missing("C:", IncidentDiskTraceStatus.RequiresAdministrator) }).Save(file);
            await window.LoadSavedIncident(file);
            Assert.That(window.FindControl<TextBlock>("DiskIoSummary")!.Text, Does.Contain("source system"));
            Assert.That(window.FindControl<TextBlock>("DiskIoCoverage")!.Text, Does.Contain("No per-operation"));
            Assert.That(window.FindControl<ListBox>("RecordedIoList")!.ItemsSource, Is.Empty);
            Workspace().Snapshot().Save(file); await window.LoadSavedIncident(file);
            Assert.That(window.FindControl<ComboBox>("DiskIoSourceChoice")!.IsVisible, Is.False);
            Assert.That(window.FindControl<Border>("RecordedIoDetails")!.IsVisible, Is.False);
        }
        finally { window.Close(); folder.Delete(true); }
    }

    [AvaloniaTest]
    public void SampledAndRecordedDiskDetailsRenderInEveryLanguage()
    {
        var output = Environment.GetEnvironmentVariable("MACMON_RENDER_OUTPUT"); if (output is not null) Directory.CreateDirectory(output);
        try
        {
            foreach (var language in LocalizationTests.SupportedLanguages)
            foreach (var theme in new[] { "Light", "Dark" })
            {
                UiText.Apply(language); ((App)Application.Current!).ApplyAppearance(theme, "Classic");
                var window = new HistoryWindow(new IncidentWorkspace(Workspace().Snapshot() with { DiskTrace = Trace() })) { Width = 1000, Height = 760 };
                window.Show(); DiskTab(window); Dispatcher.UIThread.RunJobs();
                try
                {
                    void Render(string kind)
                    {
                        Dispatcher.UIThread.RunJobs(); if (output is null) return;
                        using var bitmap = new RenderTargetBitmap(new PixelSize(1000, 760)); bitmap.Render(window);
                        bitmap.Save(Path.Combine(output, $"disk-io-{kind}-{language}-{theme}.png"), PngBitmapEncoderOptions.Default);
                    }
                    Render("recorded"); window.FindControl<ComboBox>("DiskIoSourceChoice")!.SelectedIndex = 0; Render("sampled");
                    Assert.That(window.FindControl<TextBlock>("DiskIoCoverage")!.Text, Is.EqualTo(UiText.Get("Sampled process I/O spans all devices. Device readings are independent; per-operation counts, file paths and per-disk process attribution were not recorded.")));
                }
                finally { window.Close(); }
            }
        }
        finally { UiText.Apply("en"); ((App)Application.Current!).ApplyAppearance("Dark", "Classic"); }
    }
}

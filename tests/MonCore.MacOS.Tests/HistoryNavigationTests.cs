using System.Diagnostics;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.NUnit;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using MacMon;
using MonCore.Monitoring;
using NUnit.Framework;

namespace MonCore.MacOS.Tests;

public sealed class HistoryNavigationTests
{
    private static readonly DateTimeOffset Minute = new(2026, 12, 5, 12, 0, 0, TimeSpan.Zero);
    private static MonitorSample Sample(int second = 30, double cpu = 80) => new(Minute.AddSeconds(second), cpu,
        [new(42, 100, "worker", 5) { LifetimeDomain = ProcessLifetimeDomain.UnixMicroseconds, ImagePath = "/Applications/Worker/worker", WorkingSetBytes = 1024 }],
        0, MonotonicTimestamp: (second + 1L) * Stopwatch.Frequency)
        { Resources = new() { UsedMemoryBytes = 1024, TotalMemoryBytes = 4096, NetworkId = "en0", SendBytesPerSecond = 123456,
            DiskName = "disk0", DiskReadBytesPerSecond = 987654 } };
    private static ResourceTrendValue Peak(MonitorSample sample, ResourceTrendMetric metric = ResourceTrendMetric.Cpu) =>
        new(600, 60, 5, HistoryTrendNavigation.Value(sample, metric)!.Value, "", ResourceTrendBreak.None)
        { PeakUtcTicks = sample.Timestamp.UtcTicks };
    private static ResourceTrendArchiveState State(MonitorSample sample, ResourceTrendMetric metric = ResourceTrendMetric.Cpu) =>
        new(3, Minute.AddMinutes(2), [new(Minute, new Dictionary<ResourceTrendMetric, ResourceTrendValue> { [metric] = Peak(sample, metric) })]);
    private static IncidentWorkspace Workspace(params MonitorSample[] samples) => IncidentWorkspace.Capture(samples, [], samples.LastOrDefault());
    private static TrendsView Trends(HistoryWindow window) => window.FindControl<TrendsView>("Trends")!;
    private static void Mode(HistoryWindow window, int index) => window.FindControl<TabControl>("HistoryMode")!.SelectedIndex = index;

    [AvaloniaTest]
    public void OpenedIncidentKeepsTriggerUnitsAndTargetWhenSelectingObservations()
    {
        UiText.Apply("en");
        foreach (var (metric, peak, target) in new[]
        {
            (CaptureMetric.ApplicationNetwork, "10.0 MB/s", "/Applications/Worker/worker"),
            (CaptureMetric.ApplicationMemory, "80.0 MiB", "/Applications/Worker/worker"),
            (CaptureMetric.ApplicationCpu, "80.0 % of one core", "/Applications/Worker/worker"),
            (CaptureMetric.Cpu, "80.0 %", "")
        })
        {
            var recording = Workspace(Sample(29), Sample()).Snapshot() with
            { Trigger = new(metric, 50, 5, 80, target, null, null) };
            var window = new HistoryWindow(new IncidentWorkspace(recording), openedRecording: true);
            window.Show();
            try
            {
                var coverage = window.FindControl<TextBlock>("Coverage")!;
                Assert.That(coverage.Text, Does.Contain("Peak: " + peak));
                Assert.That(coverage.Text, Does.Contain("Target: " + (target.Length == 0 ? "System" : target)));
                window.FindControl<Slider>("ObservationSlider")!.Value = 0;
                Assert.That(coverage.Text, Does.Contain("Peak: " + peak));
                Assert.That(window.FindControl<TextBlock>("Source")!.Text, Is.EqualTo("Saved incident · read only"));
            }
            finally { window.Close(); }
        }
    }

    [Test]
    public void PeakMatchingRequiresTimeValueAndSourceAndNeverFallsBackToANearbyReading()
    {
        var sample = Sample(); var peak = Peak(sample);
        var bucket = State(sample).Buckets[0];
        Assert.That(HistoryTrendNavigation.DetailedIndex([Sample(29, 80), sample, Sample(31, 80)], bucket, ResourceTrendMetric.Cpu), Is.EqualTo(1));
        Assert.That(HistoryTrendNavigation.DetailedIndex([Sample(29, 80), Sample(30, 79)], bucket, ResourceTrendMetric.Cpu), Is.EqualTo(-1));
        Assert.That(HistoryTrendNavigation.MatchesPeak(sample with { IsGap = true }, ResourceTrendMetric.Cpu, peak), Is.False);
        var disk = Peak(sample, ResourceTrendMetric.PrimaryDiskRead) with { DeviceId = "disk1" };
        Assert.That(HistoryTrendNavigation.MatchesPeak(sample, ResourceTrendMetric.PrimaryDiskRead, disk), Is.False);
        var legacy = bucket with { Values = new Dictionary<ResourceTrendMetric, ResourceTrendValue>
            { [ResourceTrendMetric.Cpu] = peak with { PeakUtcTicks = null } } };
        Assert.That(HistoryTrendNavigation.DetailedIndex([Sample(29), Sample(45)], legacy, ResourceTrendMetric.Cpu), Is.Zero);
        Assert.That(HistoryTrendNavigation.DetailedIndex([Sample(60)], legacy, ResourceTrendMetric.Cpu), Is.EqualTo(-1));
        var changed = bucket with { Values = new Dictionary<ResourceTrendMetric, ResourceTrendValue>
            { [ResourceTrendMetric.Cpu] = peak with { Break = ResourceTrendBreak.ResourceChanged } } };
        Assert.That(HistoryTrendNavigation.DetailedIndex([sample], changed, ResourceTrendMetric.Cpu), Is.EqualTo(-1));
    }

    [TestCase(ResourceTrendMetric.MemoryPercent, CaptureMetric.Memory)]
    [TestCase(ResourceTrendMetric.MemoryBytes, CaptureMetric.Memory)]
    [TestCase(ResourceTrendMetric.PrimaryDiskWrite, CaptureMetric.PrimaryDisk)]
    [TestCase(ResourceTrendMetric.SecondaryDiskRead, CaptureMetric.SecondaryDisk)]
    [TestCase(ResourceTrendMetric.Send, CaptureMetric.Network)]
    [TestCase(ResourceTrendMetric.CpuTemperature, CaptureMetric.CpuTemperature)]
    public void TrendMetricsMapToTheirDetailedResource(ResourceTrendMetric trend, CaptureMetric detail) =>
        Assert.That(HistoryTrendNavigation.DetailMetric(trend), Is.EqualTo(detail));

    [AvaloniaTest]
    public async Task SelectedTrendOpensRetainedPeakAndChartSupportsPointerAndKeyboardSelection()
    {
        var sample = Sample(); var state = State(sample);
        state = state with { Buckets = [state.Buckets[0], new(Minute.AddMinutes(1), new Dictionary<ResourceTrendMetric, ResourceTrendValue>())] };
        var workspace = Workspace(Sample(29, 70), sample, Sample(31, 20));
        var window = new HistoryWindow(workspace, trends: state);
        window.Show(); Mode(window, 1); Dispatcher.UIThread.RunJobs();
        try
        {
            var view = Trends(window); var chart = view.FindControl<TrendChart>("Plot")!;
            chart.Focus(); window.KeyPress(Key.Home, RawInputModifiers.None, PhysicalKey.None, null);
            Assert.That(chart.Selection!.StartUtc, Is.EqualTo(Minute));
            Assert.That(view.FindControl<Button>("OpenTrendDetail")!.IsEnabled, Is.True);
            window.KeyPress(Key.Right, RawInputModifiers.None, PhysicalKey.None, null);
            Assert.That(view.FindControl<Button>("OpenTrendDetail")!.IsEnabled, Is.False);
            window.KeyPress(Key.Left, RawInputModifiers.None, PhysicalKey.None, null);
            var point = chart.TranslatePoint(new Point(chart.Bounds.Width * (1 - 90d / 86400), chart.Bounds.Height / 2), window)!.Value;
            window.MouseDown(point, MouseButton.Left); window.MouseUp(point, MouseButton.Left);
            Assert.That(chart.Selection!.StartUtc, Is.EqualTo(Minute));
            var blank = chart.TranslatePoint(new Point(chart.Bounds.Width / 2, chart.Bounds.Height / 2), window)!.Value;
            window.MouseDown(blank, MouseButton.Left); window.MouseUp(blank, MouseButton.Left);
            Assert.That(chart.Selection, Is.Null, "Wide gaps must not select a distant minute");
            var near = new Point(point.X - 3, point.Y);
            window.MouseDown(near, MouseButton.Left); window.MouseUp(near, MouseButton.Left);
            Assert.That(chart.Selection!.StartUtc, Is.EqualTo(Minute), "Sparse minutes retain a usable pointer target");
            await window.OpenTrendDetail();
            Assert.That(workspace.Index, Is.EqualTo(1));
            Assert.That(window.FindControl<TabControl>("HistoryMode")!.SelectedIndex, Is.Zero);
            Assert.That(window.FindControl<TextBlock>("Source")!.Text, Is.EqualTo("Retained history"));
            Mode(window, 1); chart.Focus();
            window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.None, null);
            Assert.That(window.FindControl<TabControl>("HistoryMode")!.SelectedIndex, Is.Zero);
        }
        finally { window.Close(); }
    }

    [AvaloniaTest]
    public async Task ExpiredPeakOpensExactSavedObservationSkipsBadFilesAndReportsMissingPeak()
    {
        var folder = Directory.CreateTempSubdirectory("trend-incident-"); var sample = Sample();
        var file = IncidentLibrary.Save(Workspace(Sample(29, 70), sample, Sample(31, 20)), folder.FullName);
        File.WriteAllText(Path.Combine(folder.FullName, "broken.mmincident"), "broken");
        var window = new HistoryWindow(Workspace(), [folder.FullName], State(sample));
        window.Show(); Mode(window, 1);
        try
        {
            await window.OpenTrendDetail();
            Assert.That(window.FindControl<TabControl>("HistoryMode")!.SelectedIndex, Is.Zero);
            Assert.That(window.FindControl<Slider>("ObservationSlider")!.Value, Is.EqualTo(1));
            Assert.That(window.FindControl<TextBlock>("Source")!.Text, Does.Contain("read only"));
            File.Delete(file);
            Mode(window, 1); await window.OpenTrendDetail();
            Assert.That(window.FindControl<TabControl>("HistoryMode")!.SelectedIndex, Is.EqualTo(1));
            Assert.That(Trends(window).FindControl<TextBlock>("TrendDetailNotice")!.Text, Does.Contain("No saved incident"));
        }
        finally { window.Close(); folder.Delete(true); }
    }

    [Test]
    public void SavedPeakSearchUsesRawNetworkRatesAndSelectsTheMatchedObservation()
    {
        var sample = Sample(); var recording = Workspace(sample, Sample(31)).Snapshot();
        var match = HistoryTrendNavigation.FindIncident(["test"], ResourceTrendMetric.Send,
            Peak(sample, ResourceTrendMetric.Send) with { DeviceId = "en0" }, CancellationToken.None, _ => recording)!;
        Assert.That(match.Metric, Is.EqualTo(CaptureMetric.Network));
        Assert.That(match.SelectedIndex, Is.Zero);
        using var cancellation = new CancellationTokenSource(); cancellation.Cancel();
        Assert.Throws<OperationCanceledException>(() => HistoryTrendNavigation.FindIncident(["test"], ResourceTrendMetric.Cpu,
            Peak(sample), cancellation.Token, _ => throw new AssertionException("A cancelled search must not read a bundle.")));
    }

    [AvaloniaTest]
    public async Task ChangingTrendSelectionWhileReadingCannotOpenAnObsoleteResult()
    {
        var folder = Directory.CreateTempSubdirectory("trend-race-"); var sample = Sample();
        IncidentLibrary.Save(Workspace(sample), folder.FullName);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var release = new ManualResetEventSlim();
        var state = State(sample) with { Buckets = [State(sample).Buckets[0], new(Minute.AddMinutes(1),
            new Dictionary<ResourceTrendMetric, ResourceTrendValue> { [ResourceTrendMetric.Cpu] = Peak(Sample(90)) })] };
        var window = new HistoryWindow(Workspace(), [folder.FullName], state, loadIncident: _ =>
            { entered.TrySetResult(); if (!release.Wait(TimeSpan.FromSeconds(10))) throw new IOException("Test read timed out"); return Workspace(sample).Snapshot(); });
        window.Show(); Mode(window, 1);
        try
        {
            var chart = Trends(window).FindControl<TrendChart>("Plot")!; chart.Select(0);
            var read = window.OpenTrendDetail();
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            chart.Select(1); release.Set(); await read;
            Assert.That(window.FindControl<TabControl>("HistoryMode")!.SelectedIndex, Is.EqualTo(1));
            Assert.That(window.FindControl<TextBlock>("Source")!.Text, Is.EqualTo("Retained history"));
            Assert.That(Trends(window).FindControl<Button>("OpenTrendDetail")!.IsEnabled, Is.True);
        }
        finally { release.Set(); window.Close(); folder.Delete(true); }
    }

    [AvaloniaTest]
    public async Task PreviewFollowsLatestSelectionAndHandlesCorruptFilesWithoutReplacingHistory()
    {
        var folder = Directory.CreateTempSubdirectory("incident-preview-");
        var a = IncidentLibrary.Save(Workspace(Sample()), folder.FullName);
        var b = IncidentLibrary.Save(Workspace(Sample(90)), folder.FullName);
        var corrupt = Path.Combine(folder.FullName, "corrupt.mmincident"); File.WriteAllText(corrupt, "invalid");
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var release = new ManualResetEventSlim();
        var window = new HistoryWindow(Workspace(Sample()), [folder.FullName], loadIncident: path =>
        {
            if (path == a) { entered.TrySetResult(); if (!release.Wait(TimeSpan.FromSeconds(10))) throw new IOException("Test read timed out"); }
            return IncidentRecording.Load(path);
        });
        window.Show(); Mode(window, 2); await window.SavedLibraryTask;
        try
        {
            var list = window.FindControl<ListBox>("SavedIncidents")!;
            void Select(string path) => list.SelectedItem = list.ItemsSource!.Cast<SavedIncident>().Single(row => row.Path == path);
            Select(a); var firstRead = window.SavedPreviewTask;
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.That(window.FindControl<TextBlock>("SavedPreview")!.Text, Does.Contain("Loading"));
            Select(b); release.Set(); await window.SavedPreviewTask; await firstRead;
            Assert.That(window.FindControl<TextBlock>("SavedPreview")!.Text, Does.Contain(Sample(90).Timestamp.ToLocalTime().ToString("F")));
            Assert.That(window.FindControl<TextBlock>("Source")!.Text, Is.EqualTo("Retained history"));
            Select(corrupt); await window.SavedPreviewTask;
            Assert.That(window.FindControl<TextBlock>("SavedPreview")!.Text, Does.Contain("unavailable"));
            Assert.That(window.FindControl<Button>("OpenSaved")!.IsEnabled, Is.True);
            list.SelectedItem = null;
            Assert.That(window.FindControl<TextBlock>("SavedPreview")!.Text, Is.Empty);
        }
        finally { release.Set(); window.Close(); folder.Delete(true); }
    }

    [AvaloniaTest]
    public async Task ClosingHistoryDiscardsAnInFlightPreview()
    {
        var folder = Directory.CreateTempSubdirectory("preview-close-");
        var file = IncidentLibrary.Save(Workspace(Sample()), folder.FullName);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var release = new ManualResetEventSlim();
        var window = new HistoryWindow(Workspace(Sample()), [folder.FullName], loadIncident: path =>
        {
            entered.TrySetResult();
            if (!release.Wait(TimeSpan.FromSeconds(10))) throw new IOException("Test read timed out");
            return IncidentRecording.Load(path);
        });
        window.Show(); Mode(window, 2); await window.SavedLibraryTask;
        try
        {
            var list = window.FindControl<ListBox>("SavedIncidents")!;
            list.SelectedItem = list.ItemsSource!.Cast<SavedIncident>().Single(row => row.Path == file);
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            window.Close(); release.Set(); await window.SavedPreviewTask;
            Assert.That(window.FindControl<TextBlock>("SavedPreview")!.Text, Is.Empty);
        }
        finally { release.Set(); window.Close(); folder.Delete(true); }
    }

    [AvaloniaTest]
    [TestCase("Open")]
    [TestCase("Refresh")]
    [TestCase("Deselect")]
    [TestCase("Close")]
    public async Task ClearingSavedPreviewDoesNotSupplyAnEmptyNativeLiveAnnouncement(string action)
    {
        var folder = Directory.CreateTempSubdirectory("preview-accessibility-");
        var saved = Workspace(Sample(29), Sample(), Sample(31));
        saved.Select(1);
        var file = IncidentLibrary.Save(saved, folder.FullName);
        var window = new HistoryWindow(Workspace(Sample(90)), [folder.FullName]);
        window.Show(); Mode(window, 2); await window.SavedLibraryTask;
        try
        {
            var list = window.FindControl<ListBox>("SavedIncidents")!;
            var preview = window.FindControl<TextBlock>("SavedPreview")!;
            var peer = ControlAutomationPeer.CreatePeerForElement(preview)!;
            list.SelectedItem = list.ItemsSource!.Cast<SavedIncident>().Single(row => row.Path == file);
            await window.SavedPreviewTask;
            Assert.That(AutomationProperties.GetLiveSetting(preview), Is.EqualTo(AutomationLiveSetting.Polite));
            Assert.That(peer.GetName(), Does.Contain(Sample().Timestamp.ToLocalTime().ToString("F")),
                "Populated previews must remain available to assistive technology");

            // Observe the intermediate clear too: Refresh can immediately start a
            // replacement preview, but the empty announcement must never be queued.
            var clearedSettings = new List<AutomationLiveSetting>();
            preview.PropertyChanged += (_, e) =>
            {
                if (e.Property == TextBlock.TextProperty && string.IsNullOrEmpty(preview.Text))
                    clearedSettings.Add(peer.GetLiveSetting());
            };
            switch (action)
            {
                case "Open":
                    await window.LoadSavedIncident(file);
                    Assert.That(window.FindControl<TabControl>("HistoryMode")!.SelectedIndex, Is.Zero);
                    Assert.That(window.FindControl<Slider>("ObservationSlider")!.Value, Is.EqualTo(1));
                    Assert.That(window.FindControl<TextBlock>("Source")!.Text, Is.EqualTo("Saved incident · read only"));
                    break;
                case "Refresh":
                    await window.Reload(); await window.SavedPreviewTask;
                    break;
                case "Deselect": list.SelectedItem = null; break;
                case "Close": window.Close(); break;
            }
            Assert.That(clearedSettings, Is.Not.Empty);
            Assert.That(clearedSettings, Is.All.EqualTo(AutomationLiveSetting.Off),
                "An empty native name must not announce; the macOS bridge converts it to a nil NSDictionary value");
        }
        finally { window.Close(); folder.Delete(true); }
    }

    [AvaloniaTest]
    public async Task TrendSelectionAndIncidentPreviewRenderInEveryLanguage()
    {
        var folder = Directory.CreateTempSubdirectory("navigation-renders-");
        var sample = Sample();
        var recording = Workspace(sample).Snapshot() with { Trigger = new(CaptureMetric.ApplicationCpu, 50, 5, 80,
            "/Applications/Worker/worker", sample.Processes[0].Identity, "Worker") };
        var file = Path.Combine(folder.FullName, "example.mmincident"); recording.Save(file);
        var output = Environment.GetEnvironmentVariable("MACMON_RENDER_OUTPUT");
        if (output is not null) Directory.CreateDirectory(output);
        try
        {
            foreach (var language in LocalizationTests.SupportedLanguages)
            foreach (var theme in new[] { "Light", "Dark" })
            {
                UiText.Apply(language); ((App)Application.Current!).ApplyAppearance(theme, "Classic");
                var window = new HistoryWindow(Workspace(sample), [folder.FullName], State(sample)) { Width = 800, Height = 640 };
                window.Show(); Mode(window, 1); Dispatcher.UIThread.RunJobs();
                try
                {
                    Assert.That(Trends(window).FindControl<TextBlock>("TrendSelection")!.Text, Does.Contain("80.00"));
                    void Render(string name)
                    {
                        if (output is null) return;
                        Dispatcher.UIThread.RunJobs(); using var bitmap = new RenderTargetBitmap(new PixelSize(800, 640));
                        bitmap.Render(window); bitmap.Save(Path.Combine(output, $"{name}-{language}-{theme}.png"), PngBitmapEncoderOptions.Default);
                    }
                    Render("trend-selection"); Mode(window, 2); await window.SavedLibraryTask;
                    var list = window.FindControl<ListBox>("SavedIncidents")!;
                    list.SelectedItem = list.ItemsSource!.Cast<SavedIncident>().Single(row => row.Path == file);
                    await window.SavedPreviewTask;
                    Assert.That(window.FindControl<TextBlock>("SavedPreview")!.Text, Does.Contain("/Applications/Worker/worker"));
                    Render("saved-preview");
                }
                finally { window.Close(); }
            }
        }
        finally { UiText.Apply("en"); ((App)Application.Current!).ApplyAppearance("Dark", "Classic"); folder.Delete(true); }
    }
}

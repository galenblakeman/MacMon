using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.NUnit;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using MacMon;
using MonCore.Monitoring;
using NUnit.Framework;

namespace MonCore.MacOS.Tests;

public sealed class IncidentWorkspaceTests
{
    private static MonitorSample Sample(int second) => new(DateTimeOffset.UnixEpoch.AddSeconds(second),
        second is >= 15 and < 25 ? 90 : 10,
        [new(42, 100, "worker", second is >= 15 and < 25 ? 50 : 5)
            { LifetimeDomain = ProcessLifetimeDomain.UnixMicroseconds, ImagePath = "/Applications/Example.app/Contents/MacOS/worker", WorkingSetBytes = 1024 }],
        0, MonotonicTimestamp: (second + 1L) * Stopwatch.Frequency)
    { IntervalSeconds = 1, Resources = new() { TotalMemoryBytes = 4096, UsedMemoryBytes = 1024 } };

    [Test]
    public void FrozenInvestigationSurvivesLiveEvictionAndKeepsUnknownLifecycleUnknown()
    {
        var live = Enumerable.Range(0, 40).Select(Sample).ToList();
        var selected = live[20];
        var workspace = IncidentWorkspace.Capture(live, [], selected);
        live.Clear();
        Assert.That(workspace.Selected, Is.EqualTo(selected));
        var comparison = workspace.Compare()!;
        Assert.That(comparison.Before.Average, Is.EqualTo(10));
        Assert.That(comparison.During.Average, Is.EqualTo(90));
        Assert.That(comparison.After.Average, Is.EqualTo(10));
        Assert.That(workspace.Recording.Observations[0].Started, Is.Null);
        var compacted = selected with { CompactedProcesses = 1 };
        var partial = IncidentWorkspace.Capture([selected, compacted with
            { Timestamp = selected.Timestamp.AddSeconds(1), MonotonicTimestamp = selected.MonotonicTimestamp + Stopwatch.Frequency }], [], null);
        Assert.That(partial.Recording.Observations[1].Started, Is.Null);
    }

    [Test]
    public void SavedIncidentReopensAfterHistoryExpiresAndKeepsUnixLifetimeAndSelection()
    {
        var folder = Path.Combine(Path.GetTempPath(), "macmon-incidents-" + Guid.NewGuid().ToString("N"));
        try
        {
            var samples = Enumerable.Range(0, 40).Select(Sample).ToArray();
            var workspace = IncidentWorkspace.Capture(samples, [], samples[20]);
            var file = IncidentLibrary.Save(workspace, folder);
            workspace.Select(0);
            var saved = new IncidentWorkspace(IncidentRecording.Load(file));
            Assert.That(saved.Index, Is.EqualTo(20));
            Assert.That(saved.Selected!.Processes.Single().LifetimeDomain, Is.EqualTo(ProcessLifetimeDomain.UnixMicroseconds));
            Assert.That(saved.Compare()!.During.Average, Is.EqualTo(90));
            Assert.That(IncidentLibrary.List(folder).Single().Path, Is.EqualTo(file));
            File.WriteAllText(Path.Combine(folder, "unrelated.txt"), "ignored");
            Assert.That(IncidentLibrary.List(folder), Has.Count.EqualTo(1));
        }
        finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
    }

    [Test]
    public void IncidentSelectionClampsAndMalformedFileDoesNotReplaceExistingRecording()
    {
        var workspace = IncidentWorkspace.Capture([Sample(1)], [], null);
        workspace.Select(-100); Assert.That(workspace.Index, Is.Zero);
        workspace.Select(100); Assert.That(workspace.Index, Is.Zero);
        var file = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".mmincident");
        try
        {
            workspace.Snapshot().Save(file);
            var original = File.ReadAllBytes(file);
            Assert.Throws<InvalidDataException>(() => (workspace.Snapshot() with { SelectedIndex = 100 }).Save(file));
            Assert.That(File.ReadAllBytes(file), Is.EqualTo(original));
        }
        finally { File.Delete(file); }
    }

    [AvaloniaTest]
    public async Task ReopeningIncidentRestoresCopyAndSaveActionsAndFailedLoadKeepsTheInvestigation()
    {
        var file = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".mmincident");
        var samples = Enumerable.Range(0, 40).Select(Sample).ToArray();
        var workspace = IncidentWorkspace.Capture(samples, [], samples[20]);
        workspace.Snapshot().Save(file);
        var window = new HistoryWindow(workspace);
        window.Show(); Dispatcher.UIThread.RunJobs();
        try
        {
            await window.LoadSavedIncident(file);
            Assert.That(window.FindControl<Button>("CopyIncident")!.IsEnabled, Is.True);
            Assert.That(window.FindControl<Button>("SaveIncident")!.IsEnabled, Is.True);
            var before = window.FindControl<TextBlock>("ComparisonSummary")!.Text;
            File.WriteAllText(file, "invalid recording");
            await window.LoadSavedIncident(file);
            Assert.That(window.FindControl<TextBlock>("ComparisonSummary")!.Text, Is.EqualTo(before));
            Assert.That(window.FindControl<TextBlock>("OperationStatus")!.Text, Does.Contain("Could not open or save"));
            Assert.That(window.FindControl<Button>("CopyIncident")!.IsEnabled, Is.True);
        }
        finally { window.Close(); File.Delete(file); }
    }

    [AvaloniaTest]
    public async Task RefreshUpdatesHistoryAndTrendsPreservesSelectionAndClearsEvictedRows()
    {
        var original = Enumerable.Range(0, 40).Select(Sample).ToArray();
        var retained = original;
        var end = original[^1].Timestamp;
        ResourceTrendArchiveState Trend(double peak) => new(3, end,
            [new(end.AddMinutes(-1), new Dictionary<ResourceTrendMetric, ResourceTrendValue>
            { [ResourceTrendMetric.Cpu] = new(600, 60, 5, peak, "cpu", ResourceTrendBreak.None) })]);
        var trend = Trend(20);
        var fail = false;
        var window = new HistoryWindow(IncidentWorkspace.Capture(original, [], original[20]), reload: () =>
            fail ? throw new IOException("refresh failed") : new(IncidentWorkspace.Capture(retained, [], null), trend, null));
        window.Show(); Dispatcher.UIThread.RunJobs();
        try
        {
            var modes = window.FindControl<TabControl>("HistoryMode")!;
            var metric = window.FindControl<ComboBox>("MetricChoice")!;
            var slider = window.FindControl<Slider>("ObservationSlider")!;
            var rows = window.FindControl<ListBox>("MomentProcesses")!;
            Assert.That(((HistoryMomentRow)rows.ItemsSource!.Cast<object>().Single()).Network, Is.EqualTo("—"));
            metric.SelectedIndex = 1;
            retained = original.Append(Sample(40)).ToArray();
            trend = Trend(80);
            modes.SelectedIndex = 1;
            await window.Reload();
            Assert.That(modes.SelectedIndex, Is.EqualTo(1));
            Assert.That(slider.Maximum, Is.EqualTo(40));
            Assert.That(slider.Value, Is.EqualTo(20));
            Assert.That(metric.SelectedIndex, Is.EqualTo(1));
            Assert.That(window.FindControl<TrendsView>("Trends")!.FindControl<TextBox>("TrendDetails")!.Text, Does.Contain("80.00"));
            Assert.That(window.FindControl<Grid>("DetailedSurface")!.IsVisible, Is.False);
            modes.SelectedIndex = 0;
            fail = true;
            await window.Reload();
            Assert.That(slider.Value, Is.EqualTo(20));
            Assert.That(window.FindControl<TextBlock>("OperationStatus")!.Text, Does.Contain("refresh failed"));
            Assert.That(window.FindControl<Button>("RefreshHistory")!.IsEnabled, Is.True);
            fail = false;
            retained = [Sample(50)];
            await window.Reload();
            Assert.That(slider.Value, Is.Zero);
            Assert.That(((HistoryMomentRow)rows.ItemsSource!.Cast<object>().Single()).Cpu, Is.EqualTo("5.0%"));
            retained = [];
            await window.Reload();
            Assert.That(rows.ItemsSource, Is.Empty);
            Assert.That(window.FindControl<ListBox>("ProcessComparison")!.ItemsSource, Is.Empty);
            Assert.That(window.FindControl<TextBlock>("ComparisonSummary")!.Text, Is.Empty);
            Assert.That(window.FindControl<Button>("CopyIncident")!.IsEnabled, Is.False);
        }
        finally { window.Close(); }
    }

    [AvaloniaTest]
    public async Task SavedModeRefreshesLibraryWithoutReplacingHistoryAndOpenReturnsToDetails()
    {
        var folder = Directory.CreateTempSubdirectory("history-modes-");
        var samples = Enumerable.Range(0, 40).Select(Sample).ToArray();
        var reloads = 0;
        var window = new HistoryWindow(IncidentWorkspace.Capture(samples, [], samples[20]), [folder.FullName],
            reload: () => { reloads++; return new(IncidentWorkspace.Capture(samples, [], null), null, null); });
        window.Show(); Dispatcher.UIThread.RunJobs();
        try
        {
            var modes = window.FindControl<TabControl>("HistoryMode")!;
            modes.SelectedIndex = 2;
            var file = IncidentLibrary.Save(IncidentWorkspace.Capture(samples, [], samples[10]), folder.FullName);
            await window.Reload();
            Assert.That(reloads, Is.Zero);
            var list = window.FindControl<ListBox>("SavedIncidents")!;
            Assert.That(window.FindControl<TextBlock>("SavedStatus")!.Text, Does.Contain("newest first"));
            var saved = list.ItemsSource!.Cast<SavedIncident>().Single(row => row.Path == file);
            list.SelectedItem = saved;
            Assert.That(window.FindControl<Button>("OpenSaved")!.IsEnabled, Is.True);
            await window.LoadSavedIncident(saved.Path);
            Assert.That(modes.SelectedIndex, Is.Zero);
            Assert.That(window.FindControl<Slider>("ObservationSlider")!.Value, Is.EqualTo(10));
            Assert.That(window.FindControl<TextBlock>("Source")!.Text, Does.Contain("read only"));
            await window.Reload();
            Assert.That(reloads, Is.EqualTo(1));
            Assert.That(window.FindControl<Slider>("ObservationSlider")!.Value, Is.EqualTo(39));
            var comparison = window.FindControl<ListBox>("ProcessComparison")!.ItemsSource!.Cast<HistoryComparisonRow>().Single();
            Assert.That(comparison.Pid, Is.EqualTo(42));
            Assert.That(comparison.Path, Does.EndWith("/worker"));
        }
        finally { window.Close(); folder.Delete(true); }
    }

    [AvaloniaTest]
    public void HistoryWindowNavigatesTheFrozenTimelineAndRendersInEveryLanguage()
    {
        var output = Environment.GetEnvironmentVariable("MACMON_RENDER_OUTPUT");
        if (output is not null) Directory.CreateDirectory(output);
        var samples = Enumerable.Range(0, 40).Select(Sample).ToArray();
        try
        {
            foreach (var language in LocalizationTests.SupportedLanguages)
            foreach (var theme in new[] { "Light", "Dark" })
            {
                UiText.Apply(language);
                ((App)Application.Current!).ApplyAppearance(theme, "Classic");
                var workspace = IncidentWorkspace.Capture(samples, [], samples[20]);
                var window = new HistoryWindow(workspace) { Width = 800, Height = 640 };
                window.Show(); Dispatcher.UIThread.RunJobs();
                try
                {
                    window.FindControl<Button>("Next")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Assert.That(workspace.Index, Is.EqualTo(21));
                    window.FindControl<Button>("Previous")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Assert.That(workspace.Index, Is.EqualTo(20));
                    Assert.That(window.FindControl<TextBlock>("ComparisonSummary")!.Text, Does.Contain("90"));
                    Dispatcher.UIThread.RunJobs();
                    var comparisonTable = window.FindControl<ListBox>("ProcessComparison")!;
                    Assert.That(comparisonTable.Bounds.Height, Is.GreaterThanOrEqualTo(36), language);
                    Assert.That(comparisonTable.ContainerFromIndex(0), Is.Not.Null, language);
                    var processRow = comparisonTable.ItemsSource!.Cast<HistoryComparisonRow>().Single();
                    Assert.That(processRow.Name, Is.EqualTo("worker"));
                    Assert.That(processRow.Before, Does.StartWith("5.0%"));
                    Assert.That(processRow.During, Does.StartWith("50.0%"));
                    Assert.That(processRow.Change, Is.EqualTo("+45.0%"));
                    Assert.That(window.FindControl<Button>("SaveIncident")!.IsEnabled, Is.True);
                    if (output is not null)
                    {
                        using var bitmap = new RenderTargetBitmap(new PixelSize(800, 640));
                        bitmap.Render(window); bitmap.Save(Path.Combine(output, $"history-{language}-{theme}.png"), PngBitmapEncoderOptions.Default);
                        window.FindControl<TabControl>("DetailViews")!.SelectedIndex = 1;
                        Dispatcher.UIThread.RunJobs(); bitmap.Render(window);
                        bitmap.Save(Path.Combine(output, $"history-moment-{language}-{theme}.png"), PngBitmapEncoderOptions.Default);
                        foreach (var mode in new[] { 1, 2 })
                        {
                            window.FindControl<TabControl>("HistoryMode")!.SelectedIndex = mode;
                            Dispatcher.UIThread.RunJobs(); bitmap.Render(window);
                            bitmap.Save(Path.Combine(output, $"history-mode{mode}-{language}-{theme}.png"), PngBitmapEncoderOptions.Default);
                        }
                    }
                }
                finally { window.Close(); Dispatcher.UIThread.RunJobs(); }
            }
        }
        finally { UiText.Apply("en"); ((App)Application.Current!).ApplyAppearance("Dark", "Classic"); }
    }
}

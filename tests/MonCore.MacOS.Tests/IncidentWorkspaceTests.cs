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
                    Assert.That(window.FindControl<TextBox>("ProcessComparison")!.Bounds.Height, Is.GreaterThan(80));
                    Assert.That(window.FindControl<Button>("SaveIncident")!.IsEnabled, Is.True);
                    if (output is not null)
                    {
                        using var bitmap = new RenderTargetBitmap(new PixelSize(800, 640));
                        bitmap.Render(window); bitmap.Save(Path.Combine(output, $"history-{language}-{theme}.png"), PngBitmapEncoderOptions.Default);
                    }
                }
                finally { window.Close(); Dispatcher.UIThread.RunJobs(); }
            }
        }
        finally { UiText.Apply("en"); ((App)Application.Current!).ApplyAppearance("Dark", "Classic"); }
    }
}

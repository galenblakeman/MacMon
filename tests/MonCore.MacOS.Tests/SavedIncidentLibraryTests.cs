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

public sealed class SavedIncidentLibraryTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 5, 12, 0, 0, TimeSpan.Zero);
    private static IncidentWorkspace Workspace() => IncidentWorkspace.Capture([new(Start, 10, [], 0, MonotonicTimestamp: Stopwatch.Frequency)], [], null);
    private static void SavedMode(HistoryWindow window) => window.FindControl<TabControl>("HistoryMode")!.SelectedIndex = 2;
    private static TextBlock Status(HistoryWindow window) => window.FindControl<TextBlock>("SavedStatus")!;
    private static ListBox List(HistoryWindow window) => window.FindControl<ListBox>("SavedIncidents")!;
    private static TextBlock Preview(HistoryWindow window) => window.FindControl<TextBlock>("SavedPreview")!;

    [AvaloniaTest]
    public async Task ScansRunOffTheUiThreadAndSupersededResultsCannotReplaceTheLatestList()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var release = new ManualResetEventSlim(); var calls = 0; var onUi = true;
        var window = new HistoryWindow(Workspace(), listIncidents: (_, token) =>
        {
            onUi = Dispatcher.UIThread.CheckAccess();
            if (Interlocked.Increment(ref calls) == 1)
            { entered.TrySetResult(); if (!release.Wait(TimeSpan.FromSeconds(10))) throw new IOException("Test scan timed out"); return [new("/old.mmincident", Start)]; }
            return [new("/latest.mmincident", Start)];
        }); window.Show();
        try
        {
            Assert.That(calls, Is.Zero, "Detailed history should not enumerate the saved library");
            SavedMode(window); var obsolete = window.SavedLibraryTask;
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.That(onUi, Is.False); Assert.That(Status(window).Text, Is.EqualTo("Loading saved incidents…"));
            Assert.That(List(window).ItemsSource, Is.Null); Assert.That(window.FindControl<Button>("OpenSaved")!.IsEnabled, Is.False);
            Assert.That(window.FindControl<Button>("RefreshHistory")!.IsEnabled, Is.True);
            var latest = window.Reload();
            release.Set(); await obsolete; await latest;
            Assert.That(List(window).ItemsSource!.Cast<SavedIncident>().Single().Path, Is.EqualTo("/latest.mmincident"));
            Assert.That(Status(window).Text, Does.Contain("newest first"));
        }
        finally { release.Set(); window.Close(); }
    }

    [AvaloniaTest]
    public async Task LeavingSavedModeAndClosingDiscardInFlightResults()
    {
        foreach (var close in new[] { false, true })
        {
            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            using var release = new ManualResetEventSlim();
            var cancelled = false;
            var window = new HistoryWindow(Workspace(), listIncidents: (_, token) =>
            {
                entered.TrySetResult(); if (!release.Wait(TimeSpan.FromSeconds(10))) throw new IOException("Test scan timed out");
                cancelled = token.IsCancellationRequested; return [new("/stale.mmincident", Start)];
            }); window.Show(); SavedMode(window); var pending = window.SavedLibraryTask;
            try
            {
                await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
                if (close) window.Close(); else window.FindControl<TabControl>("HistoryMode")!.SelectedIndex = 0;
                release.Set(); await pending;
                Assert.That(cancelled, Is.True); Assert.That(List(window).ItemsSource, Is.Null); Assert.That(Preview(window).Text, Is.Null.Or.Empty);
            }
            finally { release.Set(); window.Close(); }
        }
    }

    [AvaloniaTest]
    public async Task RefreshPreservesSelectionAndPreviewButRespectsExplicitDeselectionAndRemovedFiles()
    {
        var row = new SavedIncident("/recording.mmincident", Start); var removed = false;
        var recording = Workspace().Snapshot() with { WindowsEvents = new([], [new("Application", IncidentEventCoverageStatus.TimedOut), new("System", IncidentEventCoverageStatus.Complete)], true) };
        var window = new HistoryWindow(Workspace(), loadIncident: _ => recording, listIncidents: (_, _) => removed ? [] : [row]); window.Show(); SavedMode(window);
        try
        {
            await window.SavedLibraryTask; List(window).SelectedItem = row; await window.SavedPreviewTask;
            Assert.That(Preview(window).Text, Does.Contain("Diagnostic reports: Timed out").And.Contain("Unified log: Available records read").And.Contain("Event collection limit reached."));
            await window.Reload(); await window.SavedPreviewTask;
            Assert.That(((SavedIncident)List(window).SelectedItem!).Path, Is.EqualTo(row.Path));
            Assert.That(Preview(window).Text, Does.Contain("Timed out"));
            List(window).SelectedItem = null; await window.Reload();
            Assert.That(List(window).SelectedItem, Is.Null); Assert.That(Preview(window).Text, Is.Null.Or.Empty);
            List(window).SelectedItem = row; await window.SavedPreviewTask; removed = true; await window.Reload();
            Assert.That(List(window).ItemsSource, Is.Empty); Assert.That(List(window).SelectedItem, Is.Null);
            Assert.That(Preview(window).Text, Is.Null.Or.Empty); Assert.That(window.FindControl<Button>("OpenSaved")!.IsEnabled, Is.False);
        }
        finally { window.Close(); }
    }

    [AvaloniaTest]
    public async Task UnavailableLibraryHasAnExplicitRecoverableState()
    {
        var fail = true;
        var window = new HistoryWindow(Workspace(), listIncidents: (_, _) => fail ? throw new UnauthorizedAccessException() : []); window.Show(); SavedMode(window);
        try
        {
            await window.SavedLibraryTask;
            Assert.That(Status(window).Text, Does.Contain("library unavailable")); Assert.That(List(window).ItemsSource, Is.Null);
            fail = false; await window.Reload(); Assert.That(Status(window).Text, Is.EqualTo("No saved incidents"));
            Assert.That(List(window).ItemsSource, Is.Empty);
        }
        finally { window.Close(); }
    }

    [Test]
    public void LibraryScansDeduplicateBoundAndSortAcrossFoldersAndHonorCancellation()
    {
        var first = Directory.CreateTempSubdirectory("incident-list-a-"); var second = Directory.CreateTempSubdirectory("incident-list-b-");
        try
        {
            for (var i = 0; i < 220; i++)
            { var path = Path.Combine(first.FullName, i + ".mmincident"); File.WriteAllText(path, ""); File.SetLastWriteTimeUtc(path, Start.UtcDateTime.AddSeconds(i)); }
            var newest = Path.Combine(second.FullName, "newest.mmincident"); File.WriteAllText(newest, ""); File.SetLastWriteTimeUtc(newest, Start.UtcDateTime.AddHours(1));
            var rows = IncidentLibrary.ListFolders([first.FullName, second.FullName, first.FullName], CancellationToken.None);
            Assert.That(rows, Has.Count.EqualTo(200)); Assert.That(rows[0].Path, Is.EqualTo(newest));
            Assert.That(rows.Select(row => row.Path).Distinct().Count(), Is.EqualTo(200));
            Assert.That(IncidentLibrary.List(Path.Combine(first.FullName, "missing")), Is.Empty);
            using var cancellation = new CancellationTokenSource(); cancellation.Cancel();
            Assert.Throws<OperationCanceledException>(() => IncidentLibrary.List(first.FullName, cancellation.Token));
        }
        finally { first.Delete(true); second.Delete(true); }
    }

    [Test]
    public void PreviewCoverageDistinguishesAllStatusesAndDoesNotInferAbsenceFromNoEvents()
    {
        foreach (var (status, text) in new[] { (IncidentEventCoverageStatus.Complete, "Available records read"), (IncidentEventCoverageStatus.Unknown, "Not collected"),
            (IncidentEventCoverageStatus.TimedOut, "Timed out"), (IncidentEventCoverageStatus.Unreadable, "Unavailable or incomplete") })
            Assert.That(HistoryWindow.SavedEventCoverage(new([], [new("Application", status), new("System", status)], false)), Does.Contain(text));
        Assert.That(HistoryWindow.SavedEventCoverage(new([], [], false)), Is.EqualTo("Not collected"));
    }

    [AvaloniaTest]
    public async Task PreviewCoverageRendersInEveryLanguageAndTheme()
    {
        var output = Environment.GetEnvironmentVariable("MACMON_RENDER_OUTPUT"); if (output is not null) Directory.CreateDirectory(output);
        try
        {
            foreach (var language in LocalizationTests.SupportedLanguages)
            foreach (var theme in new[] { "Light", "Dark" })
            {
                UiText.Apply(language); ((App)Application.Current!).ApplyAppearance(theme, "Classic");
                var row = new SavedIncident("/example.mmincident", Start);
                var recording = Workspace().Snapshot() with { WindowsEvents = new([], [new("Application", IncidentEventCoverageStatus.Unreadable), new("System", IncidentEventCoverageStatus.TimedOut)], true) };
                var window = new HistoryWindow(Workspace(), loadIncident: _ => recording, listIncidents: (_, _) => [row]) { Width = 800, Height = 640 }; window.Show(); SavedMode(window);
                try
                {
                    await window.SavedLibraryTask; List(window).SelectedItem = row; await window.SavedPreviewTask; Dispatcher.UIThread.RunJobs();
                    Assert.That(Preview(window).Text, Does.Contain(UiText.Get("Event collection limit reached.")));
                    if (output is not null)
                    { using var bitmap = new RenderTargetBitmap(new PixelSize(800, 640)); bitmap.Render(window); bitmap.Save(Path.Combine(output, $"library-preview-{language}-{theme}.png"), PngBitmapEncoderOptions.Default); }
                }
                finally { window.Close(); }
            }
        }
        finally { UiText.Apply("en"); ((App)Application.Current!).ApplyAppearance("Dark", "Classic"); }
    }
}

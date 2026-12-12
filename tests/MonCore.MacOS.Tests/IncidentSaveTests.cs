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

public sealed class IncidentSaveTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 5, 12, 0, 0, TimeSpan.Zero);
    private static MonitorSample Sample(int second, long? frequency = null) => new(Start.AddSeconds(second), 20,
        [new(42, 100, "worker", 5) { LifetimeDomain = ProcessLifetimeDomain.UnixMicroseconds, ImagePath = "/Applications/Worker/worker" }],
        0, IsGap: second == 390, MonotonicTimestamp: (second + 1L) * (frequency ?? Stopwatch.Frequency)) { IntervalSeconds = 1 };
    private static IncidentWorkspace Workspace()
    {
        var samples = Enumerable.Range(0, 801).Select(second => Sample(second)).ToArray();
        return IncidentWorkspace.Capture(samples, [], samples[400], CaptureMetric.Memory);
    }

    [TestCase(30, 61, 30)]
    [TestCase(60, 121, 60)]
    [TestCase(300, 601, 300)]
    [TestCase(0, 801, 400)]
    public void RangesPreserveTheSelectedObservationMetricGapsAndOriginalWorkspace(int seconds, int count, int selected)
    {
        var workspace = Workspace(); var original = workspace.Snapshot();
        var saved = IncidentSaveRange.Slice(original, seconds);
        Assert.That(saved.Observations, Has.Length.EqualTo(count));
        Assert.That(saved.SelectedIndex, Is.EqualTo(selected));
        Assert.That(saved.Observations[selected], Is.SameAs(original.Observations[400]));
        Assert.That(saved.Metric, Is.EqualTo(CaptureMetric.Memory));
        Assert.That(saved.Observations.Count(row => row.Sample.IsGap), Is.EqualTo(1));
        Assert.That(workspace.Index, Is.EqualTo(400));
        Assert.That(workspace.Samples, Has.Count.EqualTo(801));
        Assert.That(saved.Observations[0].Started, Is.SameAs(original.Observations[400 - selected].Started));
    }

    [Test]
    public void RangesUseTheRecordingsFrequencyDespiteWallClockChangesAndFallBackWhenMonotonicTimeIsAbsent()
    {
        var observations = Enumerable.Range(0, 81).Select(second => new IncidentObservation(
            Sample(second, 10) with { Timestamp = Start.AddSeconds(second < 40 ? second - 3600 : second) }, null, [], null, null)).ToArray();
        var recording = new IncidentRecording(IncidentRecording.CurrentVersion, 10, observations, CaptureMetric.Cpu, 40);
        var sliced = IncidentSaveRange.Slice(recording, 30);
        Assert.That(sliced.Observations, Has.Length.EqualTo(61));
        Assert.That(sliced.SelectedIndex, Is.EqualTo(30));
        recording = recording with { Observations = observations.Select((row, second) => row with
            { Sample = row.Sample with { Timestamp = Start.AddSeconds(second), MonotonicTimestamp = 0 } }).ToArray(), SelectedIndex = 5 };
        sliced = IncidentSaveRange.Slice(recording, 30);
        Assert.That(sliced.Observations, Has.Length.EqualTo(36));
        Assert.That(sliced.SelectedIndex, Is.EqualTo(5));
    }

    [Test]
    public void SlicingFiltersEventMessagesAndKeepsOnlyFullyCoveredTraceWindows()
    {
        var recording = Workspace().Snapshot();
        var events = new[] { 369, 370, 400, 430, 431 }.Select(second =>
            new IncidentEvent(Start.AddSeconds(second), "Application", 1, IncidentEventLevel.Information, "message")).ToArray();
        var trace = new IncidentDiskTrace("C:", IncidentDiskTraceStatus.Recorded, Start.AddSeconds(398), Start.AddSeconds(406), 0, 0, 0, 0, false, []);
        recording = recording with { WindowsEvents = new(events, [new("Application", IncidentEventCoverageStatus.Complete)], true), DiskTrace = trace,
            Trigger = new(CaptureMetric.Cpu, 10, 5, 20, "", null, null) };
        var sliced = IncidentSaveRange.Slice(recording, 30);
        Assert.That(sliced.WindowsEvents.Events.Select(row => row.Timestamp), Is.EqualTo(events.Skip(1).Take(3).Select(row => row.Timestamp)));
        Assert.That(sliced.WindowsEvents.Coverage, Is.SameAs(recording.WindowsEvents.Coverage));
        Assert.That(sliced.WindowsEvents.LimitReached, Is.True);
        Assert.That(sliced.DiskTrace, Is.SameAs(trace));
        Assert.That(sliced.Trigger, Is.SameAs(recording.Trigger));
        Assert.That(IncidentSaveRange.Slice(recording with { DiskTrace = trace with { StartUtc = Start.AddSeconds(365), EndUtc = Start.AddSeconds(373) } }, 30).DiskTrace, Is.Null);
        Assert.That(IncidentSaveRange.Slice(recording, 0), Is.SameAs(recording));
    }

    [AvaloniaTest]
    public async Task DialogValidatesNamesFoldersAndOverwriteDecisionsWithoutTouchingFiles()
    {
        var folder = Directory.CreateTempSubdirectory("incident-save-choice-");
        var dialog = new IncidentSaveDialog(Workspace().Snapshot(), folder.FullName);
        dialog.Show(); Dispatcher.UIThread.RunJobs();
        try
        {
            Assert.That(dialog.SecondsBeforeAndAfter, Is.EqualTo(30));
            Assert.That(dialog.FindControl<TextBlock>("RangeCoverage")!.Text, Does.Contain("61"));
            dialog.FindControl<ComboBox>("RangeChoice")!.SelectedIndex = 3;
            Assert.That(dialog.FindControl<TextBlock>("RangeCoverage")!.Text, Does.Contain("801"));
            var name = dialog.FindControl<TextBox>("FileNameBox")!;
            foreach (var invalid in new[] { "", " ", ".", "..", "../escape", "/absolute", "back\\slash", "bad:name", "trailing.", "line\nbreak" })
            {
                name.Text = invalid;
                Assert.That(await dialog.ValidateChoice(), Is.Null, invalid);
                Assert.That(dialog.FindControl<TextBlock>("ErrorText")!.Text, Is.EqualTo("Enter a valid file name."));
            }
            name.Text = "  my incident.MMINCIDENT  ";
            var choice = (await dialog.ValidateChoice())!;
            Assert.That(choice.Path, Is.EqualTo(Path.Combine(folder.FullName, "my incident.mmincident")));
            Assert.That(choice.SecondsBeforeAndAfter, Is.Zero);
            Assert.That(choice.Overwrite, Is.False);
            Assert.That(File.Exists(choice.Path), Is.False);
            File.WriteAllText(choice.Path, "keep me");
            var confirmations = 0;
            dialog.ConfirmReplace = path => { confirmations++; Assert.That(path, Is.EqualTo(choice.Path)); return Task.FromResult(false); };
            Assert.That(await dialog.ValidateChoice(), Is.Null);
            Assert.That(File.ReadAllText(choice.Path), Is.EqualTo("keep me"));
            dialog.ConfirmReplace = _ => Task.FromResult(true);
            Assert.That((await dialog.ValidateChoice())!.Overwrite, Is.True);
            Assert.That(confirmations, Is.EqualTo(1));
            dialog.PickFolder = _ => Task.FromResult<string?>(Path.Combine(folder.FullName, "missing"));
            await dialog.ChooseLocation();
            Assert.That(await dialog.ValidateChoice(), Is.Null);
            Assert.That(dialog.FindControl<TextBlock>("ErrorText")!.Text, Is.EqualTo("Choose an existing folder."));
            dialog.PickFolder = _ => Task.FromResult<string?>(null);
            await dialog.ChooseLocation();
            Assert.That(dialog.Folder, Does.EndWith("missing"));
            dialog.PickFolder = _ => Task.FromResult<string?>(folder.FullName);
            await dialog.ChooseLocation();
            Assert.That(dialog.FindControl<TextBlock>("ErrorText")!.IsVisible, Is.False);
        }
        finally { dialog.Close(); folder.Delete(true); }
    }

    [AvaloniaTest]
    public async Task HistorySavesTheFrozenSelectionAndDiscoversItsChosenFolderAndPreservesExistingFilesOnARace()
    {
        var folder = Directory.CreateTempSubdirectory("history-save-");
        var workspace = Workspace(); var window = new HistoryWindow(workspace);
        var path = Path.Combine(folder.FullName, "chosen.mmincident");
        window.Show();
        try
        {
            window.ShowIncidentSave = async dialog =>
            {
                try
                {
                    dialog.FindControl<TextBox>("FileNameBox")!.Text = "chosen";
                    dialog.FindControl<ComboBox>("RangeChoice")!.SelectedIndex = 1;
                    var choice = await dialog.ValidateChoice();
                    workspace.Select(500); // The result must still save the snapshot shown by the dialog.
                    return choice;
                }
                finally { dialog.Close(); }
            };
            await window.Save(folder.FullName);
            var saved = IncidentRecording.Load(path);
            if (!OperatingSystem.IsWindows())
                Assert.That(File.GetUnixFileMode(path), Is.EqualTo(UnixFileMode.UserRead | UnixFileMode.UserWrite));
            Assert.That(saved.Observations, Has.Length.EqualTo(121));
            Assert.That(saved.SelectedIndex, Is.EqualTo(60));
            Assert.That(saved.Observations[saved.SelectedIndex].Sample.Timestamp, Is.EqualTo(Start.AddSeconds(400)));
            Assert.That(saved.Metric, Is.EqualTo(CaptureMetric.Memory));
            Assert.That(workspace.Index, Is.EqualTo(500));
            Assert.That(window.FindControl<ListBox>("SavedIncidents")!.ItemsSource!.Cast<SavedIncident>().Any(row => row.Path == path), Is.True);
            window.ShowIncidentSave = dialog => { dialog.Close(); return Task.FromResult<IncidentSaveSelection?>(null); };
            var before = File.ReadAllBytes(path);
            await window.Save(folder.FullName);
            Assert.That(File.ReadAllBytes(path), Is.EqualTo(before));
            window.ShowIncidentSave = dialog => { dialog.Close(); return Task.FromResult<IncidentSaveSelection?>(new(path, 30, false)); };
            await window.Save(folder.FullName);
            Assert.That(File.ReadAllBytes(path), Is.EqualTo(before), "A file created after the existence check must not be overwritten");
            Assert.That(window.FindControl<TextBlock>("OperationStatus")!.Text, Does.Contain("Could not open or save"));
            Assert.That(window.FindControl<Button>("SaveIncident")!.IsEnabled, Is.True);
        }
        finally { window.Close(); folder.Delete(true); }
    }

    [AvaloniaTest]
    public async Task HistorySaveDialogButtonsReturnCancelOrWriteTheChosenRange()
    {
        var folder = Directory.CreateTempSubdirectory("save-modal-");
        var window = new HistoryWindow(Workspace());
        var ready = new TaskCompletionSource<IncidentSaveDialog>(TaskCreationOptions.RunContinuationsAsynchronously);
        window.ShowIncidentSave = dialog =>
        {
            ready.TrySetResult(dialog);
            return dialog.ShowDialog<IncidentSaveSelection?>(window);
        };
        window.Show();
        try
        {
            var save = window.Save(folder.FullName);
            var dialog = await ready.Task.WaitAsync(TimeSpan.FromSeconds(5));
            dialog.FindControl<Button>("CancelAction")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await save;
            Assert.That(Directory.EnumerateFiles(folder.FullName), Is.Empty);
            ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
            save = window.Save(folder.FullName);
            dialog = await ready.Task.WaitAsync(TimeSpan.FromSeconds(5));
            dialog.FindControl<TextBox>("FileNameBox")!.Text = "from dialog";
            dialog.FindControl<ComboBox>("RangeChoice")!.SelectedIndex = 2;
            dialog.FindControl<Button>("SaveAction")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await save;
            var recording = IncidentRecording.Load(Path.Combine(folder.FullName, "from dialog.mmincident"));
            Assert.That(recording.Observations, Has.Length.EqualTo(601));
            Assert.That(recording.SelectedIndex, Is.EqualTo(300));
            Assert.That(window.FindControl<Button>("SaveIncident")!.IsEnabled, Is.True);
        }
        finally { foreach (var child in window.OwnedWindows.ToArray()) child.Close(); window.Close(); folder.Delete(true); }
    }

    [AvaloniaTest]
    public async Task DialogCancelsAndRendersAllRangesAndValidationInEveryLanguage()
    {
        var folder = Directory.CreateTempSubdirectory("save-dialog-renders-");
        var output = Environment.GetEnvironmentVariable("MACMON_RENDER_OUTPUT");
        if (output is not null) Directory.CreateDirectory(output);
        try
        {
            foreach (var language in LocalizationTests.SupportedLanguages)
            foreach (var theme in new[] { "Light", "Dark" })
            {
                UiText.Apply(language); ((App)Application.Current!).ApplyAppearance(theme, "Classic");
                var dialog = new IncidentSaveDialog(Workspace().Snapshot(), folder.FullName);
                dialog.Show(); Dispatcher.UIThread.RunJobs();
                try
                {
                    for (var range = 0; range < 4; range++)
                    {
                        dialog.FindControl<ComboBox>("RangeChoice")!.SelectedIndex = range;
                        Assert.That(dialog.SecondsBeforeAndAfter, Is.EqualTo(new[] { 30, 60, 300, 0 }[range]));
                    }
                    dialog.FindControl<ComboBox>("RangeChoice")!.SelectedIndex = 0;
                    dialog.FindControl<TextBox>("FileNameBox")!.Text = "worker incident.mmincident";
                    Dispatcher.UIThread.RunJobs();
                    Assert.That(dialog.FindControl<Button>("SaveAction")!.Bounds.Width, Is.GreaterThan(30));
                    void Render(string suffix)
                    {
                        if (output is null) return;
                        Dispatcher.UIThread.RunJobs(); using var bitmap = new RenderTargetBitmap(new PixelSize((int)dialog.Width, (int)dialog.Bounds.Height));
                        bitmap.Render(dialog); bitmap.Save(Path.Combine(output, $"incident-save-{language}-{theme}{suffix}.png"), PngBitmapEncoderOptions.Default);
                    }
                    Render(""); dialog.FindControl<TextBox>("FileNameBox")!.Text = "../bad";
                    Assert.That(await dialog.ValidateChoice(), Is.Null);
                    Render("-error");
                    dialog.FindControl<Button>("CancelAction")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Assert.That(dialog.IsVisible, Is.False);
                    Assert.That(Directory.EnumerateFiles(folder.FullName), Is.Empty);
                }
                finally { dialog.Close(); }
            }
        }
        finally { UiText.Apply("en"); ((App)Application.Current!).ApplyAppearance("Dark", "Classic"); folder.Delete(true); }
    }
}

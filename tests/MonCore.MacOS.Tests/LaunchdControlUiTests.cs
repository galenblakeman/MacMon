using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.NUnit;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using MacMon;
using MonCore.MacOS;
using NUnit.Framework;
using MonCore.Monitoring;

namespace MonCore.MacOS.Tests;

public sealed class LaunchdControlUiTests
{
    [AvaloniaTest]
    public async Task OpenContextMenuDoesNotRetargetAfterStableRowRefresh()
    {
        var context = new LaunchdContext(Guid.NewGuid(), 501, "Aqua");
        var job = new LaunchdJob(new(context, "org.example.menu"), 42, 0,
            new(42, 100, ProcessLifetimeDomain.UnixMicroseconds));
        LaunchdSnapshot snapshot = new(DateTimeOffset.Now, context, [job]);
        var calls = 0;
        var view = new LaunchdView(_ => Task.FromResult(snapshot), (_, _, _) =>
        { calls++; return Task.FromResult(new LaunchdControlResult(LaunchdControlStatus.Requested)); });
        string? captureLabel = null;
        view.CaptureRuleRequested += label => captureLabel = label;
        var window = new Window { Content = view, Width = 900, Height = 500 };
        try
        {
            window.Show(); await view.Refresh(); Dispatcher.UIThread.RunJobs(); window.UpdateLayout();
            var list = view.FindControl<ListBox>("JobList")!;
            var row = ((IEnumerable<LaunchdRow>)list.ItemsSource!).Single();
            var border = view.GetVisualDescendants().OfType<Border>().First(b => b.DataContext == row && b.Classes.Contains("dataRow"));
            border.RaiseEvent(new Avalonia.Input.ContextRequestedEventArgs()); Dispatcher.UIThread.RunJobs();
            var stop = border.ContextMenu!.Items.OfType<MenuItem>().Single(item => item.Header?.ToString() == UiText.Get("Stop job"));
            Assert.That(stop.IsEnabled, Is.True);
            var addCapture = border.ContextMenu.Items.OfType<MenuItem>().Single(item => Equals(item.Header, UiText.Get("Add auto capture rule")));
            Assert.That(addCapture.IsEnabled, Is.True);
            addCapture.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Assert.That(captureLabel, Is.EqualTo(job.Id.Label));
            snapshot = snapshot with { Jobs = [job with { ObservedIdentity = new(42, 200, ProcessLifetimeDomain.UnixMicroseconds) }] };
            await view.Refresh();
            Assert.That(((IEnumerable<LaunchdRow>)list.ItemsSource!).Single(), Is.SameAs(row));
            stop.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent)); Dispatcher.UIThread.RunJobs();
            Assert.That(window.OwnedWindows, Is.Empty, "A menu captured for an old lifetime must not open confirmation for its replacement.");
            Assert.That(calls, Is.Zero);
        }
        finally
        {
            foreach (var dialog in window.OwnedWindows.ToArray()) dialog.Close(false);
            await view.Stop(); window.Close();
        }
    }

    [AvaloniaTest]
    public async Task JobPinsAndPinnedFilterUpdateRowsWithoutControllingTheJob()
    {
        var context = new LaunchdContext(Guid.NewGuid(), 501, "Aqua");
        var job = new LaunchdJob(new(context, "org.example.pin"), null, 0);
        var controls = 0;
        var view = new LaunchdView(_ => Task.FromResult(new LaunchdSnapshot(DateTimeOffset.Now, context, [job])),
            (_, _, _) => { controls++; return Task.FromResult(new LaunchdControlResult(LaunchdControlStatus.Requested)); });
        var window = new Window { Content = view, Width = 800, Height = 480 };
        try
        {
            window.Show(); await view.Refresh();
            view.PinnedOnly = true;
            var list = view.FindControl<ListBox>("JobList")!;
            Assert.That((IEnumerable<LaunchdRow>)list.ItemsSource!, Is.Empty);
            view.Pins = [SavedLaunchdPin.From(job.Id)];
            Assert.That(((IEnumerable<LaunchdRow>)list.ItemsSource!).Single().Pinned, Is.True);
            view.Pins = [];
            Assert.That((IEnumerable<LaunchdRow>)list.ItemsSource!, Is.Empty);
            Assert.That(controls, Is.Zero);
        }
        finally { await view.Stop(); window.Close(); }
    }

    [AvaloniaTest]
    public async Task ConfirmationPreservesTheCapturedTargetAndCancelSendsNothing()
    {
        var context = new LaunchdContext(Guid.NewGuid(), 501, "Aqua");
        var job = new LaunchdJob(new(context, "org.example.disposable"), 42, 0,
            new(42, 100, ProcessLifetimeDomain.UnixMicroseconds));
        LaunchdSnapshot snapshot = new(DateTimeOffset.Now, context, [job]);
        var calls = new List<LaunchdJob>();
        var view = new LaunchdView(_ => Task.FromResult(snapshot), (expected, _, _) =>
        { calls.Add(expected); return Task.FromResult(new LaunchdControlResult(LaunchdControlStatus.Changed)); });
        var window = new Window { Content = view, Width = 900, Height = 500 };
        try
        {
            window.Show(); await view.Refresh();
            var list = view.FindControl<ListBox>("JobList")!;
            list.SelectedItem = ((IEnumerable<LaunchdRow>)list.ItemsSource!).Single();
            var stop = view.FindControl<Button>("StopJob")!;
            Assert.That(stop.IsEnabled, Is.True);
            view.FindControl<TextBox>("JobSearch")!.Text = "no match";
            Assert.That(stop.IsEnabled, Is.True, "Filtering must not substitute or lose the selected target.");
            stop.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var confirmation = window.OwnedWindows.Single();
            Assert.That(calls, Is.Empty);
            confirmation.FindControl<Button>("CancelAction")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            Assert.That(calls, Is.Empty);
            stop.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            confirmation = window.OwnedWindows.Single();
            snapshot = snapshot with { Jobs = [job with { ObservedIdentity = new(42, 200, ProcessLifetimeDomain.UnixMicroseconds) }] };
            await view.Refresh();
            confirmation.FindControl<Button>("ConfirmAction")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            Assert.That(calls.Single(), Is.EqualTo(job), "Confirmation must retain the captured job, not a replacement lifetime.");
            foreach (var dialog in window.OwnedWindows.ToArray()) dialog.Close(false);
            Dispatcher.UIThread.RunJobs();
            view.SetInspection(new(DateTimeOffset.Now, 0, [], 0), true);
            foreach (var name in new[] { "StartJob", "StopJob", "RestartJob" })
                Assert.That(view.FindControl<Button>(name)!.IsEnabled, Is.False, "Captured jobs cannot be controlled.");
        }
        finally { await view.Stop(); window.Close(); }
    }

    [AvaloniaTest]
    public async Task JobControlsRenderWithinTheNarrowActionBarInBothLanguages()
    {
        var context = new LaunchdContext(Guid.NewGuid(), 501, "Aqua");
        var job = new LaunchdJob(new(context, "org.example.disposable"), null, 0);
        foreach (var language in LocalizationTests.SupportedLanguages)
        {
            UiText.Apply(language);
            var view = new LaunchdView(_ => Task.FromResult(new LaunchdSnapshot(DateTimeOffset.Now, context, [job])),
                (_, _, _) => Task.FromResult(new LaunchdControlResult(LaunchdControlStatus.Requested)));
            var window = new Window { Content = view, Width = 740, Height = 480 };
            try
            {
                window.Show(); await view.Refresh();
                var list = view.FindControl<ListBox>("JobList")!;
                list.SelectedItem = ((IEnumerable<LaunchdRow>)list.ItemsSource!).Single();
                Dispatcher.UIThread.RunJobs();
                Assert.That(view.FindControl<Button>("StartJob")!.IsEnabled, Is.True);
                Assert.That(view.FindControl<Button>("StopJob")!.IsEnabled, Is.False);
                foreach (var name in new[] { "StartJob", "StopJob", "RestartJob" })
                {
                    var button = view.FindControl<Button>(name)!;
                    var bottomRight = button.TranslatePoint(new(button.Bounds.Width, button.Bounds.Height), window)!.Value;
                    Assert.That(button.Bounds.Width, Is.GreaterThan(20));
                    Assert.That(bottomRight.X, Is.LessThanOrEqualTo(740));
                    Assert.That(bottomRight.Y, Is.LessThanOrEqualTo(480));
                }
                var output = Environment.GetEnvironmentVariable("MACMON_RENDER_OUTPUT");
                if (output is not null)
                {
                    Directory.CreateDirectory(output);
                    using var frame = window.CaptureRenderedFrame();
                    frame!.Save(Path.Combine(output, "job-controls-" + language + ".png"), PngBitmapEncoderOptions.Default);
                }
            }
            finally { await view.Stop(); window.Close(); UiText.Apply("en"); }
        }
    }
}

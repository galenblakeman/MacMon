using System.Diagnostics;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.NUnit;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Threading;
using MacMon;
using MonCore.Monitoring;
using NUnit.Framework;

namespace MonCore.MacOS.Tests;

public sealed class HistoryShortcutTests
{
    private static IncidentWorkspace Workspace(int second = 1) => IncidentWorkspace.Capture(
        Enumerable.Range(second, 3).Select(value => new MonitorSample(DateTimeOffset.UnixEpoch.AddSeconds(value), 20,
            [], 0, MonotonicTimestamp: (value + 1L) * Stopwatch.Frequency)).ToArray(), [], null);
    private static void Press(Window window, Key key, RawInputModifiers modifiers = RawInputModifiers.Meta) =>
        window.KeyPress(key, modifiers, PhysicalKey.None, null);
    private static NativeMenuItem[] MenuItems(HistoryWindow window) =>
        NativeMenu.GetMenu(window)!.Items.OfType<NativeMenuItem>().Single().Menu!.Items.OfType<NativeMenuItem>().ToArray();
    private static void Click(NativeMenuItem item) => ((INativeMenuItemExporterEventsImplBridge)item).RaiseClicked();

    [AvaloniaTest]
    public async Task CommandSaveAndOpenUseExistingFlowsFromEveryHistoryMode()
    {
        var folder = Directory.CreateTempSubdirectory("history-keys-");
        var file = IncidentLibrary.Save(Workspace(70), folder.FullName);
        var window = new HistoryWindow(Workspace()) { SaveFolder = folder.FullName };
        var saves = 0; var opens = 0;
        window.ShowIncidentSave = dialog => { saves++; dialog.Close(); return Task.FromResult<IncidentSaveSelection?>(null); };
        window.PickIncidentToOpen = () => { opens++; return Task.FromResult<string?>(file); };
        window.Show(); Dispatcher.UIThread.RunJobs();
        try
        {
            for (var mode = 0; mode < 3; mode++)
            {
                window.FindControl<TabControl>("HistoryMode")!.SelectedIndex = mode;
                if (mode == 0)
                {
                    window.FindControl<TabControl>("DetailViews")!.SelectedIndex = 2;
                    Dispatcher.UIThread.RunJobs(); window.FindControl<TextBox>("TrafficDetails")!.Focus();
                }
                else if (mode == 1) window.FindControl<TrendsView>("Trends")!.FindControl<TrendChart>("Plot")!.Focus();
                else window.FindControl<Button>("RefreshHistory")!.Focus();
                Press(window, Key.S); await window.ShortcutTask.WaitAsync(TimeSpan.FromSeconds(5));
                Assert.That(saves, Is.EqualTo(mode + 1));
                Assert.That(window.FindControl<TabControl>("HistoryMode")!.SelectedIndex, Is.EqualTo(mode));
                Press(window, Key.O); await window.ShortcutTask.WaitAsync(TimeSpan.FromSeconds(5));
                Assert.That(opens, Is.EqualTo(mode + 1));
                Assert.That(window.FindControl<TabControl>("HistoryMode")!.SelectedIndex, Is.Zero);
                Assert.That(window.FindControl<TextBlock>("Source")!.Text, Does.Contain("read only"));
                Assert.That(window.FindControl<Slider>("ObservationSlider")!.Value, Is.EqualTo(2));
            }
            var items = MenuItems(window);
            Assert.That(items[0].Gesture, Is.EqualTo(KeyGesture.Parse("Meta+S")));
            Assert.That(items[1].Gesture, Is.EqualTo(KeyGesture.Parse("Meta+O")));
            Click(items[0]); await window.ShortcutTask;
            Click(items[1]); await window.ShortcutTask;
            Assert.That(saves, Is.EqualTo(4)); Assert.That(opens, Is.EqualTo(4));
            Assert.That(AutomationProperties.GetAcceleratorKey(window.FindControl<Button>("SaveIncident")!), Is.EqualTo("⌘S"));
            Assert.That(AutomationProperties.GetAcceleratorKey(window.FindControl<Button>("OpenIncident")!), Is.EqualTo("⌘O"));
        }
        finally { window.Close(); folder.Delete(true); }
    }

    [AvaloniaTest]
    public async Task BusyShortcutsCannotOpenAnotherPickerOrSaveAndRestoreAfterCancelOrError()
    {
        var folder = Directory.CreateTempSubdirectory("busy-history-keys-");
        var window = new HistoryWindow(Workspace()) { SaveFolder = folder.FullName };
        var picker = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var opens = 0; var saves = 0;
        window.PickIncidentToOpen = () => { opens++; return picker.Task; };
        window.ShowIncidentSave = dialog => { saves++; dialog.Close(); return Task.FromResult<IncidentSaveSelection?>(null); };
        window.Show(); Dispatcher.UIThread.RunJobs(); window.FindControl<Slider>("ObservationSlider")!.Focus();
        try
        {
            Press(window, Key.O); var pending = window.ShortcutTask;
            Assert.That(window.FindControl<Button>("SaveIncident")!.IsEnabled, Is.False);
            var items = MenuItems(window);
            Assert.That(items.Take(2).All(item => !item.IsEnabled), Is.True);
            Press(window, Key.O); Press(window, Key.S); Click(items[0]); Click(items[1]);
            Assert.That(opens, Is.EqualTo(1)); Assert.That(saves, Is.Zero);
            picker.SetResult(null); await pending;
            Assert.That(items.Take(2).All(item => item.IsEnabled), Is.True);
            window.PickIncidentToOpen = () => Task.FromResult<string?>(Path.Combine(folder.FullName, "missing.mmincident"));
            Press(window, Key.O); await window.ShortcutTask;
            Assert.That(window.FindControl<TextBlock>("OperationStatus")!.Text, Does.Contain("Could not open or save"));
            Assert.That(items.Take(2).All(item => item.IsEnabled), Is.True);
            Press(window, Key.S); await window.ShortcutTask;
            Assert.That(saves, Is.EqualTo(1));
        }
        finally { picker.TrySetResult(null); window.Close(); folder.Delete(true); }
    }

    [AvaloniaTest]
    public async Task EmptyHistoryDoesNotSaveAndOnlyUnmodifiedCommandGesturesOpenOrSave()
    {
        var folder = Path.Combine(Path.GetTempPath(), "empty-key-save-" + Guid.NewGuid().ToString("N"));
        var window = new HistoryWindow() { SaveFolder = folder };
        var saves = 0; var opens = 0;
        window.ShowIncidentSave = dialog => { saves++; dialog.Close(); return Task.FromResult<IncidentSaveSelection?>(null); };
        window.PickIncidentToOpen = () => { opens++; return Task.FromResult<string?>(null); };
        window.Show(); Dispatcher.UIThread.RunJobs(); window.FindControl<ComboBox>("MetricChoice")!.Focus();
        try
        {
            foreach (var modifier in new[] { RawInputModifiers.Control, RawInputModifiers.Meta | RawInputModifiers.Shift, RawInputModifiers.Meta | RawInputModifiers.Alt })
            { Press(window, Key.S, modifier); Press(window, Key.O, modifier); }
            Assert.That(opens, Is.Zero); Assert.That(saves, Is.Zero);
            Press(window, Key.S); await window.ShortcutTask;
            Assert.That(saves, Is.Zero); Assert.That(Directory.Exists(folder), Is.False);
            Assert.That(MenuItems(window)[0].IsEnabled, Is.False);
            Press(window, Key.O); await window.ShortcutTask;
            Assert.That(opens, Is.EqualTo(1));
        }
        finally { window.Close(); if (Directory.Exists(folder)) Directory.Delete(folder, true); }
    }

    [AvaloniaTest]
    public void EscapeClosesHistoryBeforeItsFocusedChartOrTextEditorConsumesIt()
    {
        foreach (var target in new[] { "Timeline", "TrafficDetails", "Plot", "SavedIncidents" })
        {
            var workspace = Workspace(); workspace.Select(0);
            var window = new HistoryWindow(workspace);
            window.Show();
            try
            {
                Control control;
                if (target == "Plot")
                {
                    window.FindControl<TabControl>("HistoryMode")!.SelectedIndex = 1;
                    control = window.FindControl<TrendsView>("Trends")!.FindControl<TrendChart>("Plot")!;
                }
                else
                {
                    if (target == "SavedIncidents") window.FindControl<TabControl>("HistoryMode")!.SelectedIndex = 2;
                    if (target == "TrafficDetails") window.FindControl<TabControl>("DetailViews")!.SelectedIndex = 2;
                    control = window.FindControl<Control>(target == "SavedIncidents" ? "RefreshHistory" : target)!;
                }
                Dispatcher.UIThread.RunJobs(); Assert.That(control.Focus(), Is.True, target);
                Press(window, Key.Escape, RawInputModifiers.None);
                Assert.That(window.IsVisible, Is.False, target);
                Assert.That(workspace.Index, Is.Zero, "Escape must not return the timeline to its latest sample first");
            }
            finally { window.Close(); }
        }
    }

    [AvaloniaTest]
    public async Task EscapeCancelsTheSaveChildWithoutClosingHistoryAndModalMenusCannotReenter()
    {
        var folder = Directory.CreateTempSubdirectory("nested-history-keys-");
        var window = new HistoryWindow(Workspace()) { SaveFolder = folder.FullName };
        var ready = new TaskCompletionSource<IncidentSaveDialog>(TaskCreationOptions.RunContinuationsAsynchronously);
        var opens = 0; var saves = 0;
        window.PickIncidentToOpen = () => { opens++; return Task.FromResult<string?>(null); };
        window.ShowIncidentSave = dialog => { saves++; ready.TrySetResult(dialog); return dialog.ShowDialog<IncidentSaveSelection?>(window); };
        window.Show(); Dispatcher.UIThread.RunJobs(); window.FindControl<ComboBox>("MetricChoice")!.Focus();
        try
        {
            Press(window, Key.S); var pending = window.ShortcutTask;
            var dialog = await ready.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Click(MenuItems(window)[0]); Click(MenuItems(window)[1]); Click(MenuItems(window)[2]);
            Assert.That(opens, Is.Zero); Assert.That(saves, Is.EqualTo(1)); Assert.That(window.IsVisible, Is.True);
            dialog.FindControl<TextBox>("FileNameBox")!.Focus();
            Press(dialog, Key.Escape, RawInputModifiers.None); await pending.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.That(dialog.IsVisible, Is.False); Assert.That(window.IsVisible, Is.True);
            Assert.That(Directory.EnumerateFiles(folder.FullName), Is.Empty);
            window.FindControl<ComboBox>("MetricChoice")!.Focus(); Press(window, Key.Escape, RawInputModifiers.None);
            Assert.That(window.IsVisible, Is.False);
        }
        finally { foreach (var child in window.OwnedWindows.ToArray()) child.Close(); window.Close(); folder.Delete(true); }
    }

    [AvaloniaTest]
    public async Task EscapeDuringAnOpenDiscardsTheLaterPickerResult()
    {
        var picker = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var loads = 0;
        var window = new HistoryWindow(Workspace(), loadIncident: _ => { loads++; return Workspace().Snapshot(); });
        window.PickIncidentToOpen = () => picker.Task;
        window.Show(); Dispatcher.UIThread.RunJobs(); window.FindControl<ComboBox>("MetricChoice")!.Focus();
        try
        {
            Press(window, Key.O); var pending = window.ShortcutTask;
            Press(window, Key.Escape, RawInputModifiers.None);
            Assert.That(window.IsVisible, Is.False);
            picker.SetResult("unused.mmincident"); await pending;
            Assert.That(loads, Is.Zero);
        }
        finally { picker.TrySetResult(null); window.Close(); }
    }
}

using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.NUnit;
using Avalonia.Interactivity;
using MacMon;
using NUnit.Framework;

namespace MonCore.MacOS.Tests;

public sealed class DesktopIntegrationTests
{
    private static readonly DisplayArea Primary = new(new(0, 25, 1920, 1055), 1, true);

    [Test]
    public void PlacementRecoversDisconnectedAndNegativeMixedScaleDisplays()
    {
        var secondary = new DisplayArea(new(-2560, 0, 2560, 2160), 2, false);
        var original = WindowPlacement.Recover(new(-2400, 100), new(1000, 900), [Primary, secondary], false)!;
        Assert.That(original.Position, Is.EqualTo(new PixelPoint(-2400, 100)));
        Assert.That(original.ClientSize, Is.EqualTo(new Size(1000, 900)));
        var recovered = WindowPlacement.Recover(new(-2400, 100), new(1000, 900), [Primary], false)!;
        Assert.That(recovered.Position.X, Is.InRange(0, 920));
        Assert.That(recovered.Position.Y, Is.InRange(25, 150));
        var scaled = WindowPlacement.Recover(new(-2300, 2000), new(2400, 1800), [Primary, secondary], false)!;
        Assert.That(scaled.ClientSize.Width, Is.EqualTo(1240));
        Assert.That(scaled.ClientSize.Height, Is.EqualTo(1020));
        Assert.That(scaled.Position.X + scaled.ClientSize.Width * 2, Is.LessThanOrEqualTo(secondary.WorkArea.Right));
        Assert.That(scaled.Position.Y + (scaled.ClientSize.Height + 30) * 2, Is.LessThanOrEqualTo(secondary.WorkArea.Bottom));
    }

    [Test]
    public void PlacementRejectsInvalidDisplaysAndKeepsSmallScreenTitleBarReachable()
    {
        Assert.That(WindowPlacement.Recover(null, new(1000, 900), [], false), Is.Null);
        Assert.That(WindowPlacement.Recover(null, new(1000, 900), [new(new(0, 0, 1, 1), double.NaN, true)], false), Is.Null);
        var small = new DisplayArea(new(0, 40, 640, 440), 2, true);
        var recovered = WindowPlacement.Recover(new(50000, 50000), new(1200, 900), [small], false)!;
        Assert.That(recovered.Position, Is.EqualTo(new PixelPoint(0, 40)));
        var compact = WindowPlacement.Recover(new(50000, 50000), new(900, 900), [Primary], true)!;
        Assert.That(compact.ClientSize.Height, Is.EqualTo(WindowViewState.CompactHeight));
        Assert.That(compact.Position.Y + (compact.ClientSize.Height + 30), Is.LessThanOrEqualTo(Primary.WorkArea.Bottom));
    }

    [Test]
    public void FullAndCompactPositionsRemainSeparateAndInvalidAnchorsNormalizeAway()
    {
        var state = new WindowViewState(new MacPreferences());
        state.ObservePosition(new(100, 200), true); state.SetMode(true);
        state.ObservePosition(new(-1200, 50), true); state.ObservePosition(new(9999, 9999), false);
        var restored = new WindowViewState(state.ApplyTo(new MacPreferences()));
        Assert.That(restored.CurrentPosition, Is.EqualTo(new SavedWindowPosition(-1200, 50)));
        restored.SetMode(false); Assert.That(restored.CurrentPosition, Is.EqualTo(new SavedWindowPosition(100, 200)));
        Assert.That(new MacPreferences { FullPosition = new(int.MaxValue, int.MinValue) }.Normalized(null).FullPosition, Is.Null);
    }

    [Test]
    public void NativeCloseHidesOnlyWithExplicitPreferenceAndAvailableMenu()
    {
        Assert.That(DesktopMenu.HideInsteadOfClose(true, true, true, false, WindowCloseReason.WindowClosing, false), Is.True);
        Assert.That(DesktopMenu.HideInsteadOfClose(false, true, true, false, WindowCloseReason.WindowClosing, false), Is.False);
        Assert.That(DesktopMenu.HideInsteadOfClose(true, false, true, false, WindowCloseReason.WindowClosing, false), Is.False);
        Assert.That(DesktopMenu.HideInsteadOfClose(true, true, false, false, WindowCloseReason.WindowClosing, false), Is.False);
        Assert.That(DesktopMenu.HideInsteadOfClose(true, true, true, true, WindowCloseReason.WindowClosing, false), Is.False);
        foreach (var reason in new[] { WindowCloseReason.ApplicationShutdown, WindowCloseReason.OSShutdown, WindowCloseReason.OwnerWindowClosing, WindowCloseReason.Undefined })
            Assert.That(DesktopMenu.HideInsteadOfClose(true, true, true, false, reason, false), Is.False);
        Assert.That(DesktopMenu.HideInsteadOfClose(true, true, true, false, WindowCloseReason.WindowClosing, true), Is.False);
        Assert.That(new MacPreferences { CloseToMenuBar = true }.Normalized(null).CloseToMenuBar, Is.False);
        Assert.That(new MacPreferences { MinimizeToMenuBar = true }.Normalized(null).MinimizeToMenuBar, Is.False);
        Assert.That(DesktopMenu.HideOnMinimize(true, true, true, WindowState.Minimized, false), Is.True);
        Assert.That(DesktopMenu.HideOnMinimize(true, true, false, WindowState.Minimized, false), Is.False);
        Assert.That(DesktopMenu.HideOnMinimize(true, true, true, WindowState.Normal, false), Is.False);
        Assert.That(DesktopMenu.HideOnMinimize(true, true, true, WindowState.Minimized, true), Is.False);
    }

    [AvaloniaTest]
    public async Task OffscreenSavedPositionRecoversAndProgrammaticCloseStillExits()
    {
        var directory = Path.Combine(Path.GetTempPath(), "macmon-placement-" + Guid.NewGuid().ToString("N"));
        var previous = MacPaths.DiagnosticAppSupport; MainWindow? window = null;
        try
        {
            Directory.CreateDirectory(directory); MacPaths.DiagnosticAppSupport = directory;
            MacPreferenceStore.Save(Path.Combine(directory, "settings.json"), new MacPreferences
            { FullPosition = new(50000, 50000), MenuBarEnabled = true, CloseToMenuBar = true });
            window = new MainWindow(); window.Show(); Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            var startupField = typeof(MainWindow).GetField("_startup", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
            var firstStartup = startupField.GetValue(window);
            Assert.That(firstStartup, Is.Not.Null);
            window.Hide(); window.Show(); Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            Assert.That(startupField.GetValue(window), Is.SameAs(firstStartup), "Reopening the window must retain its original sampler startup task.");
            if (window.Screens.Primary is { } screen)
            {
                Assert.That(window.Position.X, Is.InRange(screen.WorkingArea.X, screen.WorkingArea.Right - 1));
                Assert.That(window.Position.Y, Is.InRange(screen.WorkingArea.Y, screen.WorkingArea.Bottom - 1));
            }
            var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            window.Closed += (_, _) => closed.TrySetResult(); window.Close();
            await closed.Task.WaitAsync(TimeSpan.FromSeconds(10)); window = null;
            var saved = MacPreferenceStore.Load(Path.Combine(directory, "settings.json"), null).Preferences;
            Assert.That(saved.FullPosition, Is.Not.Null.And.Not.EqualTo(new SavedWindowPosition(50000, 50000)));
        }
        finally
        {
            window?.Close(); MacPaths.DiagnosticAppSupport = previous;
            if (Directory.Exists(directory)) Directory.Delete(directory, true);
        }
    }

    [AvaloniaTest]
    public void TopMenuExportsLocalizedCommandsAndRefreshesViewState()
    {
        try
        {
            var observed = new List<TopMenuAction>();
            var menu = new TopMenu(observed.Add);
            foreach (var language in LocalizationTests.SupportedLanguages)
            {
                UiText.Apply(language);
                Assert.That(menu.Menu.Items.OfType<NativeMenuItem>().Select(item => item.Header),
                    Is.EqualTo(new[] { "File", "View", "Tools", "Help" }.Select(UiText.Get)));
                menu.Refresh(compact: true, topmost: true, available: true);
                Assert.That(menu.Items[TopMenuAction.Compact].IsChecked, Is.True);
                Assert.That(menu.Items[TopMenuAction.Full].IsChecked, Is.False);
                Assert.That(menu.Items[TopMenuAction.AlwaysOnTop].IsChecked, Is.True);
                var view = ((NativeMenuItem)menu.Menu.Items[1]).Menu!;
                Assert.That(view.Items, Is.EqualTo(new[]
                {
                    menu.Items[TopMenuAction.Full], menu.Items[TopMenuAction.Compact],
                    menu.Items[TopMenuAction.AlwaysOnTop], menu.Items[TopMenuAction.History]
                }), "View commands share one native menu group for consistent label alignment");
                var history = menu.Items[TopMenuAction.History];
                Assert.That(history.ToggleType, Is.EqualTo(MenuItemToggleType.None));
                Assert.That(history.Icon, Is.Null);
                Assert.That(history.Gesture, Is.EqualTo(Avalonia.Input.KeyGesture.Parse("F7")));
                Assert.That(menu.Items[TopMenuAction.OpenIncident].Header, Is.EqualTo(UiText.Get("Open incident…")));
                var preferences = menu.Items[TopMenuAction.Preferences];
                Assert.That(preferences.Header, Is.EqualTo(UiText.Get("Preferences…")));
                var close = menu.Items[TopMenuAction.Close];
                Assert.That(close.Header, Is.EqualTo(UiText.Get("Close")));
                Assert.That(close.Gesture, Is.EqualTo(Avalonia.Input.KeyGesture.Parse("Meta+W")));
                Assert.That(((NativeMenuItem)menu.Menu.Items[0]).Menu!.Items.Contains(close), Is.True);
                Assert.That(((NativeMenuItem)menu.Menu.Items[0]).Menu!.Items.Contains(preferences), Is.True,
                    "Preferences belongs in File");
                Assert.That(preferences.Gesture, Is.EqualTo(Avalonia.Input.KeyGesture.Parse("Meta+P")));
            }
            foreach (var action in Enum.GetValues<TopMenuAction>())
                ((INativeMenuItemExporterEventsImplBridge)menu.Items[action]).RaiseClicked();
            Assert.That(observed, Is.EqualTo(Enum.GetValues<TopMenuAction>()));
            menu.Refresh(compact: false, topmost: false, available: false);
            Assert.That(menu.Items.Values.All(item => !item.IsEnabled), Is.True);
            Assert.That(menu.Items[TopMenuAction.Full].IsChecked, Is.True);
            Assert.That(menu.Items[TopMenuAction.AlwaysOnTop].IsChecked, Is.False);
        }
        finally { UiText.Apply("en"); }
    }

    [AvaloniaTest]
    public void StatusMenuExporterClicksDispatchTheMatchingActions()
    {
        var observed = new List<DesktopMenuAction>();
        var menu = new DesktopMenu(observed.Add);
        menu.Refresh(visible: true, compact: false, closing: false);

        foreach (var action in Enum.GetValues<DesktopMenuAction>())
            ((INativeMenuItemExporterEventsImplBridge)menu.Items[action]).RaiseClicked();

        Assert.That(observed, Is.EqualTo(Enum.GetValues<DesktopMenuAction>()));
    }

    [AvaloniaTest]
    public void MenuLabelsStateAndSettingsRoundTripInBothLanguages()
    {
        foreach (var language in LocalizationTests.SupportedLanguages)
        {
            UiText.Apply(language); var menu = new DesktopMenu(_ => Assert.Fail("Refreshing state must not execute commands."));
            menu.Refresh(false, true, false);
            Assert.That(menu.Items.Count, Is.EqualTo(Enum.GetValues<DesktopMenuAction>().Length));
            Assert.That(menu.Items[DesktopMenuAction.Hide].IsEnabled, Is.False);
            Assert.That(menu.Items[DesktopMenuAction.Compact].IsChecked, Is.True);
            Assert.That(menu.Items[DesktopMenuAction.Show].Header, Is.EqualTo(UiText.Get("Show MacMon")));
            Assert.That(menu.Items[DesktopMenuAction.Settings].Header, Is.EqualTo(UiText.Get("Preferences…")));
            Assert.That(menu.Items[DesktopMenuAction.Settings].Gesture, Is.EqualTo(Avalonia.Input.KeyGesture.Parse("Meta+P")));
            menu.Refresh(true, false, true); Assert.That(menu.Items.Values.All(item => !item.IsEnabled), Is.True);
            SettingsValues? saved = null;
            var preferences = new MacPreferences { MenuBarEnabled = true, CloseToMenuBar = true, MinimizeToMenuBar = true };
            var window = new SettingsWindow(preferences, [], 0, true, values => { saved = values; return Task.FromResult<string?>(null); });
            try
            {
                Assert.That(window.FindControl<CheckBox>("MenuBarSetting")!.IsChecked, Is.True);
                Assert.That(window.FindControl<CheckBox>("CloseToMenuBarSetting")!.IsChecked, Is.True);
                window.FindControl<Button>("SaveSettings")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.That(saved!.ApplyTo(preferences, null).CloseToMenuBar, Is.True);
                Assert.That(saved.ApplyTo(preferences, null).MinimizeToMenuBar, Is.True);
                Assert.That(SettingsValues.From(preferences).ApplyTo(preferences, null).MenuBarEnabled, Is.True);
            }
            finally { window.Close(); UiText.Apply("en"); }
        }
    }
}

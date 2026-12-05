using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;

namespace MacMon;

public sealed partial class MainWindow
{
    private MenuBarController? _menuBar;
    private bool _placementRestored;
    private int _recoveryQueued;
    private void InitializeDesktop()
    {
        InitializeTopMenu();
        Screens.Changed += ScreensChanged;
        PositionChanged += (_, args) =>
        {
            if (_placementRestored && !_switchingView) _viewState.ObservePosition(args.Point, IsVisible && WindowState == WindowState.Normal);
        };
        PropertyChanged += (_, args) =>
        {
            if (args.Property == WindowStateProperty && DesktopMenu.HideOnMinimize(_preferences.MenuBarEnabled,
                _preferences.MinimizeToMenuBar, _menuBar?.Available == true, WindowState, _closing)) HideToMenuBar();
            if (_placementRestored && (args.Property.Name == nameof(RenderScaling) || args.Property == WindowStateProperty && WindowState == WindowState.Normal))
                ScreensChanged(this, EventArgs.Empty);
        };
    }
    private void ScreensChanged(object? sender, EventArgs args)
    {
        if (Interlocked.Exchange(ref _recoveryQueued, 1) != 0) return;
        Dispatcher.UIThread.Post(() =>
        {
            Interlocked.Exchange(ref _recoveryQueued, 0);
            if (!_closing && WindowState == WindowState.Normal) FitWindowToScreen();
        }, DispatcherPriority.Background);
    }
    private void RestoreWindowPlacement(bool firstOpen = false) => RecoverWindow(_viewState.CurrentPosition ??
        (firstOpen ? null : new SavedWindowPosition(Position.X, Position.Y)));
    private void RecoverWindow(SavedWindowPosition? position)
    {
        if (WindowState != WindowState.Normal) return;
        var displays = Screens.All.Select(screen => new DisplayArea(screen.WorkingArea, screen.Scaling, screen.IsPrimary)).ToArray();
        if (WindowPlacement.Recover(position, new(Width, Height), displays, CompactMode, FullGaugeDetails.DetailsHeight) is not { } recovered) return;
        Width = recovered.ClientSize.Width; Height = recovered.ClientSize.Height; Position = recovered.Position;
        _viewState.ObservePosition(recovered.Position, true);
    }
    private void ConfigureMenuBar()
    {
        if (!_preferences.MenuBarEnabled)
        {
            _menuBar?.Dispose(); _menuBar = null;
            if (!IsVisible && _placementRestored && !_closing) ShowFromShortcut();
            return;
        }
        if (_menuBar is not null || Application.Current is not { } application) return;
        try
        {
            _menuBar = new(application, ExecuteDesktopMenu, model => model.Refresh(IsVisible, CompactMode, _closing));
            UpdateMenuBarStatus();
            if (!_menuBar.Available) _operationStatus = UiText.Get("The menu bar is unavailable. Closing the window will quit MacMon.");
        }
        catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException or IOException)
        {
            _menuBar?.Dispose(); _menuBar = null;
            _operationStatus = UiText.Get("The menu bar is unavailable. Closing the window will quit MacMon.");
        }
    }
    private void UpdateMenuBarStatus()
    {
        if (_menuBar is null) return;
        var sample = _session.Latest;
        _menuBar.SetStatus(!_session.HasLiveSample || _session.Error is not null || sample is null
            ? UiText.Get("MacMon · Waiting for available live readings")
            : UiText.Format("MacMon · CPU {0} · Memory {1}", sample.TotalCpuPercent is { } cpu ? $"{cpu:F1}%" : "—",
                TableUnits.Memory(sample.Resources.UsedMemoryBytes)));
    }
    private void HideToMenuBar()
    {
        _viewState.ObserveSize(ClientSize, WindowState == WindowState.Normal);
        _viewState.ObservePosition(Position, WindowState == WindowState.Normal);
        HideResourceDetails(); Hide();
    }
    internal void RevealFromDesktop() => ShowFromShortcut();
    private void ExecuteDesktopMenu(DesktopMenuAction action) => ExecuteDesktopMenu(action, false);
    internal async void ExecuteDesktopMenu(DesktopMenuAction action, bool about)
    {
        if (_closing) return;
        if (action == DesktopMenuAction.Hide) { HideToMenuBar(); return; }
        if (action == DesktopMenuAction.Quit) { Close(); return; }
        Show(); if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        FitWindowToScreen(); Activate(); MacDesktopIntegration.Activate();
        switch (action)
        {
            case DesktopMenuAction.Full: SetCompactView(false); break;
            case DesktopMenuAction.Compact: SetCompactView(true); break;
            case DesktopMenuAction.Settings: await ShowSettings(); break;
            case DesktopMenuAction.Info:
                if (about) await ShowAbout(); else await ShowHardwareInfo();
                break;
        }
    }
    private void StopDesktop()
    { Screens.Changed -= ScreensChanged; _menuBar?.Dispose(); _menuBar = null; }
}

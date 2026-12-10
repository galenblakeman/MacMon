using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;

namespace MacMon;

public sealed partial class MainWindow
{
    private void SetCompactView(bool compact)
    {
        if (_closing || CompactMode == compact) return;
        ToggleChartControls.Flyout?.Hide();
        _captureCard.Hide();

        HideResourceDetails();
        _viewState.ObserveSize(ClientSize, WindowState == WindowState.Normal);
        _viewState.ObservePosition(Position, IsVisible && WindowState == WindowState.Normal);
        _viewState.SetMode(compact);
        ApplyViewLayout();
        Update();
        if (compact) CompactPanel.FocusFullView();
        else ChartModeBox.Focus();
    }

    private int _viewLayoutRevision;

    private void ApplyViewLayout()
    {
        _switchingView = true;
        var revision = ++_viewLayoutRevision;
        try
        {
            WindowState = WindowState.Normal;
            // Release the old native constraints before changing the content and size.
            // In particular, Full view must never resize with Compact's fixed maximum height.
            MaxHeight = double.PositiveInfinity;
            MinHeight = 0;
            MinWidth = 0;
            MainLayout.IsVisible = !CompactMode;
            CompactPanel.IsVisible = CompactMode;
            Width = CompactMode ? _viewState.CompactWidth : _viewState.FullSize.Width;
            Height = CompactMode ? (WindowViewState.CompactHeight + FullGaugeDetails.DetailsHeight) : _viewState.FullSize.Height;
            MinWidth = CompactMode ? WindowViewState.CompactMinimumWidth : 800;
            MinHeight = CompactMode ? (WindowViewState.CompactHeight + FullGaugeDetails.DetailsHeight) : WindowViewState.FullMinimumHeight(_preferences.ChartPanelCollapsed, _preferences.ActivityPanelCollapsed, FullGaugeDetails.DetailsHeight);
            MaxHeight = CompactMode ? (WindowViewState.CompactHeight + FullGaugeDetails.DetailsHeight) : double.PositiveInfinity;
            CompactPanel.AlwaysOnTop = Topmost;
            JobsView.SetActive(!CompactMode && DataTabs.SelectedIndex == 1);
            StartupPanel.SetActive(!CompactMode && DataTabs.SelectedIndex == 4);
            if (IsVisible) RestoreWindowPlacement();
        }
        finally
        {
            // AppKit delivers native resizes after the setters return. Keep those
            // intermediate bounds out of the saved view size and relayout afterward.
            Dispatcher.UIThread.Post(() =>
            {
                if (revision != _viewLayoutRevision) return;
                InvalidateMeasure();
                UpdateLayout();
                InvalidateVisual();
                _switchingView = false;
            }, DispatcherPriority.Loaded);
        }
    }

    private void FitWindowToScreen() => RecoverWindow(new(Position.X, Position.Y));
}

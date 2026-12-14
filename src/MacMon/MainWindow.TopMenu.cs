using Avalonia.Controls;
using Avalonia.Platform.Storage;

namespace MacMon;

public sealed partial class MainWindow
{
    private void SetAlwaysOnTop(bool value)
    { Topmost = value; CompactPanel.AlwaysOnTop = value; }

    private IReadOnlyDictionary<TopMenuAction, Func<Task>> _topMenuActions = new Dictionary<TopMenuAction, Func<Task>>();

    private void InitializeTopMenu()
    {
        _topMenuActions = CreateTopMenuActions();
        var menu = new TopMenu(ExecuteTopMenu);
        menu.Menu.NeedsUpdate += (_, _) => menu.Refresh(CompactMode, Topmost, !_closing && IsEnabled);
        foreach (var submenu in menu.Menu.Items.OfType<NativeMenuItem>().Select(item => item.Menu).OfType<NativeMenu>())
            submenu.NeedsUpdate += (_, _) => menu.Refresh(CompactMode, Topmost, !_closing && IsEnabled);
        menu.Refresh(CompactMode, Topmost, true);
        NativeMenu.SetMenu(this, menu.Menu);
    }

    private async void ExecuteTopMenu(TopMenuAction action)
    {
        if (_closing || !IsEnabled) return;
        await RunTopMenuAction(action);
    }

    private Task RunTopMenuAction(TopMenuAction action) =>
        _topMenuActions.TryGetValue(action, out var execute) ? execute() : Task.CompletedTask;

    private IReadOnlyDictionary<TopMenuAction, Func<Task>> CreateTopMenuActions() => new Dictionary<TopMenuAction, Func<Task>>
    {
        [TopMenuAction.OpenIncident] = OpenIncident,
        [TopMenuAction.Preferences] = () => ShowSettings(),
        [TopMenuAction.Export] = ShowExportDialog,
        [TopMenuAction.History] = () => ShowHistory(),
        [TopMenuAction.Hardware] = ShowHardwareInfo,
        [TopMenuAction.PerformanceTests] = ShowPerformanceTests,
        [TopMenuAction.Guide] = ShowGuide,
        [TopMenuAction.About] = ShowAbout,
        [TopMenuAction.Shortcuts] = () => new KeyboardShortcutsWindow(_preferences.ShowShortcut).ShowDialog(this),
        [TopMenuAction.Close] = () => RunWindowMenuAction(TopMenuAction.Close),
        [TopMenuAction.Full] = () => RunWindowMenuAction(TopMenuAction.Full),
        [TopMenuAction.Compact] = () => RunWindowMenuAction(TopMenuAction.Compact),
        [TopMenuAction.AlwaysOnTop] = () => RunWindowMenuAction(TopMenuAction.AlwaysOnTop)
    };

    private Task RunWindowMenuAction(TopMenuAction action)
    {
        switch (action)
        {
            case TopMenuAction.Close: CloseFromMenu(); break;
            case TopMenuAction.Full: SetCompactView(false); break;
            case TopMenuAction.Compact: SetCompactView(true); break;
            case TopMenuAction.AlwaysOnTop: SetAlwaysOnTop(!Topmost); break;
        }
        return Task.CompletedTask;
    }

    private void CloseFromMenu()
    {
        if (DesktopMenu.HideInsteadOfClose(_preferences.MenuBarEnabled, _preferences.CloseToMenuBar,
            _menuBar?.Available == true, false, WindowCloseReason.WindowClosing, _closing)) HideToMenuBar();
        else Close();
    }

    private async Task OpenIncident()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new()
        {
            Title = UiText.Get("Open incident…"), AllowMultiple = false,
            FileTypeFilter = [new(UiText.Get("MacMon incident")) { Patterns = ["*.mmincident"] }]
        });
        if (files.FirstOrDefault()?.TryGetLocalPath() is { } path) await ShowHistory(path);
    }
}

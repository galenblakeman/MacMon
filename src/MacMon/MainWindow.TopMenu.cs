using Avalonia.Controls;
using Avalonia.Platform.Storage;

namespace MacMon;

public sealed partial class MainWindow
{
    private void SetAlwaysOnTop(bool value)
    { Topmost = value; CompactPanel.AlwaysOnTop = value; }

    private void InitializeTopMenu()
    {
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
        switch (action)
        {
            case TopMenuAction.OpenIncident:
                var files = await StorageProvider.OpenFilePickerAsync(new()
                {
                    Title = UiText.Get("Open incident…"), AllowMultiple = false,
                    FileTypeFilter = [new(UiText.Get("MacMon incident")) { Patterns = ["*.mmincident"] }]
                });
                if (files.FirstOrDefault()?.TryGetLocalPath() is { } path) await ShowHistory(path);
                break;
            case TopMenuAction.Preferences: await ShowSettings(); break;
            case TopMenuAction.Close:
                if (DesktopMenu.HideInsteadOfClose(_preferences.MenuBarEnabled, _preferences.CloseToMenuBar,
                    _menuBar?.Available == true, false, WindowCloseReason.WindowClosing, _closing)) HideToMenuBar();
                else Close();
                break;
            case TopMenuAction.Export: await ShowExportDialog(); break;
            case TopMenuAction.Full: SetCompactView(false); break;
            case TopMenuAction.Compact: SetCompactView(true); break;
            case TopMenuAction.AlwaysOnTop: SetAlwaysOnTop(!Topmost); break;
            case TopMenuAction.History: await ShowHistory(); break;
            case TopMenuAction.Hardware: await ShowHardwareInfo(); break;
            case TopMenuAction.Guide: await ShowGuide(); break;
            case TopMenuAction.About: await ShowAbout(); break;
            case TopMenuAction.Shortcuts:
                await new ProcessDialog("Keyboard shortcuts", UiText.Get("⌘O  Open incident\n⌘E  Export\n⌘⇧M  Compact view\n⌘P  Preferences\nF7  History\n⌘⇧I  Hardware\nF1  Guide\nEsc  Full view\nF8  Pause / Return to Live") + "\n\n" + UiText.Get("In History: ⌘S Save incident · ⌘O Open incident · Esc Close")).ShowDialog<bool>(this);
                break;
        }
    }
}

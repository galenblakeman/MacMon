using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace MacMon;

public sealed partial class HistoryWindow
{
    private NativeMenuItem? _saveMenu, _openMenu, _closeMenu;
    internal Task ShortcutTask { get; private set; } = Task.CompletedTask;
    internal Func<Task<string?>>? PickIncidentToOpen { get; set; }
    private bool ShortcutsAvailable => !_closed && IsEffectivelyEnabled && !OwnedWindows.Any(window => window.IsVisible);

    private void InitializeHistoryShortcuts()
    {
        // Tunnel before charts and text editors consume Escape or editing shortcuts.
        AddHandler(KeyDownEvent, OnHistoryKeyDown, RoutingStrategies.Tunnel);
        var menu = new NativeMenu();
        var file = new NativeMenu();
        var heading = new NativeMenuItem { Menu = file };
        heading.Bind(NativeMenuItem.HeaderProperty, UiText.Bind("File"));
        menu.Items.Add(heading);
        _saveMenu = Item("Save incident", Key.S, "Meta+S");
        _openMenu = Item("Open incident…", Key.O, "Meta+O");
        file.Items.Add(new NativeMenuItemSeparator());
        _closeMenu = Item("Close", Key.Escape);
        menu.NeedsUpdate += (_, _) => RefreshHistoryShortcuts();
        file.NeedsUpdate += (_, _) => RefreshHistoryShortcuts();
        NativeMenu.SetMenu(this, menu);
        RefreshHistoryShortcuts();

        NativeMenuItem Item(string label, Key key, string? gesture = null)
        {
            var item = new NativeMenuItem();
            item.Bind(NativeMenuItem.HeaderProperty, UiText.Bind(label));
            if (gesture is not null) item.Gesture = KeyGesture.Parse(gesture);
            item.Click += async (_, _) => await (ShortcutTask = RunHistoryShortcut(key));
            file.Items.Add(item); return item;
        }
    }

    private async void OnHistoryKeyDown(object? sender, KeyEventArgs e)
    {
        if (!(e.KeyModifiers == KeyModifiers.Meta && e.Key is Key.S or Key.O ||
              e.KeyModifiers == KeyModifiers.None && e.Key == Key.Escape)) return;
        e.Handled = true;
        await (ShortcutTask = RunHistoryShortcut(e.Key));
    }

    private Task RunHistoryShortcut(Key key)
    {
        if (!ShortcutsAvailable) return Task.CompletedTask;
        switch (key)
        {
            case Key.S when !_busy && SaveIncident.IsEnabled: return Save();
            case Key.O when !_busy && OpenIncident.IsEnabled: return Open();
            case Key.Escape: Close(); break;
        }
        return Task.CompletedTask;
    }

    private void RefreshHistoryShortcuts()
    {
        if (_saveMenu is null || _openMenu is null || _closeMenu is null) return;
        _saveMenu.IsEnabled = ShortcutsAvailable && !_busy && SaveIncident.IsEnabled;
        _openMenu.IsEnabled = ShortcutsAvailable && !_busy && OpenIncident.IsEnabled;
        _closeMenu.IsEnabled = ShortcutsAvailable;
    }
}

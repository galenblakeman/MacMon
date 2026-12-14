using Avalonia.Controls;
using Avalonia.Input;

namespace MacMon;

public enum TopMenuAction { OpenIncident, Export, Full, Compact, AlwaysOnTop, History, Hardware, PerformanceTests, Guide, Shortcuts, About, Preferences, Close }

public sealed class TopMenu
{
    public NativeMenu Menu { get; } = new();
    public IReadOnlyDictionary<TopMenuAction, NativeMenuItem> Items => _items;
    private readonly Dictionary<TopMenuAction, NativeMenuItem> _items = [];

    public TopMenu(Action<TopMenuAction> execute)
    {
        var file = Section("File");
        Add(file, TopMenuAction.OpenIncident, "Open incident…", "Meta+O");
        Add(file, TopMenuAction.Export, "Export CSV…", "Meta+E");
        file.Items.Add(new NativeMenuItemSeparator());
        Add(file, TopMenuAction.Preferences, "Preferences…", "Meta+P");
        file.Items.Add(new NativeMenuItemSeparator());
        Add(file, TopMenuAction.Close, "Close", "Meta+W");
        var view = Section("View");
        Add(view, TopMenuAction.Full, "Full view", toggle: MenuItemToggleType.Radio);
        Add(view, TopMenuAction.Compact, "Compact view", toggle: MenuItemToggleType.Radio);
        Add(view, TopMenuAction.AlwaysOnTop, "Keep on top", toggle: MenuItemToggleType.CheckBox);
        Add(view, TopMenuAction.History, "History", "F7");
        var tools = Section("Tools");
        Add(tools, TopMenuAction.Hardware, "Hardware info", "Meta+Shift+I");
        Add(tools, TopMenuAction.PerformanceTests, "Performance tests…");
        var help = Section("Help");
        Add(help, TopMenuAction.Guide, "MacMon Guide", "F1");
        Add(help, TopMenuAction.Shortcuts, "Keyboard shortcuts");
        Add(help, TopMenuAction.About, "About MacMon");

        NativeMenu Section(string label)
        {
            var submenu = new NativeMenu();
            var item = new NativeMenuItem { Menu = submenu };
            item.Bind(NativeMenuItem.HeaderProperty, UiText.Bind(label));
            Menu.Items.Add(item); return submenu;
        }
        void Add(NativeMenu parent, TopMenuAction action, string label, string? gesture = null,
            MenuItemToggleType toggle = MenuItemToggleType.None)
        {
            var item = new NativeMenuItem { ToggleType = toggle };
            item.Bind(NativeMenuItem.HeaderProperty, UiText.Bind(label));
            if (gesture is not null) item.Gesture = KeyGesture.Parse(gesture);
            item.Click += (_, _) => execute(action);
            _items.Add(action, item); parent.Items.Add(item);
        }
    }

    public void Refresh(bool compact, bool topmost, bool available)
    {
        foreach (var item in _items.Values) item.IsEnabled = available;
        _items[TopMenuAction.Full].IsChecked = !compact;
        _items[TopMenuAction.Compact].IsChecked = compact;
        _items[TopMenuAction.AlwaysOnTop].IsChecked = topmost;
    }
}

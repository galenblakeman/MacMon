using Avalonia.Controls;

namespace MacMon;

public sealed record ShortcutRow(string Action, string Keys);
public sealed record ShortcutGroup(string Title, IReadOnlyList<ShortcutRow> Rows);

public sealed partial class KeyboardShortcutsWindow : Window
{
    public KeyboardShortcutsWindow() : this("Off") { }

    public KeyboardShortcutsWindow(string showShortcut)
    {
        InitializeComponent();
        var global = MacDesktopIntegration.Shortcuts.First(choice => choice.Id == MacDesktopIntegration.NormalizeShortcut(showShortcut));
        ShortcutGroups.ItemsSource = new ShortcutGroup[]
        {
            new(UiText.Get("Global"), [new(UiText.Get("Show MacMon"), global.Id == "Off" ? UiText.Get("Off") : global.Label)]),
            new(UiText.Get("Main window"),
            [
                new(UiText.Get("MacMon Guide"), "F1"),
                new(UiText.Get("History"), "F7"),
                new(UiText.Get("Open incident…"), "⌘O"),
                new(UiText.Get("Export CSV…"), "⌘E"),
                new(UiText.Get("Preferences…"), "⌘P"),
                new(UiText.Get("Hardware info"), "⌘⇧I"),
                new(UiText.Get("Compact view"), "⌘⇧M"),
                new(UiText.Get("Full view"), "Esc"),
                new(UiText.Get("Pause or resume the view (Full view)"), "F8")
            ]),
            new(UiText.Get("History"),
            [
                new(UiText.Get("Open incident…"), "⌘O"),
                new(UiText.Get("Save incident"), "⌘S"),
                new(UiText.Get("Close"), "Esc")
            ]),
            new(UiText.Get("When the main chart has focus"),
            [
                new(UiText.Get("Select the previous or next sample"), "← / →"),
                new(UiText.Get("Jump to the earliest visible sample"), "Home"),
                new(UiText.Get("Return to Live"), "End / Esc"),
                new(UiText.Get("Jump to the previous or next marker"), "⌥← / ⌥→")
            ])
        };
        CloseButton.Click += (_, _) => Close();
        Opened += (_, _) => CloseButton.Focus();
    }
}

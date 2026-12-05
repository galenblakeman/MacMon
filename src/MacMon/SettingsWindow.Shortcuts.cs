using Avalonia.Controls.Templates;
using Avalonia.Input;

namespace MacMon;

public sealed partial class SettingsWindow
{
    private bool _recordingShortcut;
    private void InitializeShortcutRecorder(string saved)
    {
        ShortcutChoice.ItemTemplate = new FuncDataTemplate<ShortcutChoice>((choice, _) => choice is null ? null : UiText.Label(choice.Label));
        void Select(ShortcutChoice choice)
        {
            var choices = MacDesktopIntegration.Shortcuts.ToList();
            if (choices.All(c => c.Id != choice.Id)) choices.Add(choice);
            ShortcutChoice.ItemsSource = choices;
            ShortcutChoice.SelectedItem = choices.First(c => c.Id == choice.Id);
        }
        void Stop()
        {
            _recordingShortcut = false;
            RecordShortcut.Content = UiText.Get("Record…");
        }
        Select(MacDesktopIntegration.ResolveShortcut(saved));
        DefaultShortcut.Click += (_, _) => { Stop(); Select(MacDesktopIntegration.Shortcuts[1]); ShortcutRecordStatus.IsVisible = false; };
        RecordShortcut.Click += (_, _) =>
        {
            _recordingShortcut = true;
            RecordShortcut.Content = UiText.Get("Recording…");
            ShortcutRecordStatus.Text = UiText.Get("Press a shortcut with Control or Command. Escape cancels; Delete clears.");
            ShortcutRecordStatus.IsVisible = true;
            RecordShortcut.Focus();
        };
        AddHandler(KeyDownEvent, (_, e) =>
        {
            if (!_recordingShortcut) return;
            e.Handled = true;
            if (e.Key == Key.Escape) { Stop(); ShortcutRecordStatus.IsVisible = false; return; }
            if (e.Key is Key.Delete or Key.Back) { Select(MacDesktopIntegration.Shortcuts[0]); Stop(); ShortcutRecordStatus.IsVisible = false; return; }
            if (e.Key is Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift or Key.LeftAlt or Key.RightAlt or Key.LWin or Key.RWin) return;
            if (CustomShortcut.FromEvent(e) is not { } choice)
            {
                ShortcutRecordStatus.Text = UiText.Get("Use Control or Command with a letter, number, function key, arrow or Space.");
                return;
            }
            Select(choice); Stop();
            ShortcutRecordStatus.Text = UiText.Get("Shortcut applies when you save Preferences. macOS may reject a combination already in use.");
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        RecordShortcut.LostFocus += (_, _) => { if (_recordingShortcut) { Stop(); ShortcutRecordStatus.IsVisible = false; } };
    }
}

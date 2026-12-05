using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.NUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using MacMon;
using NUnit.Framework;

namespace MonCore.MacOS.Tests;

public sealed class KeyboardShortcutsWindowTests
{
    [AvaloniaTest]
    public void MinimumSizeKeepsCloseOutsideScrollingContent()
    {
        var language = UiText.Language;
        var output = Environment.GetEnvironmentVariable("MACMON_RENDER_OUTPUT");
        if (output is not null) Directory.CreateDirectory(output);
        try
        {
            foreach (var culture in new[] { "en", "de" })
            foreach (var theme in new[] { "Dark", "Light" })
            foreach (var minimum in new[] { false, true })
            {
                UiText.Apply(culture);
                ((App)Application.Current!).ApplyAppearance(theme, "Classic", "Bowl");
                var dialog = new KeyboardShortcutsWindow("ControlAltM");
                try
                {
                    if (minimum) { dialog.Width = dialog.MinWidth; dialog.Height = dialog.MinHeight; }
                    dialog.Show();
                    Dispatcher.UIThread.RunJobs();
                    var close = dialog.FindControl<Button>("CloseButton")!;
                    var scroll = dialog.FindControl<ScrollViewer>("ShortcutScroll")!;
                    Assert.That(close.IsFocused, Is.True);
                    var position = close.TranslatePoint(default, dialog)!.Value;
                    Assert.That(position.Y, Is.GreaterThanOrEqualTo(scroll.Bounds.Bottom));
                    Assert.That(position.Y + close.Bounds.Height, Is.LessThanOrEqualTo(dialog.ClientSize.Height));
                    Assert.That(position.X + close.Bounds.Width, Is.LessThanOrEqualTo(dialog.ClientSize.Width));
                    if (minimum) Assert.That(scroll.Extent.Height, Is.GreaterThan(scroll.Viewport.Height));
                    scroll.ScrollToEnd();
                    Dispatcher.UIThread.RunJobs();
                    Assert.That(close.TranslatePoint(default, dialog)!.Value, Is.EqualTo(position));
                    scroll.ScrollToHome();
                    AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                    using var frame = dialog.CaptureRenderedFrame();
                    Assert.That(frame, Is.Not.Null);
                    if (output is not null) frame!.Save(Path.Combine(output, $"shortcuts-{culture}-{theme}-{(minimum ? "minimum" : "default")}.png"), PngBitmapEncoderOptions.Default);
                    dialog.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.None, null);
                    Assert.That(dialog.IsVisible, Is.False);
                }
                finally { dialog.Close(); }
            }
        }
        finally
        {
            UiText.Apply(language);
            ((App)Application.Current!).ApplyAppearance("Dark", "Classic", "Bowl");
        }
    }

    [AvaloniaTest]
    public void ListsConfiguredGlobalAndMacSpecificKeys()
    {
        foreach (var id in new[] { "Off", "ControlAltM", "ControlAltShiftM", "ControlAltSpace", "invalid" })
        {
            var dialog = new KeyboardShortcutsWindow(id);
            try
            {
                var groups = dialog.FindControl<ItemsControl>("ShortcutGroups")!.Items.Cast<ShortcutGroup>().ToArray();
                var choice = MacDesktopIntegration.Shortcuts.First(c => c.Id == MacDesktopIntegration.NormalizeShortcut(id));
                Assert.That(groups[0].Rows.Single().Keys, Is.EqualTo(choice.Id == "Off" ? UiText.Get("Off") : choice.Label));
                Assert.That(groups[1].Rows.Select(row => row.Keys), Is.EquivalentTo(new[] { "F1", "F7", "⌘O", "⌘E", "⌘P", "⌘⇧I", "⌘⇧M", "Esc", "F8" }));
                Assert.That(groups[2].Rows.Select(row => row.Keys), Is.EqualTo(new[] { "⌘O", "⌘S", "Esc" }));
                Assert.That(groups[3].Rows.Last().Keys, Is.EqualTo("⌥← / ⌥→"));
                dialog.Show();
                dialog.FindControl<Button>("CloseButton")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.That(dialog.IsVisible, Is.False);
            }
            finally { dialog.Close(); }
        }
    }
}

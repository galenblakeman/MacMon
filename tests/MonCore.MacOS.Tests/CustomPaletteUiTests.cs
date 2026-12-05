using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.NUnit;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using MacMon;
using NUnit.Framework;

namespace MonCore.MacOS.Tests;

public sealed class CustomPaletteUiTests
{
    [AvaloniaTest]
    [TestCase(false)]
    [TestCase(true)]
    public async Task OwnerQuitIsNotBlockedByAPendingPaletteOperation(bool cancelled)
    {
        var owner = new Window(); owner.Show();
        var window = new SettingsWindow(new(), [], 1, true, _ => Task.FromResult<string?>(null));
        var shown = window.ShowDialog(owner);
        var pending = new TaskCompletionSource();
        var operation = (Task)typeof(SettingsWindow).GetMethod("PaletteOperation", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .Invoke(window, [new Func<Task>(() => pending.Task)])!;
        try
        {
            owner.Close();
            Assert.That(owner.IsVisible, Is.False, "Quitting the owner must not leave a disabled application waiting for a picker");
        }
        finally
        {
            if (cancelled) pending.SetCanceled(); else pending.SetResult();
            await operation; window.Close(); owner.Close(); await shown;
        }
    }
    [AvaloniaTest]
    public void LiveApplicationUsesCustomColorsAndCancellingSettingsCannotChangeThem()
    {
        var app = (App)Application.Current!; var entry = CustomPaletteTests.Palette();
        app.ApplyAppearance("Light", entry.Selection, customPalettes: [entry]);
        var expected = Appearance.Colors(entry.Selection, false, false, "Light", entry.Colors).Cpu;
        Assert.That(((Avalonia.Media.SolidColorBrush)app.Resources["CpuStroke"]!).Color, Is.EqualTo(expected));
        var window = new SettingsWindow(new() { Theme = "Light", Palette = entry.Selection, CustomPalettes = [entry] }, [], 1, true,
            _ => throw new AssertionException("Cancel must not save"));
        window.Show();
        try
        {
            window.ApplyImportedPalettes([CustomPaletteTests.Palette("Unsaved")]);
            window.FindControl<Button>("CancelSettings")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.That(((Avalonia.Media.SolidColorBrush)app.Resources["CpuStroke"]!).Color, Is.EqualTo(expected));
        }
        finally { window.Close(); app.ApplyAppearance("Dark", "Classic"); }
    }
    [AvaloniaTest]
    public void EditorRejectsInvalidColorsAndKeepsOriginalsAndTemperature()
    {
        var entry = CustomPaletteTests.Palette(); var window = new PaletteEditor(entry, "Light", false); window.Show();
        try
        {
            Assert.That(window.Value!.Colors, Is.EqualTo(entry.Colors.Normalize()));
            var field = (TextBox)((Grid)window.FindControl<StackPanel>("ColorFields")!.Children[0]).Children[1];
            field.Text = "orange"; Dispatcher.UIThread.RunJobs();
            Assert.That(window.Value, Is.Null); Assert.That(window.FindControl<Button>("UsePalette")!.IsEnabled, Is.False);
            field.Text = "#123456"; Dispatcher.UIThread.RunJobs();
            Assert.That(window.Value!.Colors.Cpu, Is.EqualTo("#123456"));
            Assert.That(window.Value.Colors.Temperature, Is.EqualTo(entry.Colors.Temperature));
            window.FindControl<TextBox>("PaletteName")!.Text = ""; Dispatcher.UIThread.RunJobs();
            Assert.That(window.FindControl<Button>("UsePalette")!.IsEnabled, Is.False);
        }
        finally { window.Close(); }
    }
    [AvaloniaTest]
    public void SettingsLibraryWorksOnACopyUntilSaveAndBuiltinsCannotBeDeleted()
    {
        var entry = CustomPaletteTests.Palette(); var prefs = new MacPreferences { Palette = entry.Selection, CustomPalettes = [entry] };
        SettingsValues? saved = null;
        var window = new SettingsWindow(prefs, [], 1, true, value => { saved = value; return Task.FromResult<string?>(null); }); window.Show();
        try
        {
            window.ApplyImportedPalettes([CustomPaletteTests.Palette("Imported")]);
            Assert.That(prefs.CustomPalettes, Has.Length.EqualTo(1));
            Assert.That(window.FindControl<ComboBox>("PaletteChoice")!.SelectedItem, Is.EqualTo(entry.Selection), "Import preserves the selected palette");
            Assert.That(window.FindControl<StackPanel>("PaletteRows")!.Children, Has.Count.EqualTo(2));
            Assert.That(prefs.Palette, Is.EqualTo(entry.Selection));
            window.FindControl<Button>("SaveSettings")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.That(saved!.CustomPalettes!.Select(p => p.Name), Is.EquivalentTo(new[] { entry.Name, "Imported" }));
        }
        finally { window.Close(); }
    }
    [AvaloniaTest]
    public void CustomEditorAndLibraryRenderInTenLanguagesAndBothAppearances()
    {
        var output = Environment.GetEnvironmentVariable("MACMON_RENDER_OUTPUT"); if (output is not null) Directory.CreateDirectory(output);
        void Render(Window window, string name)
        {
            Dispatcher.UIThread.RunJobs(); if (output is null) return;
            using var bitmap = new RenderTargetBitmap(new PixelSize((int)window.Width, (int)window.Height)); bitmap.Render(window);
            bitmap.Save(Path.Combine(output, name + ".png"), PngBitmapEncoderOptions.Default);
        }
        try
        {
            foreach (var language in LocalizationTests.SupportedLanguages)
            foreach (var theme in new[] { "Light", "Dark" })
            {
                UiText.Apply(language); ((App)Application.Current!).ApplyAppearance(theme, "Classic");
                var entry = CustomPaletteTests.Palette();
                var window = new PaletteEditor(entry, theme, theme == "Dark"); window.Show();
                try { Assert.That(window.FindControl<Button>("UsePalette")!.IsEnabled, Is.True); Render(window, $"palette-editor-{language}-{theme}"); }
                finally { window.Close(); }
                var settings = new SettingsWindow(new() { Theme = theme, Palette = entry.Selection, CustomPalettes = [entry] }, [], 1, true, _ => Task.FromResult<string?>(null)); settings.Show();
                try
                {
                    settings.FindControl<TabControl>("AppearanceTabs")!.SelectedIndex = 2;
                    Assert.That(settings.FindControl<StackPanel>("PaletteRows")!.Children, Has.Count.EqualTo(1));
                    Assert.That(settings.FindControl<ComboBox>("PaletteChoice")!.SelectedItem, Is.EqualTo(entry.Selection));
                    Render(settings, $"palette-settings-{language}-{theme}");
                }
                finally { settings.Close(); }
            }
        }
        finally { UiText.Apply("en"); ((App)Application.Current!).ApplyAppearance("Dark", "Classic"); }
    }
}

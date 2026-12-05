using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.NUnit;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using MacMon;
using NUnit.Framework;

namespace MonCore.MacOS.Tests;

public sealed class PreferencesParityTests
{
    [AvaloniaTest]
    public void PreviewsShowSevenColorsAndSixGaugesWithSeparateCaptureTabs()
    {
        var window = new SettingsWindow(new(), [], SettingsSection.Appearance, true, _ => Task.FromResult<string?>(null));
        try
        {
            window.Show(); Dispatcher.UIThread.RunJobs();
            var choice = window.FindControl<ComboBox>("PaletteChoice")!;
            var builtinNames = choice.Items.OfType<string>().Select(name => UiText.Get(Appearance.PaletteLabel(name))).ToArray();
            Assert.That(builtinNames, Is.EqualTo(builtinNames.OrderBy(name => name, StringComparer.CurrentCultureIgnoreCase)));
            Assert.That(choice.Items.OfType<ComboBoxItem>().All(header => !header.IsEnabled), Is.True);
            var paletteRow = (Grid)choice.ItemTemplate!.Build("Classic")!;
            var swatches = (StackPanel)paletteRow.Children[1];
            Assert.That(swatches.Children.Cast<Border>().Select(b => ((ISolidColorBrush)b.Background!).Color.ToString()),
                Is.EqualTo(new[] { "#ff73ff35", "#ff4285ff", "#ffff773d", "#ffffd044", "#ff9b4dca", "#ff00f0c8", "#ffa18cff" }).IgnoreCase);
            var tabs = window.FindControl<TabControl>("AppearanceTabs")!;
            Assert.That(window.FindControl<StackPanel>("ChartPreviewGrid")!.IsVisible, Is.True);
            Render(window, "charts");
            window.Width = 800; window.Height = 560; Dispatcher.UIThread.RunJobs();
            Render(window, "charts-minimum");
            tabs.SelectedIndex = 1; Dispatcher.UIThread.RunJobs();
            var gauges = window.FindControl<UniformGrid>("GaugePreviewGrid")!;
            Assert.That((gauges.Columns, gauges.Rows, gauges.Children.Count), Is.EqualTo((3, 2, 6)));
            Assert.That(gauges.IsEffectivelyVisible, Is.True);
            Assert.That(window.FindControl<StackPanel>("ChartPreviewGrid")!.IsVisible, Is.False);
            Render(window, "gauges");
            window.FindControl<ListBox>("Sections")!.SelectedIndex = SettingsSection.AutomaticCaptures;
            var editor = window.FindControl<CaptureSettingsEditor>("CaptureEditor")!;
            var captureTabs = editor.FindControl<TabControl>("CaptureTabs")!;
            Assert.That(captureTabs.Items.Cast<TabItem>().Select(t => t.Header), Is.EqualTo(new[] { "Built-in triggers", "Apps and jobs", "Report options" }));
            editor.FindControl<NumericUpDown>("CpuThreshold")!.Value = 73;
            for (var i = 0; i < 3; i++)
            {
                captureTabs.SelectedIndex = i; Dispatcher.UIThread.RunJobs(); Render(window, "captures-" + i);
            }
            captureTabs.SelectedIndex = 0;
            Assert.That(editor.FindControl<NumericUpDown>("CpuThreshold")!.Value, Is.EqualTo(73));
        }
        finally { window.Close(); }
    }

    [AvaloniaTest]
    public void EditorCanEditTemperatureAndUndoPaletteCopy()
    {
        var entry = CustomPaletteTests.Palette();
        var window = new PaletteEditor(entry, "Dark", true);
        try
        {
            window.Show();
            var rows = window.FindControl<StackPanel>("ColorFields")!;
            var temperature = rows.Children.Cast<Grid>().SelectMany(g => g.Children).OfType<TextBox>().Single(t => (int)t.Tag! == 6);
            temperature.Text = "#ABCDEF";
            Assert.That(window.Value!.Colors.Temperature, Is.EqualTo("#ABCDEF"));
            var original = window.Value.Colors;
            window.FindControl<ComboBox>("CopySource")!.SelectedItem = "Ocean";
            window.FindControl<Button>("CopyPalette")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.That(window.Value.Colors.Temperature, Is.EqualTo("#B779FF"));
            window.FindControl<Button>("UndoCopy")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.That(window.Value.Colors, Is.EqualTo(original));
            Render(window, "palette-editor");
            window.Width = 500; window.Height = 620; Dispatcher.UIThread.RunJobs();
            var done = window.FindControl<Button>("UsePalette")!;
            var bottom = done.TranslatePoint(new Avalonia.Point(0, done.Bounds.Height), window)!.Value.Y;
            Assert.That(bottom, Is.LessThanOrEqualTo(window.ClientSize.Height));
            Render(window, "palette-editor-minimum");
        }
        finally { window.Close(); }
    }

    [AvaloniaTest]
    public void ClearingAndDeletingRequireConfirmationAndDeletingTheSelectedPaletteFallsBackToClassic()
    {
        var entry = CustomPaletteTests.Palette();
        SettingsValues? saved = null;
        var clears = 0;
        var confirm = false;
        var window = new SettingsWindow(new() { Palette = entry.Selection, CustomPalettes = [entry] }, [], SettingsSection.History, true,
            values => { saved = values; return Task.FromResult<string?>(null); },
            clearResourceTrends: () => { clears++; return Task.CompletedTask; });
        window.ConfirmPreferenceChange = (_, _) => Task.FromResult(confirm);
        try
        {
            window.Show();
            var clear = window.FindControl<Button>("ClearResourceTrends")!;
            clear.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.That(clears, Is.Zero);
            confirm = true;
            clear.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.That(clears, Is.EqualTo(1));
            Assert.That(window.FindControl<CheckBox>("KeepTrendsSetting")!.IsChecked, Is.True);
            window.FindControl<ListBox>("Sections")!.SelectedIndex = SettingsSection.Appearance;
            window.FindControl<TabControl>("AppearanceTabs")!.SelectedIndex = 2;
            var rows = window.FindControl<StackPanel>("PaletteRows")!;
            var actions = (StackPanel)((Grid)((Border)rows.Children[0]).Child!).Children[2];
            var more = (Button)actions.Children[1];
            var delete = more.ContextMenu!.Items.OfType<MenuItem>().Last();
            confirm = false;
            delete.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Assert.That(rows.Children, Has.Count.EqualTo(1));
            confirm = true;
            delete.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Assert.That(rows.Children, Is.Empty);
            Assert.That(window.FindControl<ComboBox>("PaletteChoice")!.SelectedItem, Is.EqualTo("Classic"));
            window.FindControl<Button>("SaveSettings")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.That(saved!.CustomPalettes, Is.Empty);
        }
        finally { window.Close(); }
    }

    private static void Render(Window window, string name)
    {
        Dispatcher.UIThread.RunJobs();
        var directory = Environment.GetEnvironmentVariable("MACMON_RENDER_OUTPUT");
        if (directory is null) return;
        Directory.CreateDirectory(directory);
        using var frame = window.CaptureRenderedFrame();
        frame!.Save(Path.Combine(directory, "preferences-" + name + ".png"), PngBitmapEncoderOptions.Default);
    }
}

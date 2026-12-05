using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.NUnit;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Layout;
using Avalonia.Threading;
using Avalonia.VisualTree;
using MacMon;
using NUnit.Framework;

namespace MonCore.MacOS.Tests;

public sealed class ButtonLayoutTests
{
    [AvaloniaTest]
    public void SectionArrowsTrackRenderedCollapseStateAcrossRepeatedClicks()
    {
        var main = new MainWindow();
        main.FindControl<Grid>("MainLayout")!.IsVisible = true;
        main.FindControl<CompactView>("CompactPanel")!.IsVisible = false;
        var shell = main.Content; main.Content = null;
        var host = new Window { Width = 1000, Height = 900, Content = shell };
        try
        {
            host.Show(); Dispatcher.UIThread.RunJobs();
            var chartButton = main.FindControl<Button>("ToggleChartPanel")!;
            var activityButton = main.FindControl<Button>("ToggleActivityPanel")!;
            Assert.That(chartButton.TranslatePoint(new Point(chartButton.Bounds.Width, 0), host)!.Value.X,
                Is.EqualTo(activityButton.TranslatePoint(new Point(activityButton.Bounds.Width, 0), host)!.Value.X).Within(1),
                "Chart and activity chevrons share the same trailing inset");
            foreach (var name in new[] { "ToggleChartPanel", "ToggleActivityPanel" })
            {
                var button = main.FindControl<Button>(name)!;
                var arrow = button.GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Path>().Single();
                var expanded = name == "ToggleActivityPanel" ? "ChevronDown" : "ChevronUp";
                var collapsed = name == "ToggleActivityPanel" ? "ChevronUp" : "ChevronDown";
                Assert.That(arrow.Data, Is.SameAs(ButtonIcon.GeometryFor(expanded)));
                for (var click = 0; click < 4; click++)
                {
                    button.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                    Dispatcher.UIThread.RunJobs();
                    Assert.That(arrow.Data, Is.SameAs(ButtonIcon.GeometryFor(click % 2 == 0 ? collapsed : expanded)));
                    Assert.That(button.IsEffectivelyVisible, Is.True, "The section can always be reopened");
                }
            }
        }
        finally { host.Close(); }
    }

    [AvaloniaTest]
    public void ButtonFeedbackKeepsGeometryStableAndSelectedChipsReadableAcrossThemes()
    {
        Button[] buttons = [new Button { Content = "Properties", Width = 160, Height = 40 },
            new ToggleButton { Content = "Always on top", Width = 160, Height = 40, Classes = { "titleAction" }, IsChecked = true }];
        var window = new Window { Width = 240, Height = 100 };
        var output = Environment.GetEnvironmentVariable("MACMON_RENDER_OUTPUT");
        try
        {
            window.Show();
            foreach (var button in buttons)
            foreach (var theme in Appearance.Themes.Where(t => t != "System"))
            {
                ((App)Application.Current!).ApplyAppearance(theme, "Classic");
                window.Content = button;
                if (button is ToggleButton toggle) toggle.IsChecked = true;
                button.IsEnabled = true; Dispatcher.UIThread.RunJobs();
                var body = button.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "ButtonBody");
                var bounds = button.Bounds;
                var point = button.TranslatePoint(new Point(button.Bounds.Width / 2, button.Bounds.Height / 2), window)!.Value;
                window.MouseMove(point); Dispatcher.UIThread.RunJobs();
                Assert.That(body.BorderBrush, Is.EqualTo(Application.Current.Resources["MacAccentBrush"]), theme);
                button.Focus(NavigationMethod.Tab); Dispatcher.UIThread.RunJobs();
                Assert.That(body.BorderThickness, Is.EqualTo(new Thickness(2)), theme);
                Assert.That(button.Bounds, Is.EqualTo(bounds), "Focus must not move neighboring controls");
                var content = button.GetVisualDescendants().OfType<Avalonia.Controls.Presenters.ContentPresenter>().Single(c => c.Name == "PART_ContentPresenter");
                Assert.That(content.BorderThickness, Is.EqualTo(default(Thickness)), "Only the outer button border draws focus");
                Assert.That(((ISolidColorBrush)content.Background!).Color.A, Is.Zero, "Hover feedback belongs to the outer button, not an inset content box.");
                if (output is not null)
                {
                    Directory.CreateDirectory(output);
                    using var frame = window.CaptureRenderedFrame();
                    frame!.Save(Path.Combine(output, $"button-hover-{button.GetType().Name}-{theme}.png"), PngBitmapEncoderOptions.Default);
                }
                window.MouseDown(point, MouseButton.Left); Dispatcher.UIThread.RunJobs();
                Assert.That(((ISolidColorBrush)content.Background!).Color.A, Is.Zero, "Pressed feedback must not paint an inset content box.");
                window.MouseUp(point, MouseButton.Left); Dispatcher.UIThread.RunJobs();
                button.IsEnabled = false; Dispatcher.UIThread.RunJobs();
                Assert.That(body.Opacity, Is.EqualTo(0.45));
                Assert.That(((ISolidColorBrush)content.Background!).Color.A, Is.Zero, "Disabled buttons must not paint an inset content box.");
                var text = ((ISolidColorBrush)Application.Current.Resources["MacChipSelectedTextBrush"]!).Color;
                var fill = ((ISolidColorBrush)Application.Current.Resources["MacSegmentSelectedBrush"]!).Color;
                Assert.That(Appearance.Contrast(text, fill), Is.GreaterThanOrEqualTo(4.5), theme);
            }
        }
        finally { window.Close(); }
    }

    [AvaloniaTest]
    public void ActualShellUsesWinMonMappingsAndKeepsExcludedControlsTextOnly()
    {
        var main = new MainWindow();
        main.FindControl<Grid>("MainLayout")!.IsVisible = true;
        main.FindControl<TabControl>("DataTabs")!.SelectedIndex = 0;
        main.FindControl<CompactView>("CompactPanel")!.IsVisible = false;
        main.FindControl<WrapPanel>("ProcessActionsPanel")!.IsVisible = true;
        var shell = main.Content; main.Content = null;
        var window = new Window { Width = 1000, Height = 900, Content = shell };
        try
        {
            CaptureToolbar.Update(main.FindControl<Button>("AutomaticCaptures")!, true, 0);
            window.Show(); Dispatcher.UIThread.RunJobs();
            foreach (var (name, kind) in new[] { ("OpenHistory", "History"), ("ChartViewButton", "Pause"),
                ("MoreProcessActions", "More"), ("EndProcess", "Cancel") })
            {
                var button = main.FindControl<Button>(name)!;
                var icon = button.GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Path>().Single(p => p.Data is not null);
                Assert.That(icon.Data, Is.SameAs(ButtonIcon.GeometryFor(kind)), name);
                Assert.That(icon.Width, Is.EqualTo(16), name);
                Assert.That(icon.StrokeLineCap, Is.EqualTo(Avalonia.Media.PenLineCap.Round));
                Assert.That(icon.StrokeJoin, Is.EqualTo(Avalonia.Media.PenLineJoin.Round));
            }
            Assert.That(main.FindControl<Button>("AutomaticCaptures")!.GetVisualDescendants()
                .OfType<Avalonia.Controls.Shapes.Path>().Single().Data, Is.SameAs(ButtonIcon.ChevronDownGeometry));
            foreach (var name in new[] { "Range2", "Range10", "Range30", "Range60", "IndividualProcesses", "GroupProcesses", "ProcessCpuHeader" })
                Assert.That(main.FindControl<Button>(name)!.GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Path>().Any(), Is.False, name);
            var collapse = main.FindControl<ToggleButton>("ShowProcessActions")!;
            collapse.IsChecked = false; Dispatcher.UIThread.RunJobs();
            Assert.That(ButtonIcon.GetData(collapse), Is.SameAs(ButtonIcon.GeometryFor("ChevronUp")));
            collapse.IsChecked = true; Dispatcher.UIThread.RunJobs();
            Assert.That(ButtonIcon.GetData(collapse), Is.SameAs(ButtonIcon.GeometryFor("ChevronDown")));
            var export = new ExportDialog();
            Assert.That(ButtonIcon.GetKind(export.FindControl<Button>("ExportCsv")!), Is.EqualTo("Save"));
            export.Close();
        }
        finally { window.Close(); }
    }

    [AvaloniaTest]
    public void RowPinsUseThemeAccentAndMutedOutlineAcrossThemeAndSelectionChanges()
    {
        var app = (App)Application.Current!;
        var pin = new Button { Content = "★", Classes = { "rowPin" } };
        var item = new ListBoxItem { Content = pin };
        var window = new Window { Content = new ListBox { ItemsSource = new[] { item } }, Width = 200, Height = 100 };
        try
        {
            window.Show();
            foreach (var theme in new[] { "Dark", "Light", "SmokedSapphire", "EvergreenInstrument" })
            {
                app.ApplyAppearance(theme, "Classic");
                foreach (var selected in new[] { false, true })
                {
                    item.IsSelected = selected;
                    pin.Content = "★"; Dispatcher.UIThread.RunJobs();
                    var filled = pin.GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Path>().Single();
                    Assert.That(filled.Data, Is.SameAs(ButtonIcon.GeometryFor("PinFilled")));
                    var accent = ((ISolidColorBrush)app.Resources["MacAccentBrush"]!).Color;
                    Assert.That(((ISolidColorBrush)filled.Stroke!).Color, Is.EqualTo(accent), theme);
                    Assert.That(((ISolidColorBrush)filled.Fill!).Color, Is.EqualTo(accent), theme);
                    pin.Content = "☆"; Dispatcher.UIThread.RunJobs();
                    var outline = pin.GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Path>().Single();
                    Assert.That(outline.Data, Is.SameAs(ButtonIcon.GeometryFor("Pin")));
                    Assert.That(outline.Fill, Is.Null);
                    Assert.That(((ISolidColorBrush)outline.Stroke!).Color,
                        Is.EqualTo(((ISolidColorBrush)app.Resources["MacMutedBrush"]!).Color), theme);
                    pin.Content = "★"; Dispatcher.UIThread.RunJobs();
                }
            }
        }
        finally { window.Close(); app.ApplyAppearance("Dark", "Classic"); }
    }

    [AvaloniaTest]
    public void IconsAndCaptionsStayCenteredAcrossActionsChipsAndLanguageChanges()
    {
        var save = new Button { Name = "SaveSettings", Height = 44, [!Button.ContentProperty] = UiText.Bind("Save") };
        var chip = new RadioButton { Name = "Range30", Content = "30m", Classes = { "chip" }, IsChecked = true, Height = 36 };
        var group = new RadioButton { Name = "GroupProcesses", Content = "Grouped", Classes = { "chip" }, GroupName = "Grouping", IsChecked = true, Height = 36 };
        var toggle = new ToggleButton { Name = "ShowProcessActions", Content = "Actions", Height = 42 };
        var disabled = new Button { Name = "CopyDetails", Content = "Copy details", IsEnabled = false, Height = 40 };
        var title = new Button { Name = "OpenInfo", Height = 38,
            Content = new TitleButtonContentExtension("Info", "Info").ProvideValue(null!) };
        ButtonIcon.SetKind(save, "Save"); ButtonIcon.SetKind(toggle, "More"); ButtonIcon.SetKind(disabled, "Copy");
        var window = new Window { Width = 500, Height = 300,
            Content = new StackPanel { Children = { save, chip, group, toggle, disabled, title } } };
        try
        {
            window.Show();
            foreach (var language in LocalizationTests.SupportedLanguages)
            {
                UiText.Apply(language); Dispatcher.UIThread.RunJobs();
                Assert.That(save.Content, Is.EqualTo(UiText.Get("Save")));
                foreach (var button in new Button[] { save, chip, group, toggle, disabled, title })
                {
                    var icons = button.GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Path>().Where(p => p.Data is not null).ToArray();
                    Assert.That(icons.Length, Is.EqualTo(button == chip || button == group ? 0 : 1), button.Name);
                    var text = button.GetVisualDescendants().OfType<TextBlock>().Single(t => !string.IsNullOrEmpty(t.Text));
                    Assert.That(button.VerticalContentAlignment, Is.EqualTo(VerticalAlignment.Center));
                    foreach (var element in icons.Cast<Control>().Append(text))
                    {
                        var center = element.TranslatePoint(new Point(element.Bounds.Width / 2, element.Bounds.Height / 2), button)!.Value;
                        Assert.That(center.Y, Is.EqualTo(button.Bounds.Height / 2).Within(1), button.Name);
                    }
                }
            }
            toggle.Content = "Changed action"; Dispatcher.UIThread.RunJobs();
            Assert.That(toggle.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == "Changed action"), Is.True);
            Assert.That(disabled.IsEnabled, Is.False);
        }
        finally { window.Close(); UiText.Apply("en"); }
    }
}

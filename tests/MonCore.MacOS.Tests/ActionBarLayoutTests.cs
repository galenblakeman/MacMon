using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media.Imaging;
using Avalonia.Headless.NUnit;
using Avalonia.Threading;
using MacMon;
using NUnit.Framework;

namespace MonCore.MacOS.Tests;

public sealed class ActionBarLayoutTests
{
    [AvaloniaTest]
    public async Task TabSelectionTextTruncatesWithoutDisplacingLocalizedActions()
    {
        var main = new MainWindow();
        // This test supplies layout text; native inventory refreshes must not replace it.
        await main.FindControl<LaunchdView>("JobsView")!.Stop();
        main.FindControl<Grid>("MainLayout")!.IsVisible = true;
        main.FindControl<CompactView>("CompactPanel")!.IsVisible = false;
        main.FindControl<TabControl>("DataTabs")!.SelectedIndex = 3;
        var shell = main.Content; main.Content = null;
        var window = new Window { Content = shell, Width = 800, Height = 800 };
        var output = Environment.GetEnvironmentVariable("MACMON_RENDER_OUTPUT");
        try
        {
            window.Show();
            foreach (var tab in new[] { 3, 2, 0, 1 })
            {
                main.FindControl<TabControl>("DataTabs")!.SelectedIndex = tab;
                var view = tab switch { 1 => (Control)main.FindControl<LaunchdView>("JobsView")!,
                    2 => main.FindControl<ConnectionsView>("ConnectionsPanel")!, _ => main };
                var prefix = tab switch { 0 => "Process", 1 => "Job", 2 => "Connection", _ => "Usage" };
                var title = view.FindControl<TextBlock>(prefix + "SelectionName")!;
                title.Text = "Example application";
                if (tab is 0 or 3) main.FindControl<Image>(tab == 0 ? "SelectionIcon" : "UsageSelectionIcon")!.IsVisible = true;
                view.FindControl<Avalonia.Controls.Primitives.ToggleButton>("Show" + prefix + "Actions")!.IsChecked = true;
                if (tab is 2 or 3) Assert.That(view.FindControl<Button>(prefix + "ShowProcesses"), Is.Null);
                var path = view.FindControl<TextBlock>(tab switch { 0 => "SelectionLabel", 1 => "JobScope", 2 => "ConnectionSelectionPath", _ => "UsageSelection" })!;
                var actions = view.FindControl<WrapPanel>(prefix + "ActionsPanel")!;
                var layout = (ActionBarLayout)actions.Parent!;
                foreach (var language in LocalizationTests.SupportedLanguages)
                foreach (var width in new[] { 800, 1200 })
                {
                    UiText.Apply(language); window.Width = width;
                    actions.IsVisible = true;
                    title.Text = tab is 0 or 1 ? new string('W', 200) : "Example application";
                    path.Text = "/Applications/Example.app/Contents/MacOS/Example";
                    Dispatcher.UIThread.RunJobs(); window.UpdateLayout();
                    var actionsBefore = actions.Bounds;
                    if (tab is 0 or 1) title.Text = new string('W', 200);
                    path.Text = "/Applications/" + string.Concat(Enumerable.Repeat("Very long application folder/", 20)) + "Example";
                    ToolTip.SetTip(path, path.Text);
                    Dispatcher.UIThread.RunJobs(); window.UpdateLayout();
                    Assert.That(actions.Bounds, Is.EqualTo(actionsBefore), language);
                    Assert.That(path.TextLayout.TextLines.Single().HasCollapsed, Is.True, language);
                    Assert.That(path.TextLayout.Width, Is.LessThanOrEqualTo(path.Bounds.Width + 1));
                    Assert.That(actions.Bounds.Right, Is.LessThanOrEqualTo(layout.Bounds.Width + 1));
                    if (tab is 0 or 1)
                    {
                        Assert.That(Grid.GetRow(actions), Is.Zero);
                        Assert.That(actions.Children.Where(child => child.IsVisible).Select(child => child.Bounds.Center.Y).Distinct().Count(), Is.EqualTo(1));
                        Assert.That(title.TextLayout.TextLines.Single().HasCollapsed, Is.True, $"{prefix}/{language}/{width}: {title.Text}");
                        Assert.That(title.TextLayout.Width, Is.LessThanOrEqualTo(title.Bounds.Width + 1));
                    }
                    if (Grid.GetRow(actions) == 0)
                        Assert.That(path.TranslatePoint(new(path.Bounds.Width, 0), layout)!.Value.X, Is.LessThanOrEqualTo(actions.Bounds.Left));
                    if (output is not null)
                    {
                        Directory.CreateDirectory(output);
                        using var frame = window.CaptureRenderedFrame();
                        frame!.Save(Path.Combine(output, $"{prefix.ToLowerInvariant()}-actions-{language}-{width}.png"), PngBitmapEncoderOptions.Default);
                    }
                }
            }
        }
        finally { window.Close(); UiText.Apply("en"); }
    }

    [AvaloniaTest]
    public void ActionsMoveBelowIdentityWhenNarrowAndRespondToSelectionVisibility()
    {
        var identity = new TextBlock { Text = "Selected process", MinHeight = 40 };
        var actions = new WrapPanel { Children = { new Button { Content = "Properties", Width = 120 }, new Button { Content = "Copy details", Width = 120 } }, IsVisible = false };
        var panel = new ActionBarLayout { Children = { identity, actions } };
        var window = new Window { Width = 400, Height = 180, Content = panel };
        try
        {
            window.Show(); Dispatcher.UIThread.RunJobs();
            actions.IsVisible = true; Dispatcher.UIThread.RunJobs();
            Assert.That(Grid.GetRow(actions), Is.EqualTo(1));
            Assert.That(actions.Bounds.Y, Is.GreaterThanOrEqualTo(identity.Bounds.Bottom));
            window.Width = 800; Dispatcher.UIThread.RunJobs();
            Assert.That(Grid.GetRow(actions), Is.Zero);
            Assert.That(actions.Bounds.X, Is.GreaterThanOrEqualTo(identity.Bounds.Right));
            Assert.That(actions.Bounds.Right, Is.LessThanOrEqualTo(panel.Bounds.Width));
        }
        finally { window.Close(); }
    }

    [AvaloniaTest]
    public void TitleBackgroundCoversInsetsAndCompactViewForEveryFinish()
    {
        var main = new MainWindow();
        var shell = main.Content; main.Content = null;
        var window = new Window { Width = 800, Height = 760, Content = shell };
        try
        {
            window.Show();
            foreach (var theme in Appearance.Themes)
            foreach (var compact in new[] { false, true })
            {
                ((App)Avalonia.Application.Current!).ApplyAppearance(theme, "Classic");
                main.FindControl<Grid>("MainLayout")!.IsVisible = !compact;
                main.FindControl<CompactView>("CompactPanel")!.IsVisible = compact;
                Dispatcher.UIThread.RunJobs();
                var background = main.FindControl<Border>("TitleBackground")!;
                Assert.That(background.Bounds, Is.EqualTo(new Rect(0, 0, 800, 36)), theme);
                Assert.That(background.Background, Is.EqualTo(Avalonia.Application.Current.Resources["MacChromeSurfaceBrush"]));
            }
        }
        finally { window.Close(); }
    }
}

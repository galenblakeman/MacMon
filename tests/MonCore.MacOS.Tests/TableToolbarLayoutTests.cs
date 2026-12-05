using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Headless.NUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using MacMon;
using NUnit.Framework;

namespace MonCore.MacOS.Tests;

public sealed class TableToolbarLayoutTests
{
    [AvaloniaTest]
    public void SearchFillsEachToolbarAndTrailingControlsStayRightAnchoredAcrossResizes()
    {
        var main = new MainWindow();
        main.FindControl<Grid>("MainLayout")!.IsVisible = true;
        main.FindControl<CompactView>("CompactPanel")!.IsVisible = false;
        var shell = (Control)main.Content!; main.Content = null;
        var window = new Window { Width = 1100, Height = 800, Content = shell };
        try
        {
            window.Show();
            foreach (var language in LocalizationTests.SupportedLanguages)
            foreach (var tab in new[] { 0, 1, 2, 3 })
            {
                UiText.Apply(language);
                main.FindControl<TabControl>("DataTabs")!.SelectedIndex = tab;
                Dispatcher.UIThread.RunJobs();
                var search = (TextBox)main.FindControl<ContentControl>("ActivitySearchHost")!.Content!;
                var limit = (ComboBox)main.FindControl<ContentControl>("ActivityLimitHost")!.Content!;
                limit.SelectedItem = limit.Items.OfType<RowLimitChoice>().Single(choice => choice.Count == 50);
                foreach (var width in new[] { 800, 1100, 1400, 800 })
                {
                    window.Width = width; Dispatcher.UIThread.RunJobs();
                    foreach (var header in main.FindControl<TabControl>("DataTabs")!.GetVisualDescendants().OfType<TabItem>())
                        Assert.That(header.TranslatePoint(default, window)!.Value.X, Is.GreaterThanOrEqualTo(0));
                    Assert.That(search.Bounds.Width, Is.GreaterThanOrEqualTo(search.MinWidth));
                    var searchRect = search.TranslatePoint(default, window)!.Value;
                    var limitRect = limit.TranslatePoint(default, window)!.Value;
                    Assert.That(searchRect.Y, Is.EqualTo(limitRect.Y).Within(4));
                    Assert.That(searchRect.X, Is.GreaterThan(limitRect.X + limit.Bounds.Width));
                    Assert.That(searchRect.X + search.Bounds.Width, Is.LessThanOrEqualTo(width));
                    var fittedWidth = search.Bounds.Width;
                    search.Text = new string('p', 200); Dispatcher.UIThread.RunJobs();
                    Assert.That(search.Bounds.Width, Is.EqualTo(fittedWidth).Within(1), "Long queries stay inside the shared header");
                    search.Text = "";
                }
            }
        }
        finally { window.Close(); UiText.Apply("en"); }
    }
}

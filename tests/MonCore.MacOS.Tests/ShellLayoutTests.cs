using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Headless;
using Avalonia.Headless.NUnit;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using MacMon;
using NUnit.Framework;

namespace MonCore.MacOS.Tests;

public sealed class ShellLayoutTests
{
    [AvaloniaTest]
    public void SharedHeaderCarriesSearchAndLimitAcrossEveryTab()
    {
        var main = new MainWindow();
        var tabs = main.FindControl<TabControl>("DataTabs")!;
        var searchHost = main.FindControl<ContentControl>("ActivitySearchHost")!;
        var limitHost = main.FindControl<ContentControl>("ActivityLimitHost")!;
        var names = new[] { "ProcessSearchBox", "JobSearch", "ConnectionSearch", "UsageSearch" };
        for (var index = 0; index < 4; index++)
        {
            tabs.SelectedIndex = index;
            var search = (TextBox)searchHost.Content!;
            Assert.That(search.Name, Is.EqualTo(names[index]));
            var limit = (ComboBox)limitHost.Content!;
            Assert.That(limit.Items.OfType<RowLimitChoice>().Select(choice => choice.Count),
                Is.EqualTo(new[] { 5, 10, 15, 20, 50, 0 }), "Match WinMon's Top selector order");
            Assert.That(limit.Items[0]!.ToString(), Is.EqualTo(UiText.Format("Top {0}", 5)));
            Assert.That(limit.Items[^1]!.ToString(), Is.EqualTo(UiText.Get("All")));
            search.Text = "query-" + index;
            limit.SelectedIndex = index;
            Dispatcher.UIThread.RunJobs();
            for (var other = 0; other < 4; other++)
            {
                tabs.SelectedIndex = other;
                Assert.That(((TextBox)searchHost.Content!).Text, Is.EqualTo("query-" + index));
                Assert.That(((ComboBox)limitHost.Content!).SelectedIndex, Is.EqualTo(index));
            }
        }
        for (var index = 0; index < 4; index++)
        {
            tabs.SelectedIndex = index;
            Assert.That(((TextBox)searchHost.Content!).Text, Is.EqualTo("query-3"));
            Assert.That(((ComboBox)limitHost.Content!).SelectedIndex, Is.EqualTo(3));
        }
        main.FindControl<TextBox>("ProcessSearchBox")!.Text = "first";
        main.FindControl<TextBox>("UsageSearch")!.Text = "latest";
        Dispatcher.UIThread.RunJobs();
        for (var index = 0; index < 4; index++)
        {
            tabs.SelectedIndex = index;
            Assert.That(((TextBox)searchHost.Content!).Text, Is.EqualTo("latest"), "Queued filter events cannot restore an earlier query");
        }
        var activeSearch = (TextBox)searchHost.Content!;
        ((Button)activeSearch.InnerRightContent!).RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
        for (var index = 0; index < 4; index++)
        {
            tabs.SelectedIndex = index;
            Assert.That(((TextBox)searchHost.Content!).Text, Is.Empty);
        }
        var saved = (MacPreferences)typeof(MainWindow).GetMethod("PreferencesSnapshot", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(main, null)!;
        Assert.That(new[] { saved.ProcessLimit, saved.JobLimit, saved.ConnectionLimit, saved.UsageLimit }, Is.All.EqualTo(20));
    }

    [AvaloniaTest]
    public void LegacyProfilesRestoreOneTopLimitEvenWhenStartingOnAnotherTab()
    {
        var previous = MacPaths.DiagnosticAppSupport;
        var directory = Path.Combine(Path.GetTempPath(), "macmon-shared-filters-" + Guid.NewGuid());
        try
        {
            Directory.CreateDirectory(directory); MacPaths.DiagnosticAppSupport = directory;
            MacPreferenceStore.Save(Path.Combine(directory, "settings.json"), new MacPreferences
            { ProcessLimit = 15, JobLimit = 5, ConnectionLimit = 10, UsageLimit = 50, DataTab = 2 });
            var main = new MainWindow();
            var tabs = main.FindControl<TabControl>("DataTabs")!;
            Assert.That(tabs.SelectedIndex, Is.EqualTo(2));
            foreach (var index in new[] { 2, 3, 1, 0 })
            {
                tabs.SelectedIndex = index;
                var limit = (ComboBox)main.FindControl<ContentControl>("ActivityLimitHost")!.Content!;
                Assert.That(((RowLimitChoice)limit.SelectedItem!).Count, Is.EqualTo(15));
            }
        }
        finally
        {
            MacPaths.DiagnosticAppSupport = previous;
            Directory.Delete(directory, true);
        }
    }

    [AvaloniaTest]
    public void FocusAndVisibilityControlsStayConsistentWhenMetricsAreHidden()
    {
        var main = new MainWindow();
        var mode = main.FindControl<ComboBox>("ChartModeBox")!;
        var chart = main.FindControl<CpuChart>("Chart")!;
        foreach (var name in new[] { "CpuGauge", "MemoryGauge", "NetworkGauge", "StorageGauge", "GpuGauge", "SecondDiskGauge" })
            main.FindControl<ResourceGauge>(name)!.SeriesToggle.IsChecked = false;
        Assert.That(chart.VisibleMetrics, Is.Zero);
        Assert.That(mode.Items[3]!.ToString(), Is.EqualTo(UiText.Get("Logical processors")));
        mode.SelectedIndex = 7; // Focus · Network follows Logical processors.
        Assert.That(chart.VisibleMetrics, Is.EqualTo(4));
        Assert.That(chart.FocusMetric, Is.EqualTo(2));
        Assert.That(chart.Mode, Is.EqualTo(ResourceChartMode.Focus));
        main.FindControl<ResourceGauge>("StorageGauge")!.SeriesToggle.IsChecked = true;
        main.FindControl<ResourceGauge>("NetworkGauge")!.SeriesToggle.IsChecked = false;
        Assert.That(chart.FocusMetric, Is.EqualTo(2), "The focused resource cannot be unchecked");
        Assert.That(mode.SelectedIndex, Is.EqualTo(7));
        Assert.That(chart.VisibleMetrics, Is.EqualTo(12));
        Assert.That(main.FindControl<ResourceGauge>("NetworkGauge")!.SeriesToggle.IsChecked, Is.True);
        Assert.That(main.FindControl<ResourceGauge>("NetworkGauge")!.SeriesToggle.IsEnabled, Is.False);
    }

    [AvaloniaTest]
    public void TimeChipsAndReorderedTabSummariesMatchTheirViews()
    {
        var main = new MainWindow();
        Assert.That(main.FindControl<Button>("AppActionsButton"), Is.Null, "The chart header has no application More menu");
        var chart = main.FindControl<CpuChart>("Chart")!;
        main.FindControl<RadioButton>("Range30")!.IsChecked = true;
        Assert.That(chart.RangeSeconds, Is.EqualTo(1800));
        Assert.That(main.FindControl<RadioButton>("Range2")!.IsChecked, Is.False);
        var tabs = main.FindControl<TabControl>("DataTabs")!;
        Assert.That(tabs.Items.OfType<TabItem>().Select(t => t.Header?.ToString()), Is.EqualTo(new[] { "Processes", "Jobs", "Connections", "Usage", "Startup" }.Select(UiText.Get)));
        foreach (var index in new[] { 0, 1, 2, 3, 4 })
        {
            tabs.SelectedIndex = index;
            Assert.That(main.FindControl<TextBlock>("ProcessCountLabel")!.IsVisible, Is.EqualTo(index == 0));
            Assert.That(main.FindControl<TextBlock>("JobSummary")!.IsVisible, Is.EqualTo(index == 1));
            Assert.That(main.FindControl<TextBlock>("UsageStatus")!.IsVisible, Is.EqualTo(index == 3));
            Assert.That(main.FindControl<TextBlock>("StartupSummary")!.IsVisible, Is.EqualTo(index == 4));
        }
    }

    [AvaloniaTest]
    public void AutomaticCapturePopupOpensFromActualInput()
    {
        var main = new MainWindow();
        main.FindControl<Grid>("MainLayout")!.IsVisible = true;
        main.FindControl<CompactView>("CompactPanel")!.IsVisible = false;
        var shell = main.Content; main.Content = null;
        var window = new Window { Width = 800, Height = 900, Content = shell };
        CaptureToolbar.Update(main.FindControl<Button>("AutomaticCaptures")!, true, 0);
        window.Show(); Dispatcher.UIThread.RunJobs();
        if (Environment.GetEnvironmentVariable("MACMON_RENDER_OUTPUT") is { } chartOutput)
        {
            var choice = main.FindControl<ComboBox>("ChartModeBox")!;
            choice.IsDropDownOpen = true; Dispatcher.UIThread.RunJobs();
            if (choice.ContainerFromIndex(3) is { } logical && TopLevel.GetTopLevel(logical) is { } popup)
            {
                Directory.CreateDirectory(chartOutput);
                using var frame = popup.CaptureRenderedFrame();
                frame!.Save(Path.Combine(chartOutput, "chart-mode-dropdown.png"), PngBitmapEncoderOptions.Default);
            }
            choice.IsDropDownOpen = false; Dispatcher.UIThread.RunJobs();
        }
        foreach (var name in new[] { "AutomaticCaptures", "ToggleChartControls" })
        {
            var button = main.FindControl<Button>(name)!;
            var point = button.TranslatePoint(new Point(button.Bounds.Width / 2, button.Bounds.Height / 2), window)!.Value;
            window.MouseDown(point, MouseButton.Left); window.MouseUp(point, MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
            if (name == "AutomaticCaptures")
            {
                var menu = button.ContextMenu!;
                Assert.That(menu.IsOpen, Is.True);
                Assert.That(menu.Items.OfType<MenuItem>().Count(), Is.EqualTo(4));
                if (Environment.GetEnvironmentVariable("MACMON_RENDER_OUTPUT") is { } output)
                {
                    using var frame = TopLevel.GetTopLevel(menu)!.CaptureRenderedFrame();
                    frame!.Save(Path.Combine(output, "auto-captures-empty-menu.png"), PngBitmapEncoderOptions.Default);
                }
                menu.Close(); Assert.That(menu.IsOpen, Is.False);
                continue;
            }
            Assert.That(button.Flyout!.IsOpen, Is.True, name);
            if (name == "ToggleChartControls")
                Assert.That(ToolTip.GetIsOpen(main.FindControl<ResourceGauge>("CpuGauge")!.SeriesToggle), Is.False,
                    "Opening resource configuration must not display CPU details on automatic focus");
            var flyout = (Flyout)button.Flyout;
            Assert.That(((Control)flyout.Content!).GetVisualDescendants().OfType<Button>().Any(), Is.True);
            button.Flyout.Hide();
            Assert.That(button.Flyout.IsOpen, Is.False);
        }
        window.Close();
    }

    [AvaloniaTest]
    public void FullShellKeepsOptionalCardsAndDataPaneAtSupportedSizes()
    {
        var app = (App)Application.Current!;
        var output = Environment.GetEnvironmentVariable("MACMON_RENDER_OUTPUT");
        if (output is not null) Directory.CreateDirectory(output);
        foreach (var size in new[] { new Size(800, 760), new Size(1000, 900) })
        foreach (var theme in new[] { "Light", "Dark" })
        foreach (var secondDisk in new[] { false, true })
        {
            app.ApplyAppearance(theme, "Classic", "Bowl");
            // Host the initialized shell without opening the collector-owning main window.
            var main = new MainWindow();
            app.ApplyAppearance(theme, "Classic", "Bowl");
            main.FindControl<TabControl>("DataTabs")!.SelectedIndex = 0;
            main.FindControl<Border>("SecondDiskCard")!.IsVisible = secondDisk;
            main.FindControl<Avalonia.Controls.Primitives.UniformGrid>("ResourceCards")!.Columns = secondDisk ? 6 : 5;
            var history = ResourceChartTests.Samples();
            main.FindControl<CpuChart>("Chart")!.Update(history);
            var peaks = new ResourceGaugeHistory(); foreach (var sample in history) peaks.Observe(sample);
            foreach (var (name, metric) in new[] { ("CpuGauge", 0), ("MemoryGauge", 1), ("NetworkGauge", 2), ("StorageGauge", 3) })
                main.FindControl<ResourceGauge>(name)!.Update(peaks.Readings[metric], metric == 1 ? "8.0 / 16.0 GiB" : metric == 0 ? "Machine capacity" : "Read + write · receive + send");
            main.FindControl<TextBlock>("ProcessCountLabel")!.Text = "Processes 850 · observed threads 4,816";
            var shell = main.Content;
            main.Content = null;
            main.FindControl<Grid>("MainLayout")!.IsVisible = true;
            main.FindControl<CompactView>("CompactPanel")!.IsVisible = false;
            var window = new Window { Width = size.Width, Height = size.Height, Content = shell };
            window.Show();
            Dispatcher.UIThread.RunJobs();
            var gauges = window.GetVisualDescendants().OfType<ResourceGauge>().Where(g => !g.IsCompact && g.IsEffectivelyVisible).ToArray();
            Assert.That(gauges, Has.Length.EqualTo(secondDisk ? 6 : 5));
            Assert.That(gauges.Select(g => g.TranslatePoint(default, window)!.Value.Y).Distinct().Count(), Is.EqualTo(1), string.Join("; ", gauges.Select(g => $"{g.Title}: {g.TranslatePoint(default, window)} {g.Bounds}")));
            var tabs = window.GetVisualDescendants().OfType<TabControl>().Single();
            Assert.That(tabs.Bounds.Height, Is.GreaterThanOrEqualTo(276));
            foreach (var chart in window.GetVisualDescendants().OfType<CpuChart>())
            {
                Assert.That(chart.Bounds.Width, Is.GreaterThan(200));
                Assert.That(chart.Bounds.Height, Is.GreaterThan(60));
            }
            using var frame = window.CaptureRenderedFrame();
            Assert.That(frame, Is.Not.Null);
            if (output is not null) frame!.Save(Path.Combine(output, $"shell-{size.Width}-{theme}{(secondDisk ? "-disk2" : "")}.png"), PngBitmapEncoderOptions.Default);
            window.Close();
        }
        app.ApplyAppearance("Dark", "Classic", "Bowl");
    }
}

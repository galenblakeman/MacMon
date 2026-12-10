using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.NUnit;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using MacMon;
using NUnit.Framework;

namespace MonCore.MacOS.Tests;

public sealed class ChartReadabilityTests
{
    [AvaloniaTest]
    public void ChartGuttersMatchWinMonAndFitFullLaneRangesInEveryLanguage()
    {
        var chart = new CpuChart { VisibleMetrics = 63 };
        chart.Update(ResourceChartTests.Samples());
        var window = new Window { Width = 800, Height = 400, Content = chart };
        try
        {
            window.Show();
            foreach (var language in LocalizationTests.SupportedLanguages)
            foreach (var mode in Enum.GetValues<ResourceChartMode>())
            {
                UiText.Apply(language); chart.Mode = mode; Dispatcher.UIThread.RunJobs();
                if (mode == ResourceChartMode.LogicalProcessors)
                {
                    Assert.That(chart.Panels.Length, Is.EqualTo(chart.ProcessorCount));
                    continue;
                }
                if (mode == ResourceChartMode.Temperatures)
                {
                    Assert.That(chart.Panels.SelectMany(p => p.Metrics), Is.EquivalentTo(new[] { 0, 3, 4, 5 }));
                    Assert.That(chart.Panels.All(p => p.LabelWidth == 65), Is.True);
                    continue;
                }
                if (mode == ResourceChartMode.Overlay)
                {
                    Assert.That(chart.Panels.Single().LabelWidth, Is.EqualTo(39));
                    continue;
                }
                var metrics = ResourceCharts.Metrics(chart.VisibleMetrics);
                var labels = metrics.Select(i => UiText.Get(ResourceCharts.Names[i])).Concat(
                    mode == ResourceChartMode.Focus
                        ? ResourceCharts.AxisLabels(chart.FocusMetric, chart.Maximum(chart.FocusMetric))
                        : metrics.Select(i => ResourceCharts.Scale(i, chart.Maximum(i))));
                var width = Math.Ceiling(labels.Max(label => new FormattedText(label, CultureInfo.CurrentCulture,
                    FlowDirection.LeftToRight, new Typeface("Inter, Arial"), 12, Brushes.White).Width) + 10);
                Assert.That(chart.Panels.All(panel => panel.LabelWidth == width), Is.True, language + "/" + mode);
                Assert.That(chart.Panels.All(panel => ResourceCharts.Plot(panel).Width > 100), Is.True);
            }
        }
        finally { window.Close(); UiText.Apply("en"); }
    }

    [AvaloniaTest]
    public void LongNetworkAndDiskRangesFitTheSharedGutter()
    {
        var chart = new CpuChart { VisibleMetrics = 63 };
        var sample = ResourceChartTests.Samples()[^1];
        chart.Update([sample with { Resources = sample.Resources with
        {
            ReceiveBytesPerSecond = 154_250,
            DiskName = "disk0", DiskReadBytesPerSecond = 123_456_789,
            DiskWriteBytesPerSecond = 0, DiskResponseSeconds = .123
        } }]);
        var window = new Window { Width = 720, Height = 500, Content = chart };
        try
        {
            window.Show();
            foreach (var language in LocalizationTests.SupportedLanguages)
            foreach (var mode in new[] { ResourceChartMode.SmallMultiples, ResourceChartMode.Heatmap, ResourceChartMode.Focus })
            {
                UiText.Apply(language); chart.Mode = mode; chart.FocusMetric = 3;
                // Recompute the disk detail scales for the selected Focus metric.
                chart.Update([sample with { Resources = sample.Resources with
                {
                    ReceiveBytesPerSecond = 154_250, DiskName = "disk0",
                    DiskReadBytesPerSecond = 123_456_789, DiskWriteBytesPerSecond = 0, DiskResponseSeconds = .123
                } }]);
                Dispatcher.UIThread.RunJobs();
                var labels = mode == ResourceChartMode.Focus
                    ? new[] { "I/O", UiText.Get("Latency"), "0–200 MB/s", "0–200 ms" }
                    : ResourceCharts.Metrics(63).Select(i => ResourceCharts.Scale(i, chart.Maximum(i)));
                foreach (var label in labels)
                {
                    var width = new FormattedText(label, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                        new Typeface("Inter, Arial"), 12, Brushes.White).Width;
                    Assert.That(chart.Panels.All(p => p.LabelWidth - 8 - width >= 2), Is.True, language + "/" + mode + "/" + label);
                }
            }
        }
        finally { window.Close(); UiText.Apply("en"); }
    }

    [Test]
    public void TemperatureTicksUseRoundedStepsAndAvoidCrowding()
    {
        Assert.That(ResourceCharts.TemperatureTicks(30, 100, 300), Is.EqualTo(new double[] { 100, 30, 50, 70, 90 }));
        var ticks = ResourceCharts.TemperatureTicks(0, 150, 60).Order().ToArray();
        Assert.That(ticks.First(), Is.Zero);
        Assert.That(ticks.Last(), Is.EqualTo(150));
        Assert.That(ticks.Zip(ticks.Skip(1), (a, b) => (b - a) * 60 / 150).All(spacing => spacing >= 18), Is.True);
        Assert.That(ResourceCharts.TemperatureTicks(0, 100, 10), Is.EqualTo(new double[] { 100 }));
    }

    [AvaloniaTest]
    public void InactiveTabsKeepReadableContrastAndSelectionAcrossEveryTheme()
    {
        var main = new MainWindow();
        main.FindControl<Grid>("MainLayout")!.IsVisible = true;
        main.FindControl<CompactView>("CompactPanel")!.IsVisible = false;
        main.FindControl<CpuChart>("Chart")!.Update(ResourceChartTests.Samples());
        var shell = main.Content; main.Content = null;
        var window = new Window { Width = 800, Height = 760, Content = shell };
        var app = (App)Application.Current!;
        var output = Environment.GetEnvironmentVariable("MACMON_RENDER_OUTPUT");
        if (output is not null) Directory.CreateDirectory(output);
        try
        {
            window.Show();
            var tabs = main.FindControl<TabControl>("DataTabs")!;
            foreach (var theme in Appearance.Themes)
            {
                app.ApplyAppearance(theme, Appearance.DefaultPalette(theme)); Dispatcher.UIThread.RunJobs();
                Color Resource(string name) => ((ISolidColorBrush)app.Resources[name]!).Color;
                foreach (var index in new[] { 0, 1, 2, 3, 4 })
                {
                    tabs.SelectedIndex = index; Dispatcher.UIThread.RunJobs();
                    if (index == 0 && output is not null && theme is "Candy" or "Copper" or "Crystal" or "Slate")
                    {
                        using var frame = window.CaptureRenderedFrame();
                        Assert.That(frame, Is.Not.Null);
                        frame!.Save(Path.Combine(output!, $"readability-{theme}.png"), PngBitmapEncoderOptions.Default);
                    }
                    var headers = tabs.GetVisualDescendants().OfType<TabItem>().ToArray();
                    Assert.That(headers.Length, Is.EqualTo(5));
                    foreach (var tab in headers)
                    {
                        var color = ((ISolidColorBrush)tab.Foreground!).Color;
                        Assert.That(color, Is.EqualTo(Resource(tab.IsSelected ? "MacTextBrush" : "MacInactiveTabBrush")), theme);
                        if (tab.IsSelected) continue;
                        Assert.That(Appearance.Contrast(color, Resource("MacHeaderBrush")), Is.GreaterThanOrEqualTo(4.5), theme);
                        Assert.That(Appearance.Contrast(color, Resource("MacWindowBrush")), Is.GreaterThanOrEqualTo(4.5), theme);
                    }
                }
            }
        }
        finally { window.Close(); app.ApplyAppearance("Dark", "Classic"); }
    }
}

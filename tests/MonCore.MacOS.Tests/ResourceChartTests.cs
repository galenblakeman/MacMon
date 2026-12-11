using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Headless;
using Avalonia.Headless.NUnit;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using SkiaSharp;
using Avalonia.Threading;
using MacMon;
using NUnit.Framework;
using MonCore.Monitoring;

namespace MonCore.MacOS.Tests;

public sealed class ResourceChartTests
{
    [AvaloniaTest]
    public void ExpiredPausedHistoryRendersWithoutClearingSelectionAndCanReturnToLive()
    {
        var samples = Samples();
        foreach (var mode in Enum.GetValues<ResourceChartMode>())
        {
            var inspection = new HistoryInspection();
            inspection.Select(samples[60], samples[^1]);
            var chart = new CpuChart { Mode = mode, VisibleMetrics = 63, FocusMetric = 2,
                SelectedTimestamp = samples[60].MonotonicTimestamp };
            chart.Measure(new Size(720, 300));
            chart.Arrange(new Rect(0, 0, 720, 300));
            void Render()
            {
                using var context = new DrawingGroup().Open();
                chart.Render(context);
            }

            chart.Update(inspection.ChartHistory(samples));
            Assert.DoesNotThrow(Render, $"Selected history in {mode}");

            var next = samples[^1] with { MonotonicTimestamp = samples[^1].MonotonicTimestamp + Stopwatch.Frequency,
                Timestamp = samples[^1].Timestamp.AddSeconds(1) };
            var expired = inspection.ChartHistory([next]);
            Assert.That(expired, Is.Empty);
            chart.Update(expired);
            Assert.DoesNotThrow(Render, $"Expired paused history in {mode}");
            Assert.That(chart.SelectedTimestamp, Is.EqualTo(samples[60].MonotonicTimestamp));
            Assert.That(inspection.IsHistorical, Is.True);

            inspection.Live();
            chart.SelectedTimestamp = null;
            chart.Update(inspection.ChartHistory([next]));
            Assert.DoesNotThrow(Render, $"Return to Live in {mode}");
        }
    }

    [Test]
    public void AxisTicksMatchResourceUnitsAndWinMonNetworkPrecision()
    {
        foreach (var metric in new[] { 0, 1, 3, 4, 5 })
            Assert.That(ResourceCharts.AxisLabels(metric, 100), Is.EqualTo(new[] { "100%", "75%", "50%", "25%", "0%" }));
        Assert.That(ResourceCharts.AxisLabels(2, 125000), Is.EqualTo(new[] { "125 KB/s", "93.8 KB/s", "62.5 KB/s", "31.3 KB/s", "0 KB/s" }));
        Assert.That(ResourceCharts.AxisLabel(2, 154250), Is.EqualTo("154 KB/s"));
        var sample = Samples()[0];
        foreach (var (bytes, bits) in new[] { (0d, 800000d), (187500d, 1600000d), (312500d, 4000000d), (2300000d, 40000000d) })
        {
            var reading = sample with { Resources = sample.Resources with { ReceiveBytesPerSecond = bytes } };
            Assert.That(ResourceCharts.Maximum([reading], 120, 2) * 8, Is.EqualTo(bits));
        }
    }

    [AvaloniaTest]
    public void AllPanelsShareMeasuredGutterAndAxisMarginsDoNotSelectSamples()
    {
        var chart = new CpuChart { Mode = ResourceChartMode.Focus, FocusMetric = 2, VisibleMetrics = 63 };
        chart.Update(Samples());
        var window = new Window { Width = 720, Height = 350, Content = chart };
        try
        {
            window.Show(); Dispatcher.UIThread.RunJobs();
            var plots = chart.Panels.Select(ResourceCharts.Plot).ToArray();
            Assert.That(plots.Select(p => p.X).Distinct().Count(), Is.EqualTo(1));
            Assert.That(plots[0].X, Is.GreaterThan(40));
            var selections = 0; chart.SampleSelected += _ => selections++;
            window.MouseMove(new Point(plots[0].X - 5, plots[0].Center.Y));
            window.MouseDown(new Point(plots[0].X - 5, plots[0].Center.Y), MouseButton.Left);
            window.MouseUp(new Point(plots[0].X - 5, plots[0].Center.Y), MouseButton.Left);
            Assert.That(ToolTip.GetTip(chart), Is.Null);
            Assert.That(selections, Is.Zero);
            window.MouseMove(plots[0].Center);
            Assert.That(ToolTip.GetTip(chart), Is.Null);
            Assert.That(selections, Is.Zero);
        }
        finally { window.Close(); }
    }

    internal static MonitorSample[] Samples() => Enumerable.Range(0, 121).Select(i => new MonitorSample(
        DateTimeOffset.UnixEpoch.AddSeconds(i), 40 + 30 * Math.Sin(i / 8d), [], 0,
        i == 45, (i + 1L) * Stopwatch.Frequency)
    {
        LogicalProcessorPercents = [25, 50, null, 80],
        Resources = new() { TotalMemoryBytes = 100, UsedMemoryBytes = (ulong)(50 + i / 10), NetworkId = "en0",
            ReceiveBytesPerSecond = i == 75 ? null : (20 + 20 * Math.Sin(i / 5d)) * 1024,
            SendBytesPerSecond = 1024, SecondaryDiskReadBytesPerSecond = i * 1024 * 8,
            SecondaryDiskWriteBytesPerSecond = 0 }
    }).ToArray();

    [Test]
    public void ScalesUseVisibleDataAndKeepThroughputSeparateFromPercentages()
    {
        var samples = Samples();
        Assert.That(ResourceCharts.Maximum(samples, 120, 0), Is.EqualTo(100));
        Assert.That(ResourceCharts.Maximum(samples, 120, 1), Is.EqualTo(100));
        Assert.That(ResourceCharts.Maximum(samples, 120, 2), Is.EqualTo(100000));
        Assert.That(ResourceCharts.Maximum(samples, 120, 3), Is.EqualTo(100));
        Assert.That(ResourceCharts.Value(samples[45], 0), Is.Null);
        Assert.That(ResourceCharts.Value(samples[45], 1), Is.Not.Null);
        Assert.That(ResourceCharts.Value(samples[75], 2), Is.Null);
        var oldPeak = samples[0] with { Resources = samples[0].Resources with { ReceiveBytesPerSecond = 1e9 } };
        Assert.That(ResourceCharts.Maximum([oldPeak, .. samples.Skip(1)], 10, 2), Is.LessThan(1e9));
        Assert.That(ResourceCharts.Value(samples[0] with { TotalCpuPercent = double.NaN }, 0), Is.Null);
        Assert.That(ResourceCharts.Scale(2, 65536), Does.Contain("KB/s").And.Not.Contain("%"));
    }

    [Test]
    public void DiskChartsMatchGaugeActivityWithoutFallingBackToThroughput()
    {
        var sample = Samples()[0] with { Resources = new ResourceSample
        {
            DiskName = "disk0", DiskActivePercent = 35, SecondaryDiskActivePercent = 72,
            DiskReadBytesPerSecond = 1e9, DiskWriteBytesPerSecond = 1e9,
            SecondaryDiskReadBytesPerSecond = 2e9, SecondaryDiskWriteBytesPerSecond = 2e9
        } };
        var gauges = new ResourceGaugeHistory();
        gauges.Observe(sample);
        foreach (var metric in new[] { 3, 5 })
        {
            Assert.That(ResourceCharts.Value(sample, metric), Is.EqualTo(gauges.Readings[metric].Value));
            Assert.That(ResourceCharts.Reading(sample, metric), Is.EqualTo(gauges.Readings[metric].Text));
            Assert.That(ResourceCharts.Maximum([sample], 120, metric), Is.EqualTo(100));
            Assert.That(ResourceCharts.Scale(metric, 100), Is.EqualTo("0–100%"));
            Assert.That(ResourceCharts.Value(sample with { IsGap = true }, metric), Is.Null);
            var missing = sample with { Resources = sample.Resources with { DiskActivePercent = null, SecondaryDiskActivePercent = null } };
            Assert.That(ResourceCharts.Value(missing, metric), Is.Null);
            Assert.That(ResourceCharts.Reading(missing, metric), Is.EqualTo("—"));
        }
        Assert.That(ResourceCharts.DiskRate(sample.Resources, false), Is.EqualTo(2e9));
        Assert.That(FocusChartData.Disk(sample, 3, false), Is.EqualTo(1e9));
    }

    [Test]
    public void ChartChoicesNormalizeAndSurviveSettingsEditsAndSerialization()
    {
        var original = new MacPreferences { VisibleMetrics = 12, ChartMode = ResourceChartMode.Focus, FocusMetric = 3 };
        var updated = SettingsValues.From(original).ApplyTo(original, null);
        Assert.That(updated.VisibleMetrics, Is.EqualTo(12));
        Assert.That(updated.ChartMode, Is.EqualTo(ResourceChartMode.Focus));
        Assert.That(updated.FocusMetric, Is.EqualTo(3));
        var roundTrip = System.Text.Json.JsonSerializer.Deserialize<MacPreferences>(System.Text.Json.JsonSerializer.Serialize(updated))!.Normalized(null);
        Assert.That(System.Text.Json.JsonSerializer.Serialize(roundTrip), Is.EqualTo(System.Text.Json.JsonSerializer.Serialize(updated)));
        var invalid = new MacPreferences { VisibleMetrics = 66, ChartMode = (ResourceChartMode)99, FocusMetric = -1 }.Normalized(null);
        Assert.That(invalid.VisibleMetrics, Is.EqualTo(2));
        Assert.That(invalid.FocusMetric, Is.EqualTo(1));
        Assert.That(invalid.ChartMode, Is.EqualTo(ResourceChartMode.Overlay));
        Assert.That(ResourceCharts.Panels(new(600, 180), 0, ResourceChartMode.Focus, 0), Is.Empty);
        Assert.That(ResourceCharts.Panels(new(600, 180), 12, ResourceChartMode.Focus, 0).First().Metrics, Is.EqualTo(new[] { 3 }));
    }

    [Test]
    public void KeyboardNavigationClampsToVisibleSamplesAndHandlesExpiredSelections()
    {
        var samples = Samples();
        Assert.That(HistoryInspection.Navigate(samples, 10, null, -1), Is.SameAs(samples[^2]));
        Assert.That(HistoryInspection.Navigate(samples, 10, null, int.MinValue), Is.SameAs(samples[110]));
        Assert.That(HistoryInspection.Navigate(samples, 10, samples[0].MonotonicTimestamp, -1), Is.SameAs(samples[110]));
        Assert.That(HistoryInspection.Navigate(samples, 10, samples[^1].MonotonicTimestamp, 1), Is.SameAs(samples[^1]));
        Assert.That(HistoryInspection.Navigate([], 10, null, -1), Is.Null);
    }

    [AvaloniaTest]
    public void PointerMovementDoesNotPreviewAndClickAndKeyboardWorkInEveryLayout()
    {
        foreach (var mode in Enum.GetValues<ResourceChartMode>())
        {
            var samples = Samples();
            var chart = new CpuChart { VisibleMetrics = 15, Mode = mode, FocusMetric = 2 };
            chart.Update(samples);
            MonitorSample? selected = null;
            var live = 0;
            chart.SampleSelected += sample => { selected = sample; chart.SelectedTimestamp = sample.MonotonicTimestamp; };
            chart.LiveRequested += () => { live++; selected = null; chart.SelectedTimestamp = null; };
            var window = new Window { Width = 720, Height = 220, Content = chart };
            window.Show(); Dispatcher.UIThread.RunJobs();
            var panel = chart.Panels.Last();
            var plot = ResourceCharts.Plot(panel);
            var point = new Point(plot.X + plot.Width / 2, plot.Y + plot.Height / 2);
            window.MouseMove(point);
            Assert.That(ToolTip.GetTip(chart), Is.Null, mode.ToString());
            Assert.That(selected, Is.Null, "Hover must not enter Capture mode");
            window.MouseDown(point, MouseButton.Left); window.MouseUp(point, MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
            Assert.That(selected, Is.SameAs(samples[60]));
            Assert.That(chart.IsFocused, Is.True);
            Assert.That(ToolTip.GetIsOpen(chart), Is.False, "Capture uses an interactive card instead of a tooltip");
            window.MouseMove(new Point(plot.Right - 2, point.Y));
            Assert.That(selected, Is.SameAs(samples[60]), "Pointer movement must preserve the captured sample");
            chart.Update(samples);
            Assert.That(ToolTip.GetTip(chart), Is.Null, "Sampling must not restore hover previews");
            void Press(Key key)
            {
                window.KeyPress(key, RawInputModifiers.None, PhysicalKey.None, null);
                window.KeyRelease(key, RawInputModifiers.None, PhysicalKey.None, null);
            }
            Press(Key.Right);
            Assert.That(selected, Is.SameAs(samples[61]));
            Assert.That(ToolTip.GetTip(chart), Is.Null);
            Press(Key.Home); Assert.That(selected, Is.SameAs(samples[0]));
            Press(Key.Left); Assert.That(selected, Is.SameAs(samples[0]));
            Press(Key.End); Assert.That(selected, Is.Null); Assert.That(live, Is.EqualTo(1));
            Press(Key.Right); Assert.That(selected, Is.SameAs(samples[^1]));
            Press(Key.Escape); Assert.That(live, Is.EqualTo(2)); Assert.That(selected, Is.Null);
            Assert.That(ToolTip.GetIsOpen(chart), Is.False);
            window.MouseMove(new Point(-1, -1));
            Assert.That(ToolTip.GetTip(chart), Is.Null, "Leaving the chart keeps hover previews disabled");
            window.Close();
        }
    }

    [Test]
    public void TimeAxisUsesTheSampleClockAndShowsTheWholeSelectedRange()
    {
        var end = DateTimeOffset.Parse("2026-10-26T12:00:00-05:00");
        Assert.That(CpuChart.TimeLabels(end, 120), Is.EqualTo(new[] { "11:58:00", "11:58:30", "11:59:00", "11:59:30", "12:00:00" }));
        Assert.That(CpuChart.TimeLabels(end, 3600).First(), Is.EqualTo("11:00"));
        UiText.Apply("en");
        Assert.That(CpuChart.TimeLabels(end, 120, live: true), Is.EqualTo(new[] { "2 min ago", "90s", "60s", "30s", "0s" }));
        var sample = Samples()[0] with { Resources = Samples()[0].Resources with { ReceiveBytesPerSecond = 125000, SendBytesPerSecond = 9999999 } };
        Assert.That(ResourceCharts.Value(sample, 2), Is.EqualTo(125000), "Upload must not inflate the download plot");
        Assert.That(ResourceCharts.Reading(sample, 2), Is.EqualTo("125.0 KB/s"));
    }

    [AvaloniaTest]
    public void CaptureMarkersUseTheirMetricPanelAndDisappearWithHiddenMetrics()
    {
        var samples = Samples();
        var record = new MacCaptureRecord(Guid.NewGuid(), SampleKey.Of(samples[60]), CaptureMetric.Network, "network", "unused");
        var chart = new CpuChart { VisibleMetrics = 15, Mode = ResourceChartMode.SmallMultiples, Captures = [record] };
        chart.Update(samples);
        var captures = 0; var selections = 0;
        chart.CaptureSelected += capture => { Assert.That(capture, Is.SameAs(record)); captures++; };
        chart.SampleSelected += _ => selections++;
        var window = new Window { Width = 720, Height = 220, Content = chart };
        window.Show(); Dispatcher.UIThread.RunJobs();
        void ClickPanel(int mask, int index)
        {
            var plot = ResourceCharts.Plot(chart.Panels[index]);
            var point = new Point(plot.X + plot.Width / 2, plot.Y + 3);
            window.MouseDown(point, MouseButton.Left); window.MouseUp(point, MouseButton.Left);
        }
        ClickPanel(15, 3);
        Assert.That(captures, Is.EqualTo(1)); Assert.That(selections, Is.Zero);
        chart.VisibleMetrics = 3; chart.Update(samples);
        ClickPanel(3, 0);
        Assert.That(captures, Is.EqualTo(1)); Assert.That(selections, Is.EqualTo(1));
        window.Close();
    }

    [Test]
    public void AlternativeChartsUseWinMonResourceOrderAndStackedLanes()
    {
        var stacked = ResourceCharts.Panels(new(800, 240), 15, ResourceChartMode.SmallMultiples, 0);
        Assert.That(stacked.Select(p => p.Metrics.Single()), Is.EqualTo(new[] { 0, 1, 3, 2 }));
        Assert.That(stacked.All(p => p.Bounds.X == 0 && p.Bounds.Width == 800), Is.True);
        Assert.That(stacked.Select(p => p.Bounds.Y), Is.Ordered.Ascending);
        var focus = ResourceCharts.Panels(new(800, 240), 15, ResourceChartMode.Focus, 2);
        Assert.That(focus[0].Metrics, Is.EqualTo(new[] { 2 }));
        Assert.That(focus[0].Bounds.Height, Is.GreaterThan(focus[1].Bounds.Height));
        Assert.That(focus.Skip(1).Select(p => p.Metrics.Single()), Is.EqualTo(new[] { 0, 1, 3 }));
        int[] gaugeOrder = [0, 1, 3, 5, 2, 4];
        foreach (var selected in gaugeOrder)
        {
            var panels = ResourceCharts.Panels(new(800, 300), 63, ResourceChartMode.Focus, selected);
            Assert.That(panels[0].Metrics.Single(), Is.EqualTo(selected));
            Assert.That(panels.Skip(1).Where(panel => panel.Detail == ChartDetail.None).Select(panel => panel.Metrics.Single()), Is.EqualTo(gaugeOrder.Where(metric => metric != selected)));
        }
        Assert.That(ResourceCharts.Metrics(31), Is.EqualTo(new[] { 0, 1, 3, 2, 4 }), "GPU remains last with Disk 2 off");
    }

    private static SKBitmap Pixels(Window window)
    {
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        using var frame = window.CaptureRenderedFrame();
        using var stream = new MemoryStream();
        frame!.Save(stream, PngBitmapEncoderOptions.Default); stream.Position = 0;
        return SKBitmap.Decode(stream);
    }

    [AvaloniaTest]
    public void HeatmapSeparatesIdleAndBusyReadingsAndSelectionKeepsMetricColoredMarkers()
    {
        var samples = Samples().Select((sample, index) => sample with { TotalCpuPercent = index < 60 ? 0 : 100, IsGap = false }).ToArray();
        var chart = new CpuChart { VisibleMetrics = 1, Mode = ResourceChartMode.Heatmap,
            CpuBrush = Brushes.Red, PlotBrush = Brushes.Black, GridBrush = Brushes.Black,
            MarkerBrush = Brushes.White, AxisBrush = Brushes.Gray, SelectionFill = Brushes.Black };
        chart.Update(samples);
        var window = new Window { Width = 720, Height = 300, Content = chart };
        try
        {
            window.Show(); Dispatcher.UIThread.RunJobs();
            var plot = ResourceCharts.Plot(chart.Panels[0]);
            using (var pixels = Pixels(window))
            {
                var idle = pixels.GetPixel((int)(plot.X + plot.Width * (30.5 / 120)), (int)plot.Center.Y);
                var busy = pixels.GetPixel((int)(plot.X + plot.Width * (90.5 / 120)), (int)plot.Center.Y);
                Assert.That(idle.Red, Is.LessThan(30));
                Assert.That(busy.Red, Is.GreaterThan(230), "Busy heatmap cells should be visually distinct from idle cells");
            }
            samples = Samples().Select(sample => sample with { TotalCpuPercent = 50, IsGap = false }).ToArray();
            var selected = samples[60];
            chart.Mode = ResourceChartMode.Overlay;
            chart.SelectedTimestamp = selected.MonotonicTimestamp;
            chart.Captures = [new(Guid.NewGuid(), SampleKey.Of(selected), CaptureMetric.Cpu, "CPU", "unused")];
            chart.Update(samples); Dispatcher.UIThread.RunJobs();
            plot = ResourceCharts.Plot(chart.Panels[0]);
            using var frame = Pixels(window);
            var x = (int)plot.Center.X;
            var markerColors = Enumerable.Range(x - 6, 13).SelectMany(px => Enumerable.Range((int)plot.Top, 11).Select(py => frame.GetPixel(px, py))).ToArray();
            Assert.That(markerColors.Count(color => color.Red > 200 && color.Green < 60), Is.GreaterThan(10), "Capture triangle uses the metric color");
            Assert.That(markerColors.Any(color => color.Red > 220 && color.Green > 220 && color.Blue > 220), Is.True, "Selected capture has a contrasting outline");
            var center = frame.GetPixel(x, (int)plot.Center.Y);
            Assert.That(center.Red, Is.LessThan(30), "Selected reading is hollow rather than a solid point");
        }
        finally { window.Close(); }
    }

    [AvaloniaTest]
    public void AllChartModesRenderWithMissingIntervalsAndMetricMasks()
    {
        var output = Environment.GetEnvironmentVariable("MACMON_RENDER_OUTPUT");
        if (output is not null) Directory.CreateDirectory(output);
        foreach (var theme in new[] { "Light", "Dark" })
        foreach (var mode in Enum.GetValues<ResourceChartMode>())
        foreach (var mask in new[] { 15, 4, 0 })
        {
            ((App)Application.Current!).ApplyAppearance(theme, "Classic", "Bowl");
            var chart = new CpuChart { Mode = mode, VisibleMetrics = mask, FocusMetric = 2, SelectedTimestamp = 90 * Stopwatch.Frequency };
            chart.Update(Samples());
            var window = new Window { Width = 720, Height = 220, Content = chart };
            window.Show();
            Dispatcher.UIThread.RunJobs();
            using var frame = window.CaptureRenderedFrame();
            Assert.That(frame, Is.Not.Null);
            foreach (var panel in chart.Panels)
            {
                Assert.That(panel.Bounds.Right, Is.LessThanOrEqualTo(chart.Bounds.Width));
                Assert.That(ResourceCharts.Plot(panel).Height, Is.GreaterThan(10));
            }
            if (output is not null && mask == 15) frame!.Save(Path.Combine(output, $"chart-{mode}-{theme}.png"), PngBitmapEncoderOptions.Default);
            window.Close();
        }
    }
    [AvaloniaTest]
    public void OptionArrowsNavigateAutomaticCapturesWithoutConflictingWithPlainArrows()
    {
        var samples = Samples();
        var earlier = new MacCaptureRecord(Guid.NewGuid(), SampleKey.Of(samples[10]), CaptureMetric.Cpu, "CPU", "", "Saved");
        var later = earlier with { Id = Guid.NewGuid(), Peak = SampleKey.Of(samples[90]) };
        var chart = new CpuChart { Captures = new[] { earlier, later }, SelectedTimestamp = samples[60].MonotonicTimestamp };
        chart.Update(samples);
        MacCaptureRecord? selected = null;
        chart.CaptureSelected += capture => { selected = capture; chart.SelectedTimestamp = capture.Peak.MonotonicTimestamp; };
        var host = new Window { Width = 800, Height = 300, Content = chart };
        try
        {
            host.Show(); chart.Focus();
            host.KeyPress(Key.Left, RawInputModifiers.Alt, PhysicalKey.None, null);
            host.KeyRelease(Key.Left, RawInputModifiers.Alt, PhysicalKey.None, null);
            Assert.That(selected, Is.SameAs(earlier));
            host.KeyPress(Key.Right, RawInputModifiers.Alt, PhysicalKey.None, null);
            host.KeyRelease(Key.Right, RawInputModifiers.Alt, PhysicalKey.None, null);
            Assert.That(selected, Is.SameAs(later));
        }
        finally { host.Close(); }
    }

}

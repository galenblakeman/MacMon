using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.NUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using MacMon;
using MonCore.MacOS;
using NUnit.Framework;
using MonCore.Monitoring;

namespace MonCore.MacOS.Tests;

public sealed class ParityStagesTests
{
    private static MonitorSample Sample(int second, double cpu = 50) => new(DateTimeOffset.UnixEpoch.AddSeconds(second),
        cpu, [], 0, false, (second + 1L) * Stopwatch.Frequency)
    {
        Resources = new() { TotalMemoryBytes = 1000, UsedMemoryBytes = 500, DiskName = "disk0",
            DiskActivePercent = cpu, DiskReadBytesPerSecond = 1000, DiskWriteBytesPerSecond = 0,
            NetworkId = "en0", ReceiveBytesPerSecond = 1000 },
        LogicalProcessorPercents = [0, 25, null, 100]
    };

    [Test]
    public void ChartConfigurationsSurviveSwitchingNormalizationAndRestart()
    {
        var preferences = new MacPreferences { VisibleMetrics = 37, HistoryRange = 2, ChartControlsCollapsed = false }.RememberChart();
        preferences = preferences.SelectChart(ResourceChartMode.Heatmap) with { VisibleMetrics = 2, HistoryRange = 0 };
        preferences = preferences.SelectChart(ResourceChartMode.Overlay);
        Assert.That(preferences.VisibleMetrics, Is.EqualTo(37), "Includes a temporarily unconfigured second disk");
        Assert.That(preferences.HistoryRange, Is.EqualTo(2));
        Assert.That(preferences.ChartControlsCollapsed, Is.False);
        preferences = JsonSerializer.Deserialize<MacPreferences>(JsonSerializer.Serialize(preferences))!.Normalized(null);
        Assert.That(preferences.SelectChart(ResourceChartMode.Heatmap).VisibleMetrics, Is.EqualTo(2));
        Assert.That(preferences.SelectChart(ResourceChartMode.LogicalProcessors).VisibleMetrics & 1, Is.EqualTo(1));
        Assert.That(preferences.ResetCharts().ChartConfigurations.All(item => item.HistoryRange == 2 &&
            item.VisibleMetrics == (item.Mode == ResourceChartMode.Focus ? 1 << item.FocusMetric : 63) && item.ControlsCollapsed), Is.True);
        var invalid = (preferences with { RetentionSeconds = -1, GaugePeakWindowSeconds = 5,
            ChartConfigurations = [null!, new() { Mode = (ResourceChartMode)42 }, new() { HistoryRange = 99 }, new()] }).Normalized(null);
        Assert.That(invalid.RetentionSeconds, Is.EqualTo(1800));
        Assert.That(invalid.GaugePeakWindowSeconds, Is.EqualTo(120));
        Assert.That(invalid.ChartConfigurations.Length, Is.EqualTo(1));
    }

    [Test]
    public void EachFocusMetricRemembersItsOwnResourcesAndRangeAcrossRestart()
    {
        var preferences = new MacPreferences().SelectChart(ResourceChartMode.Focus, 0);
        Assert.That(preferences.VisibleMetrics, Is.EqualTo(1));
        preferences = preferences with { VisibleMetrics = 3, HistoryRange = 1 };
        preferences = preferences.SelectChart(ResourceChartMode.Focus, 2);
        Assert.That(preferences.VisibleMetrics, Is.EqualTo(4));
        preferences = preferences with { VisibleMetrics = 12, HistoryRange = 0 };
        preferences = preferences.SelectChart(ResourceChartMode.SmallMultiples);
        preferences = JsonSerializer.Deserialize<MacPreferences>(JsonSerializer.Serialize(preferences))!.Normalized(null);
        var cpu = preferences.SelectChart(ResourceChartMode.Focus, 0);
        Assert.That(cpu.VisibleMetrics, Is.EqualTo(3));
        Assert.That(cpu.HistoryRange, Is.EqualTo(1));
        var network = cpu.SelectChart(ResourceChartMode.Focus, 2);
        Assert.That(network.VisibleMetrics, Is.EqualTo(12));
        Assert.That(network.HistoryRange, Is.Zero);
        Assert.That(network.ChartConfigurations.Count(c => c.Mode == ResourceChartMode.Focus), Is.EqualTo(6));
        Assert.That(new ChartConfiguration { Mode = ResourceChartMode.Focus, FocusMetric = 2, VisibleMetrics = 0 }.Normalized().VisibleMetrics, Is.EqualTo(4));
    }

    [AvaloniaTest]
    public void FocusCogKeepsItsKeyMetricCheckedAndRestoresIndependentChoices()
    {
        var main = new MainWindow();
        var choices = main.FindControl<ComboBox>("ChartModeBox")!;
        var chart = main.FindControl<CpuChart>("Chart")!;
        void Select(string label) => choices.SelectedItem = choices.Items.Cast<object>().Single(c => c.ToString() == UiText.Get(label));
        var cpu = main.FindControl<ResourceGauge>("CpuGauge")!.SeriesToggle;
        var memory = main.FindControl<ResourceGauge>("MemoryGauge")!.SeriesToggle;
        var network = main.FindControl<ResourceGauge>("NetworkGauge")!.SeriesToggle;
        Select("Focus · CPU");
        Assert.That(chart.VisibleMetrics, Is.EqualTo(1));
        Assert.That(cpu.IsEnabled, Is.False);
        cpu.IsChecked = false;
        Assert.That(cpu.IsChecked, Is.True);
        memory.IsChecked = true;
        Select("Focus · Network");
        Assert.That(chart.VisibleMetrics, Is.EqualTo(4));
        Assert.That(network.IsEnabled, Is.False);
        Assert.That(cpu.IsEnabled, Is.True);
        Select("Focus · CPU");
        Assert.That(chart.VisibleMetrics, Is.EqualTo(3));
        Assert.That(cpu.IsEnabled, Is.False);
    }

    [Test]
    public void LegacyRetentionMigratesAndSettingsPreserveLiveChartEdits()
    {
        var path = Path.Combine(TestContext.CurrentContext.WorkDirectory, Guid.NewGuid() + ".json");
        try
        {
            File.WriteAllText(path, "{\"Version\":1,\"HistoryRange\":3}");
            var preferences = MacPreferenceStore.Load(path, null).Preferences;
            Assert.That(preferences.RetentionSeconds, Is.EqualTo(3600));
            var defaults = MacPreferenceStore.Load(path + ".missing", null).Preferences;
            Assert.That(defaults.RetentionSeconds, Is.EqualTo(1800));
            Assert.That(defaults.HistoryRange, Is.EqualTo(2));
            Assert.That(new ChartConfiguration().HistoryRange, Is.EqualTo(2));
            var draft = SettingsValues.From(preferences);
            var live = preferences with { ChartMode = ResourceChartMode.Focus, HistoryRange = 1, VisibleMetrics = 8 };
            Assert.That(draft.ApplyTo(live, null).HistoryRange, Is.EqualTo(1));
            Assert.That(draft.ApplyTo(live, null).ChartMode, Is.EqualTo(ResourceChartMode.Focus));
            Assert.That((draft with { ResetChartPreferences = true }).ApplyTo(live, null).ChartMode, Is.EqualTo(ResourceChartMode.Overlay));
        }
        finally { File.Delete(path); }
    }

    [Test]
    public void PeakNativeValuesComeFromUtilizationPeakAndTiesChooseNewestSample()
    {
        var history = new ResourceGaugeHistory { WindowSeconds = 60 };
        history.Observe(Sample(0, 90));
        history.Observe(Sample(1, 10) with { Resources = Sample(1).Resources with { DiskActivePercent = 10, DiskReadBytesPerSecond = 1_000_000 } });
        Assert.That(history.Readings[3].NativePeak, Is.EqualTo("1.0 KB/s"), "Not the independent throughput maximum");
        history.Observe(Sample(2, 90));
        Assert.That(history.Readings[0].PeakTimestamp, Is.EqualTo(Sample(2).Timestamp));
        Assert.That(history.Readings[0].PeakAgeSeconds, Is.Zero);
        for (var i = 3; i <= 63; i++) history.Observe(Sample(i, 10));
        Assert.That(history.Readings[0].Peak, Is.EqualTo(10));
        history.WindowSeconds = 120;
        Assert.That(history.Readings[0].Peak, Is.EqualTo(90));
        history.Observe(Sample(64) with { Resources = Sample(64).Resources with { DiskName = "disk1", DiskActivePercent = 5 } });
        Assert.That(history.Readings[3].Peak, Is.EqualTo(5));
        history.Observe(Sample(65) with { Resources = Sample(65).Resources with { DiskActivePercent = null } });
        Assert.That(history.Readings[3].PeakTimestamp, Is.Null);
        Assert.That(history.Readings[3].NativePeak, Is.Null);
        Assert.That(history.Readings[1].NativePeak, Is.EqualTo("500.0 B"));
    }

    [Test]
    public void ProcessorCountersKeepIndependentCoreLoadAndRebaselineOnMissingTopologyOrGaps()
    {
        CpuCounters[] before = [new(10, 10, 80, 0), new(10, 10, 80, 0)];
        CpuCounters[] after = [new(10, 10, 180, 0), new(60, 30, 100, 10)];
        Assert.That(MacFrameSource.ProcessorPercents(before, after, true), Is.EqualTo(new double?[] { 0, 80 }));
        Assert.That(MacFrameSource.ProcessorPercents(before, after, false), Is.EqualTo(new double?[] { null, null }));
        Assert.That(MacFrameSource.ProcessorPercents(null, after, true), Is.EqualTo(new double?[] { null, null }));
        Assert.That(MacFrameSource.ProcessorPercents(before, [after[0]], true), Is.EqualTo(new double?[] { null }));
        Assert.That(MacFrameSource.ProcessorPercents(before, before, true), Is.EqualTo(new double?[] { null, null }));
        Assert.That(MacFrameSource.ProcessorPercents([new(uint.MaxValue - 4, 10, 10, 0)], [new(5, 20, 90, 0)], true), Is.EqualTo(new double?[] { 20 }));
    }

    [Test]
    public void ProcessorHistoryRoundTripsMissingValuesAndRejectsInvalidReadings()
    {
        var path = Path.Combine(TestContext.CurrentContext.WorkDirectory, Guid.NewGuid() + ".mmh.gz");
        var sample = Sample(1);
        try
        {
            MacHistoryStore.Save(path, [new(sample, "boot")]);
            var result = MacHistoryStore.Load(path, 1800, sample.Timestamp.AddSeconds(1), 10 * Stopwatch.Frequency);
            Assert.That(result.Error, Is.Null);
            Assert.That(result.Entries.Single().Sample.LogicalProcessorPercents, Is.EqualTo(sample.LogicalProcessorPercents));
            Assert.Throws<InvalidDataException>(() => MacHistoryStore.Save(path, [new(sample with { LogicalProcessorPercents = [double.NaN] }, "boot")]));
            Assert.That(MacHistoryStore.Load(path, 1800, sample.Timestamp.AddSeconds(1), 10 * Stopwatch.Frequency).Error, Is.Null, "Failed replacement preserves the prior file");
        }
        finally { File.Delete(path); }
    }

    [AvaloniaTest]
    public void ShortRangeAndCollapsingPanelsPreserveHistoryAndSplit()
    {
        var main = new MainWindow();
        var session = (MonitorSession)typeof(MainWindow).GetField("_session", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(main)!;
        var samples = Enumerable.Range(0, 700).Select(i => Sample(i)).ToArray();
        foreach (var sample in samples) session.Record(sample);
        var layout = main.FindControl<Grid>("MainLayout")!;
        layout.RowDefinitions[1].Height = new GridLength(2, GridUnitType.Star);
        main.FindControl<RadioButton>("Range2")!.IsChecked = true;
        Assert.That(session.History.Samples.Count, Is.EqualTo(700));
        Assert.That(session.Connections.Captures, Is.Empty, "Resource-only restoration does not invent connection observations");
        void Click(string name) => main.FindControl<Button>(name)!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Click("ToggleChartPanel"); Click("ToggleActivityPanel");
        Assert.That(main.FindControl<Grid>("ChartBody")!.IsVisible, Is.False);
        Assert.That(main.FindControl<GridSplitter>("ChartProcessDivider")!.IsVisible, Is.False);
        Assert.That(session.History.Samples.Count, Is.EqualTo(700));
        Click("ToggleChartPanel"); Click("ToggleActivityPanel");
        Assert.That(layout.RowDefinitions[1].Height.Value, Is.EqualTo(2));
        Assert.That(main.FindControl<GridSplitter>("ChartProcessDivider")!.IsVisible, Is.True);
    }

    [AvaloniaTest]
    public void SavedLongRangeFallsBackToTwoMinutesWithoutDiscardingTheChoice()
    {
        var main = new MainWindow();
        var field = typeof(MainWindow).GetField("_preferences", BindingFlags.Instance | BindingFlags.NonPublic)!;
        field.SetValue(main, new MacPreferences { HistoryRange = 3, RetentionSeconds = 600 });
        typeof(MainWindow).GetMethod("RestoreCharts", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(main, null);
        Assert.That(main.FindControl<CpuChart>("Chart")!.RangeSeconds, Is.EqualTo(120));
        Assert.That(main.FindControl<RadioButton>("Range2")!.IsChecked, Is.True);
        var snapshot = (MacPreferences)typeof(MainWindow).GetMethod("PreferencesSnapshot", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(main, null)!;
        Assert.That(snapshot.HistoryRange, Is.EqualTo(3));
    }

    [AvaloniaTest]
    public void NetworkThresholdsRoundTripStoredMbpsWithoutRounding()
    {
        var editor = new CaptureSettingsEditor();
        var options = MacCaptureOptions.Default with { Rules = MacCaptureOptions.Default.Rules.Select(rule => rule.Metric == CaptureMetric.Network ? rule with { Threshold = 50.1 } : rule).ToArray() };
        editor.Load(options);
        Assert.That(editor.FindControl<NumericUpDown>("NetworkThreshold")!.Value, Is.EqualTo(6.2625m));
        Assert.That(editor.Value.Rules.Single(rule => rule.Metric == CaptureMetric.Network).Threshold, Is.EqualTo(50.1).Within(.000001));
    }

    [AvaloniaTest]
    public void SettingsResetIsDeferredUntilSave()
    {
        var preferences = new MacPreferences { ChartMode = ResourceChartMode.Heatmap };
        SettingsValues? saved = null;
        var window = new SettingsWindow(preferences, [], 2, true, draft => { saved = draft; return Task.FromResult<string?>(null); });
        window.FindControl<Button>("ResetCharts")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.That(saved, Is.Null);
        Assert.That(preferences.ChartMode, Is.EqualTo(ResourceChartMode.Heatmap));
        window.FindControl<Button>("SaveSettings")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.That(saved!.ResetChartPreferences, Is.True);
        Assert.That(saved.ApplyTo(preferences, null).ChartMode, Is.EqualTo(ResourceChartMode.Overlay));
    }

    [AvaloniaTest]
    public void DashboardLegendPeakLabelsAndPanelDisclosureRenderInBothLanguages()
    {
        var directory = Environment.GetEnvironmentVariable("MACMON_RENDER_OUTPUT");
        if (directory is not null) Directory.CreateDirectory(directory);
        foreach (var language in LocalizationTests.SupportedLanguages)
        foreach (var theme in new[] { "Dark", "Light" })
        {
            UiText.Apply(language);
            ((App)Application.Current!).ApplyAppearance(theme, "Classic");
            var main = new MainWindow();
            UiText.Apply(language); ((App)Application.Current!).ApplyAppearance(theme, "Classic");
            main.FindControl<Grid>("MainLayout")!.IsVisible = true;
            main.FindControl<CompactView>("CompactPanel")!.IsVisible = false;
            var history = Enumerable.Range(0, 121).Select(i => Sample(i, 50 + 30 * Math.Sin(i / 8d)) with
            {
                Resources = Sample(i).Resources with { TotalMemoryBytes = 16UL << 30, UsedMemoryBytes = (ulong)(8 + i % 3) << 30, GpuPercent = 35 }
            }).ToArray();
            var peaks = new ResourceGaugeHistory { WindowSeconds = 300 };
            foreach (var sample in history) peaks.Observe(sample);
            var gauges = new[] { "CpuGauge", "MemoryGauge", "NetworkGauge", "StorageGauge", "GpuGauge", "SecondDiskGauge" };
            for (var i = 0; i < gauges.Length; i++) main.FindControl<ResourceGauge>(gauges[i])!.Update(peaks.Readings[i], "");
            var chart = main.FindControl<CpuChart>("Chart")!;
            chart.Update(history);
            main.FindControl<Button>("ToggleChartControls")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var shell = main.Content; main.Content = null;
            var window = new Window { Width = 800, Height = 760, Content = shell };
            try
            {
                window.Show(); Dispatcher.UIThread.RunJobs();
                var plotBounds = chart.Bounds;
                var config = main.FindControl<Button>("ToggleChartControls")!; config.Flyout!.ShowAt(config); Dispatcher.UIThread.RunJobs();
                Assert.That(chart.Bounds, Is.EqualTo(plotBounds), "Resource configuration must not resize the plot");
                var legend = main.FindControl<WrapPanel>("ChartLegend")!;
                Assert.That(legend.IsVisible, Is.True);
                Assert.That(legend.Children.Count(control => control.IsVisible), Is.EqualTo(5));
                Assert.That(legend.Children.Select(control => control.Tag), Is.EqualTo(new object[] { 0, 1, 3, 5, 2, 4 }));
                var gauge = main.FindControl<ResourceGauge>("MemoryGauge")!;
                gauge.SeriesToggle.Focus(Avalonia.Input.NavigationMethod.Tab); Dispatcher.UIThread.RunJobs();
                Assert.That(ToolTip.GetIsOpen(gauge.SeriesToggle), Is.True, "The moved checkbox retains keyboard resource details");
                gauge.HideDetails();
                using var frame = window.CaptureRenderedFrame();
                Assert.That(frame, Is.Not.Null);
                if (directory is not null) frame!.Save(Path.Combine(directory, $"dashboard-{language}-{theme}.png"), PngBitmapEncoderOptions.Default);
                main.FindControl<Button>("ToggleChartPanel")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.That(main.FindControl<Grid>("ChartBody")!.IsVisible, Is.False);
                Assert.That(config.Flyout.IsOpen, Is.False, "Collapsing the chart dismisses resource configuration");
                using var collapsed = window.CaptureRenderedFrame();
                if (directory is not null) collapsed!.Save(Path.Combine(directory, $"collapsed-{language}-{theme}.png"), PngBitmapEncoderOptions.Default);
            }
            finally { window.Close(); }
        }
        UiText.Apply("en"); ((App)Application.Current!).ApplyAppearance("Dark", "Classic");
    }

    [AvaloniaTest]
    public void ProcessorGridRendersDenseAndNarrowLayoutsAndUsesCellLocalNavigation()
    {
        var directory = Environment.GetEnvironmentVariable("MACMON_RENDER_OUTPUT");
        if (directory is not null) Directory.CreateDirectory(directory);
        var chart = new CpuChart { Mode = ResourceChartMode.LogicalProcessors };
        var window = new Window { Width = 800, Height = 320, Content = chart };
        try
        {
            window.Show();
            foreach (var count in new[] { 1, 10, 64 })
            foreach (var theme in new[] { "Dark", "Light" })
            {
                ((App)Application.Current!).ApplyAppearance(theme, "Classic");
                chart.Update(Enumerable.Range(0, 121).Select(i => Sample(i) with { LogicalProcessorPercents = Enumerable.Range(0, count).Select(core => (double?)(50 + 40 * Math.Sin((i + core) / 8d))).ToArray() }).ToArray());
                Dispatcher.UIThread.RunJobs();
                Assert.That(chart.Panels.Length, Is.EqualTo(count));
                Assert.That(chart.Panels.All(panel => ResourceCharts.Plot(panel).Width > 0 && ResourceCharts.Plot(panel).Height > 0), Is.True);
                using var frame = window.CaptureRenderedFrame();
                Assert.That(frame, Is.Not.Null);
                if (directory is not null) frame!.Save(Path.Combine(directory, $"processors-{count}-{theme}.png"), PngBitmapEncoderOptions.Default);
                var plot = ResourceCharts.Plot(chart.Panels[^1]);
                MonitorSample? selected = null;
                chart.SampleSelected += OnSelected;
                void OnSelected(MonitorSample sample) => selected = sample;
                window.MouseDown(chart.TranslatePoint(plot.Center, window)!.Value, MouseButton.Left);
                window.MouseUp(chart.TranslatePoint(plot.Center, window)!.Value, MouseButton.Left);
                Assert.That(selected!.MonotonicTimestamp, Is.EqualTo(Sample(60).MonotonicTimestamp));
                chart.SampleSelected -= OnSelected;
            }
        }
        finally { window.Close(); ((App)Application.Current!).ApplyAppearance("Dark", "Classic"); }
    }
}

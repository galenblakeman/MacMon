using System.Reflection;
using Avalonia.Controls;
using Avalonia.Headless.NUnit;
using Avalonia.Interactivity;
using MacMon;
using MonCore.Monitoring;
using NUnit.Framework;

namespace MonCore.MacOS.Tests;

public sealed class CrapHotspotTests
{
    [AvaloniaTest]
    public async Task StartupHeadersToggleDirectionAndSwitchSortColumns()
    {
        var items = new[] {
            new StartupItem("Zulu", "z", "Launch agent", "Current user", "Configured", "On demand", "/missing/z", ""),
            new StartupItem("Alpha", "a", "Login item", "Current user", "Configured", "On demand", "/missing/a", "") };
        var view = new StartupView(() => Task.FromResult(new StartupSnapshot(items, [], DateTimeOffset.Now)));
        await view.Refresh();
        var list = view.FindControl<ListBox>("StartupList")!;
        var name = view.FindControl<Button>("StartupNameHeader")!;
        name.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.That(((StartupItem)list.Items[0]!).Name, Is.EqualTo("Zulu"));
        name.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.That(((StartupItem)list.Items[0]!).Name, Is.EqualTo("Alpha"));
        var type = view.FindControl<Button>("StartupTypeHeader")!;
        type.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.That(type.Content!.ToString(), Does.EndWith("▴"));
        var handler = typeof(StartupView).GetMethod("OnHeaderClick", BindingFlags.Instance | BindingFlags.NonPublic)!;
        handler.Invoke(view, [null, new RoutedEventArgs()]);
        handler.Invoke(view, [new Button { Tag = "invalid" }, new RoutedEventArgs()]);
        Assert.That(type.Content!.ToString(), Does.EndWith("▴"));
        var reveal = view.FindControl<Button>("RevealStartup")!;
        reveal.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        list.SelectedIndex = 0;
        reveal.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.That(reveal.IsEnabled, Is.False, "Missing paths cannot be revealed");
        await view.Stop();
    }

    [Test]
    public void UpdaterOnlyTreatsNativeLoadingErrorsAsUnavailable()
    {
        var method = typeof(MacUpdater).GetMethod("Unavailable", BindingFlags.Static | BindingFlags.NonPublic)!;
        foreach (var error in new Exception[] { new DllNotFoundException(), new EntryPointNotFoundException(), new BadImageFormatException() })
            Assert.That(method.Invoke(null, [error]), Is.True);
        Assert.That(method.Invoke(null, [new IOException()]), Is.False);
    }

    [AvaloniaTest]
    public void CaptureMarkersUseTheNormalizedTimelineMetricColors()
    {
        var window = new MainWindow();
        var chart = window.FindControl<CpuChart>("Chart")!;
        var method = typeof(MainWindow).GetMethod("CaptureMarkerBrush", BindingFlags.Instance | BindingFlags.NonPublic)!;
        foreach (var metric in Enum.GetValues<CaptureMetric>())
        {
            var expected = AutomaticIncidentRecorder.TimelineMetric(metric) switch
            {
                CaptureMetric.Memory => chart.MemoryBrush, CaptureMetric.Network => chart.NetworkBrush,
                CaptureMetric.Gpu => chart.GpuBrush, CaptureMetric.PrimaryDisk => chart.StorageBrush,
                CaptureMetric.SecondaryDisk => chart.SecondDiskBrush, _ => chart.CpuBrush
            };
            Assert.That(method.Invoke(window, [metric]), Is.SameAs(expected), metric.ToString());
        }
    }

    [AvaloniaTest]
    public async Task PaletteExportWritesOriginalColorsAndCancellationLeavesTheFileUntouched()
    {
        var folder = Directory.CreateTempSubdirectory("macmon-export-");
        var window = new SettingsWindow(new(), [], 1, true, _ => Task.FromResult<string?>(null));
        try
        {
            var path = Path.Combine(folder.FullName, "palette.json");
            var entry = CustomPaletteTests.Palette();
            await window.ExportPalettePath(null, [entry]);
            Assert.That(File.Exists(path), Is.False);
            await window.ExportPalettePath(path, [entry]);
            Assert.That(ChartPaletteFile.Read(path, []).Single().Colors, Is.EqualTo(entry.Colors.Normalize()));
        }
        finally { window.Close(); folder.Delete(true); }
    }
    [AvaloniaTest]
    [TestCase(false)]
    [TestCase(true)]
    public async Task RestoredHistorySelectsTheLatestSampleAndPreservesLoadWarnings(bool updateRestart)
    {
        await using var harness = new ProductWorkflowTests.MainHarness();
        var window = harness.Window;
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var session = (MonitorSession)typeof(MainWindow).GetField("_session", flags)!.GetValue(window)!;
        var boot = (string?)typeof(MainWindow).GetField("_bootId", flags)!.GetValue(window);
        var sample = TablePresentationTests.Sample();
        session.Record(sample, sample);
        var history = new HistoryLoadResult([new(sample, boot)]);
        var investigation = session.CaptureInvestigation();
        var files = new MacHistoryFilesResult(history, investigation);
        var restart = updateRestart ? new UpdateRestartResult(history, session.Usage.Export(), investigation) : null;
        var restore = typeof(MainWindow).GetMethod("RestoreInvestigation", flags)!;
        restore.Invoke(window, [restart, files, history]);
        var inspection = (HistoryInspection)typeof(MainWindow).GetField("_inspection", flags)!.GetValue(window)!;
        Assert.That(inspection.SelectedKey, Is.EqualTo(SampleKey.Of(sample)));
        var status = typeof(MainWindow).GetField("_operationStatus", flags)!;
        Assert.That(status.GetValue(window), Is.EqualTo(updateRestart
            ? "Restored history and session usage after updating."
            : $"Restored {history.Entries.Count} history samples; session Usage starts fresh."));
        restore.Invoke(window, [restart, files, history with { Error = "History load warning" }]);
        Assert.That(status.GetValue(window), Is.EqualTo("History load warning"));
    }

}

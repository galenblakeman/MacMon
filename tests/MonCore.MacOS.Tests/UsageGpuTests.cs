using System.Diagnostics;
using System.Reflection;
using Avalonia.Controls;
using Avalonia.Headless.NUnit;
using Avalonia.Interactivity;
using MacMon;
using MonCore.Monitoring;
using NUnit.Framework;

namespace MonCore.MacOS.Tests;

public sealed class UsageGpuTests
{
    private static AppUsage App(string name, double? gpu, long cpu = 0, bool bundle = true) =>
        new(name, name, bundle ? $"/Applications/{name}.app/Contents/MacOS/{name}" : $"/usr/bin/{name}",
            "", "", cpu, 0, gpu, 1, 0, false, null);

    [Test]
    public void GpuSharesUseTheWholePeriodBeforeSearchAppFiltersAndLimits()
    {
        AppUsage[] apps = [App("small", 1, 999), App("large", 3, bundle: false), App("missing", null), App("zero", 0)];
        var rows = UsagePresentation.Rows(apps, 0, "", UsageSort.Gpu);
        Assert.That(rows.Select(r => r.Name), Is.EqualTo(new[] { "large", "small", "zero", "missing" }));
        Assert.That(rows.Select(r => r.Gpu), Is.EqualTo(new[] { "75.0%", "25.0%", "0.0%", "—" }));
        Assert.That(rows.Where(r => r.GpuPercent.HasValue).Sum(r => r.GpuPercent!.Value), Is.EqualTo(100));
        Assert.That(UsagePresentation.Rows(apps, 0, "small", UsageSort.Gpu).Single().Gpu, Is.EqualTo("25.0%"));
        Assert.That(UsagePresentation.Rows(apps, 0, "", UsageSort.Gpu, 5, appsOnly: true).First().Gpu, Is.EqualTo("25.0%"));
        Assert.That(UsagePresentation.Rows(apps, 0, "", UsageSort.Gpu, ascending: true).Select(r => r.Name),
            Is.EqualTo(new[] { "zero", "small", "large", "missing" }));
        Assert.That(rows[0].Processes, Is.EqualTo("1 (0)"), "Exited apps retain their observed GPU time");
    }

    [Test]
    public void MissingGpuTimeIsUnavailableAndARealZeroStaysZero()
    {
        Assert.That(UsagePresentation.Rows([App("missing", null)], 0, "", UsageSort.Gpu).Single().Gpu, Is.EqualTo("—"));
        var rows = UsagePresentation.Rows([App("missing", null), App("zero", 0)], 0, "", UsageSort.Gpu);
        Assert.That(rows.Select(r => r.Gpu), Is.EqualTo(new[] { "0.0%", "—" }));
        foreach (var invalid in new[] { -1d, double.NaN, double.PositiveInfinity })
            Assert.That(UsagePresentation.Rows([App("invalid", invalid)], 0, "", UsageSort.Gpu).Single().Gpu, Is.EqualTo("—"));
    }

    [Test]
    public void CopyIncludesGpuAndLeavesTheCpuAttributionGpuUnavailable()
    {
        var rows = UsagePresentation.Rows([App("small", 1), App("large", 3)], 0, "small", UsageSort.Gpu);
        var report = UsagePresentation.Report(rows, DateTimeOffset.UnixEpoch, new(0, 0));
        Assert.That(report, Does.Contain("Busy share\tGPU %\tI/O"));
        Assert.That(report, Does.Contain("small\t0:00:00\t—\t25.0%\t"));
        Assert.That(report.Split('\n').Last().Split('\t'), Has.Length.EqualTo(8));
        Assert.That(report.Split('\n').Last().Split('\t')[3], Is.EqualTo("—"));
    }

    [Test]
    public void LiveCapturedAndPersistedDailyPeriodsUseAccumulatedGpuTime()
    {
        var sample = new MonitorSample(DateTimeOffset.UnixEpoch.AddHours(12), 10,
            [Process(1, 25), Process(2, 75)], 0, MonotonicTimestamp: Stopwatch.Frequency)
        { IndependentProcessReadings = true, IntervalSeconds = 1, IntervalCpuTicks = TimeSpan.TicksPerSecond };
        var ledger = new UsageLedger(sample.Timestamp.AddSeconds(-1), MacFrameSource.IdentityPolicy);
        var history = new UsageHistory(identityPolicy: MacFrameSource.IdentityPolicy);
        var archive = new UsageArchive(TimeZoneInfo.Utc, MacFrameSource.IdentityPolicy);
        ledger.Add(sample); history.Add(sample); archive.Add(sample);
        var captured = history.Query(sample, 60)!;
        var restored = UsageArchive.Restore(archive.Export(), MacFrameSource.IdentityPolicy);
        var daily = restored.Query(DateOnly.FromDateTime(sample.Timestamp.DateTime), DateOnly.FromDateTime(sample.Timestamp.DateTime)).Period;
        foreach (var apps in new[] { ledger.Apps, captured.Apps, daily.Apps })
        {
            var rows = UsagePresentation.Rows(apps, 0, "", UsageSort.Gpu, archived: true);
            Assert.That(rows.Select(r => r.Gpu), Is.EqualTo(new[] { "75.0%", "25.0%" }));
        }
        static ProcessUsage Process(int pid, double gpu) => new(pid, pid, $"app{pid}", 1)
        { LifetimeDomain = ProcessLifetimeDomain.UnixMicroseconds, ImagePath = $"/app{pid}", GpuPercent = gpu };
    }

    [AvaloniaTest]
    public void UsageGpuHeaderSelectsTheMenuSortAndSavesItsStableId()
    {
        var main = new MainWindow();
        var gpu = main.FindControl<Button>("UsageGpuHeader")!;
        Assert.That(Grid.GetColumn(gpu), Is.EqualTo(Grid.GetColumn(main.FindControl<Button>("UsageShareHeader")!) + 1));
        gpu.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var combo = main.FindControl<ComboBox>("UsageSortBox")!;
        Assert.That((combo.SelectedItem as ComboBoxItem)?.Content, Is.EqualTo("GPU %"));
        Assert.That(gpu.Content?.ToString(), Is.EqualTo("GPU % ▾"));
        Assert.That(ToolTip.GetTip(gpu)?.ToString(), Does.Contain("Share of observed GPU time"));
        var saved = (MacPreferences)typeof(MainWindow).GetMethod("PreferencesSnapshot", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(main, null)!;
        Assert.That(saved.Normalized(null).UsageSort, Is.EqualTo(6));
    }
}

using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.NUnit;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using MacMon;
using MonCore.Monitoring;
using NUnit.Framework;

namespace MonCore.MacOS.Tests;

public sealed class HistoryTrendSummaryTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 5, 12, 0, 0, TimeSpan.Zero);
    private static ResourceTrendValue Value(double average, ResourceTrendBreak reason = ResourceTrendBreak.None, string device = "") =>
        new(average * 30, 30, average, average, device, reason) { DeviceId = device, DeviceLabel = device, PeakUtcTicks = Start.UtcTicks };
    private static ResourceTrendBucket Bucket(params (ResourceTrendMetric Metric, ResourceTrendValue Value)[] values) =>
        new(Start, values.ToDictionary(pair => pair.Metric, pair => pair.Value));
    private static void Set(TrendsView view, ResourceTrendMetric metric, ResourceTrendBucket bucket, DateTimeOffset? end = null)
    {
        view.Update(new(3, end ?? Start.AddMinutes(1), [bucket]), null, false);
        view.FindControl<ComboBox>("TrendMetric")!.SelectedIndex = Array.IndexOf(TrendsView.Metrics, metric);
    }
    private static string Summary(TrendsView view) => view.FindControl<TextBlock>("TrendSelection")!.Text!;

    [AvaloniaTest]
    public void BreakAnnotationsRemainVisibleWhenAmbiguousValuesCannotBeDisplayed()
    {
        var view = new TrendsView();
        foreach (var (reason, label) in new[] { (ResourceTrendBreak.ResourceChanged, "Source changed"), (ResourceTrendBreak.ClockChanged, "Clock changed"),
            (ResourceTrendBreak.CollectionRestart, "Collection restarted") })
        {
            Set(view, ResourceTrendMetric.Cpu, Bucket((ResourceTrendMetric.Cpu, Value(25, reason))));
            Assert.That(Summary(view), Does.Contain(label));
            Assert.That(view.FindControl<Button>("CopyTrends")!.IsEnabled, Is.True);
            if (reason != ResourceTrendBreak.CollectionRestart)
                Assert.That(Summary(view), Does.Contain("Unavailable").And.Not.Contain("25.00"));
            else Assert.That(Summary(view), Does.Contain("25.00 %"));
        }
    }

    [AvaloniaTest]
    public void InProgressUsesTheFrozenArchiveEndAndClearsAtTheExactMinuteBoundary()
    {
        var view = new TrendsView(); var bucket = Bucket((ResourceTrendMetric.Cpu, Value(25)));
        Set(view, ResourceTrendMetric.Cpu, bucket, Start.AddSeconds(30));
        Assert.That(Summary(view), Does.Contain("Minute in progress"));
        Set(view, ResourceTrendMetric.Cpu, bucket, Start.AddMinutes(1));
        Assert.That(Summary(view), Does.Not.Contain("Minute in progress"));
        view.Update(new(3, Start.AddMinutes(1).AddSeconds(15), [bucket, bucket with { StartUtc = Start.AddMinutes(1) }]), null, false);
        view.FindControl<TrendChart>("Plot")!.Select(0); Assert.That(Summary(view), Does.Not.Contain("Minute in progress"));
        view.FindControl<TrendChart>("Plot")!.Select(1); Assert.That(Summary(view), Does.Contain("Minute in progress"));
        view.FindControl<TrendChart>("Plot")!.Select(-1); Assert.That(Summary(view), Is.EqualTo("No retained observations"));
        view.Update(null, null, false); Assert.That(Summary(view), Does.Not.Contain("Minute in progress"));
    }

    [AvaloniaTest]
    public void MemorySummaryAddsIndependentPercentageWithoutApplyingByteUnitsToIt()
    {
        var view = new TrendsView();
        Set(view, ResourceTrendMetric.MemoryBytes, Bucket((ResourceTrendMetric.MemoryBytes, Value(2147483648)), (ResourceTrendMetric.MemoryPercent, Value(55.5))));
        Assert.That(Summary(view), Does.Contain("Memory %: 55.5%"));
        Set(view, ResourceTrendMetric.MemoryBytes, Bucket((ResourceTrendMetric.MemoryBytes, Value(2147483648))));
        Assert.That(Summary(view), Does.Contain("Memory %: Unavailable").And.Not.Contain("55.5%"));
        Set(view, ResourceTrendMetric.Cpu, Bucket((ResourceTrendMetric.Cpu, Value(25))));
        Assert.That(Summary(view), Does.Not.Contain("Memory %:"));
    }

    [AvaloniaTest]
    public void DiskSupplementsKeepSlotsAndSourcesSeparateAndPreserveDirectionalUnknowns()
    {
        var view = new TrendsView();
        var bucket = Bucket((ResourceTrendMetric.PrimaryDiskActive, Value(20, device: "disk0")),
            (ResourceTrendMetric.PrimaryDiskRead, Value(1000, device: "disk0")), (ResourceTrendMetric.PrimaryDiskWrite, Value(2000, device: "disk0")),
            (ResourceTrendMetric.SecondaryDiskActive, Value(30, device: "disk1")), (ResourceTrendMetric.SecondaryDiskRead, Value(3000, device: "disk1")),
            (ResourceTrendMetric.SecondaryDiskWrite, Value(4000, device: "disk1")));
        Set(view, ResourceTrendMetric.PrimaryDiskActive, bucket);
        Assert.That(Summary(view), Does.Contain("Disk read: 1.0 KB/s").And.Contain("Disk write: 2.0 KB/s").And.Not.Contain("Disk 2 read:"));
        Set(view, ResourceTrendMetric.SecondaryDiskActive, bucket);
        Assert.That(Summary(view), Does.Contain("Disk 2 read: 3.0 KB/s").And.Contain("Disk 2 write: 4.0 KB/s").And.Not.Contain("Disk read:"));
        Set(view, ResourceTrendMetric.PrimaryDiskActive, Bucket((ResourceTrendMetric.PrimaryDiskActive, Value(20, device: "disk0")),
            (ResourceTrendMetric.PrimaryDiskRead, Value(1000, device: "disk1")), (ResourceTrendMetric.PrimaryDiskWrite, Value(2000, ResourceTrendBreak.ClockChanged, "disk0"))));
        Assert.That(Summary(view), Does.Contain("Disk read: Unavailable").And.Contain("Disk write: Unavailable · Clock changed").And.Not.Contain("KB/s"));
    }

    [AvaloniaTest]
    public void NetworkDirectionsHaveTheirOwnBreakAnnotationsAndShareOneMinuteIndicator()
    {
        var view = new TrendsView();
        Set(view, ResourceTrendMetric.Receive, Bucket((ResourceTrendMetric.Receive, Value(1000, ResourceTrendBreak.ResourceChanged)),
            (ResourceTrendMetric.Send, Value(2000, ResourceTrendBreak.CollectionRestart))), Start.AddSeconds(30));
        Assert.That(Summary(view), Does.Contain("Receive: Unavailable · Source changed").And.Contain("Collection restarted"));
        Assert.That(Summary(view).Split("Minute in progress").Length - 1, Is.EqualTo(1));
        Set(view, ResourceTrendMetric.Send, Bucket((ResourceTrendMetric.Send, Value(2000, ResourceTrendBreak.ClockChanged))));
        Assert.That(Summary(view), Does.Contain("Unavailable · Clock changed"));
    }

    [AvaloniaTest]
    public void AnnotatedTrendSummariesRenderAcrossLanguagesAndThemes()
    {
        var output = Environment.GetEnvironmentVariable("MACMON_RENDER_OUTPUT"); if (output is not null) Directory.CreateDirectory(output);
        var bucket = Bucket((ResourceTrendMetric.PrimaryDiskActive, Value(20, ResourceTrendBreak.CollectionRestart, "External SSD")),
            (ResourceTrendMetric.PrimaryDiskRead, Value(1048576, device: "External SSD")),
            (ResourceTrendMetric.PrimaryDiskWrite, Value(2097152, ResourceTrendBreak.ClockChanged, "External SSD")),
            (ResourceTrendMetric.MemoryBytes, Value(2147483648)), (ResourceTrendMetric.MemoryPercent, Value(55.5)));
        try
        {
            foreach (var language in LocalizationTests.SupportedLanguages)
            foreach (var theme in new[] { "Light", "Dark" })
            {
                UiText.Apply(language); ((App)Application.Current!).ApplyAppearance(theme, "Classic");
                var window = new HistoryWindow(IncidentWorkspace.Capture([], [], null), trends: new(3, Start.AddSeconds(30), [bucket])) { Width = 1000, Height = 760 };
                window.Show(); window.FindControl<TabControl>("HistoryMode")!.SelectedIndex = 1;
                var view = window.FindControl<TrendsView>("Trends")!;
                try
                {
                    foreach (var metric in new[] { ResourceTrendMetric.PrimaryDiskActive, ResourceTrendMetric.MemoryBytes })
                    {
                        view.FindControl<ComboBox>("TrendMetric")!.SelectedIndex = Array.IndexOf(TrendsView.Metrics, metric);
                        Dispatcher.UIThread.RunJobs();
                        Assert.That(Summary(view), Does.Contain(UiText.Get("Minute in progress")));
                        if (output is not null)
                        { using var bitmap = new RenderTargetBitmap(new PixelSize(1000, 760)); bitmap.Render(window); bitmap.Save(Path.Combine(output, $"trend-summary-{metric}-{language}-{theme}.png"), PngBitmapEncoderOptions.Default); }
                    }
                }
                finally { window.Close(); }
            }
        }
        finally { UiText.Apply("en"); ((App)Application.Current!).ApplyAppearance("Dark", "Classic"); }
    }
}

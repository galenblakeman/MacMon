using System.Diagnostics;
using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.NUnit;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using MacMon;
using MonCore.Monitoring;
using NUnit.Framework;

namespace MonCore.MacOS.Tests;

public sealed class UsagePeriodUiTests
{
    private static T Field<T>(MainWindow window, string name) => (T)typeof(MainWindow).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!;
    [AvaloniaTest]
    public async Task ArchiveAndCapturedPeriodsNeverBorrowLiveSessionTotals()
    {
        var main = new MainWindow();
        Field<WindowViewState>(main, "_viewState").SetMode(false);
        main.FindControl<TabControl>("DataTabs")!.SelectedIndex = 3;
        var session = Field<MonitorSession>(main, "_session");
        var folder = Path.Combine(Path.GetTempPath(), "macmon-period-ui-" + Guid.NewGuid());
        var archive = new LongTermHistory(folder, "boot-test");
        typeof(MainWindow).GetField("_archives", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(main, archive);
        await archive.Load();
        var now = DateTimeOffset.Now;
        MonitorSample Sample(int second, double cpu) => new(now.AddSeconds(second), 50,
            [new(42, 100, "worker", cpu) { ImagePath = "/Applications/Period.app/Contents/MacOS/Period", LifetimeDomain = ProcessLifetimeDomain.UnixMicroseconds }],
            0, MonotonicTimestamp: (second + 100L) * Stopwatch.Frequency)
        { IntervalSeconds = 1, IntervalCpuTicks = TimeSpan.TicksPerSecond };
        var past = Sample(0, 10); var live = Sample(1, 80);
        session.Record(past, past); session.Record(live, live);
        // The archive deliberately has different totals from the session.
        archive.Record(past);
        void Update() => typeof(MainWindow).GetMethod("UpdateUsage", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(main, null);
        try
        {
            main.FindControl<ComboBox>("UsageScope")!.SelectedIndex = 1;
            main.FindControl<CalendarDatePicker>("UsageDate")!.SelectedDate = now.Date;
            Update();
            var archived = ((IEnumerable<UsageRow>)main.FindControl<ListBox>("UsageList")!.ItemsSource!).Single();
            Assert.That(archived.App.CpuTicks, Is.EqualTo(TimeSpan.TicksPerSecond / 10));
            Assert.That(archived.Processes, Is.EqualTo("1"));
            foreach (var boundary in new[] { DateTime.MinValue, DateTime.MaxValue })
            {
                main.FindControl<CalendarDatePicker>("UsageDate")!.SelectedDate = boundary;
                Assert.DoesNotThrow(Update);
                Assert.That(main.FindControl<Button>("CopyUsage")!.IsEnabled, Is.False);
            }
            main.FindControl<CalendarDatePicker>("UsageDate")!.SelectedDate = now.Date; Update();
            Assert.That(main.FindControl<Button>("ResetUsage")!.IsEnabled, Is.False);
            main.FindControl<ComboBox>("UsageScope")!.SelectedIndex = 0;
            Field<HistoryInspection>(main, "_inspection").Select(past); Update();
            Assert.That(Field<UsagePeriod>(main, "_usagePeriod").Apps.Single().CpuTicks, Is.EqualTo(TimeSpan.TicksPerSecond / 10));
            // A resource-only restored sample has no period Usage; it must not show live totals.
            var unavailable = Sample(-10, 1); session.Record(unavailable);
            Field<HistoryInspection>(main, "_inspection").Select(unavailable); Update();
            Assert.That(main.FindControl<ListBox>("UsageList")!.ItemsSource, Is.Empty);
            Assert.That(main.FindControl<Button>("CopyUsage")!.IsEnabled, Is.False);
        }
        finally { await archive.Complete(); Directory.Delete(folder, true); }
    }

    [AvaloniaTest]
    public void TrendsRenderBothRangesInEveryLanguageAndPreserveMissingMetricCoverage()
    {
        var end = DateTimeOffset.UtcNow;
        var state = new ResourceTrendArchiveState(3, end,
            [new(end.AddMinutes(-2), new Dictionary<ResourceTrendMetric, ResourceTrendValue>
            { [ResourceTrendMetric.Cpu] = new(600, 60, 5, 20, "cpu", ResourceTrendBreak.CollectionRestart) })]);
        var output = Environment.GetEnvironmentVariable("MACMON_RENDER_OUTPUT");
        if (output is not null) Directory.CreateDirectory(output);
        try
        {
            foreach (var language in LocalizationTests.SupportedLanguages)
            foreach (var theme in new[] { "Light", "Dark" })
            {
                UiText.Apply(language); ((App)Application.Current!).ApplyAppearance(theme, "Classic");
                var window = new TrendsWindow(state) { Width = 800, Height = 600 };
                window.Show(); Dispatcher.UIThread.RunJobs();
                try
                {
                    Assert.That(window.FindControl<TextBox>("TrendDetails")!.Text, Does.Contain("20.00"));
                    window.FindControl<ComboBox>("TrendRange")!.SelectedIndex = 1;
                    Assert.That(window.FindControl<Button>("CopyTrends")!.IsEnabled, Is.True);
                    if (output is not null)
                    {
                        using var bitmap = new RenderTargetBitmap(new PixelSize(800, 600)); bitmap.Render(window);
                        bitmap.Save(Path.Combine(output, $"trends-{language}-{theme}.png"), PngBitmapEncoderOptions.Default);
                    }
                    window.FindControl<ComboBox>("TrendMetric")!.SelectedIndex = 11;
                    Assert.That(window.FindControl<Button>("CopyTrends")!.IsEnabled, Is.False);
                    Assert.That(window.FindControl<TextBox>("TrendDetails")!.Text!.Split('\n'), Has.Length.EqualTo(2));
                }
                finally { window.Close(); }
            }
        }
        finally { UiText.Apply("en"); ((App)Application.Current!).ApplyAppearance("Dark", "Classic"); }
    }
}

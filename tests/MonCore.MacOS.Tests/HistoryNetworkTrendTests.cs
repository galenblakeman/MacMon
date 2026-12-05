using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.NUnit;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using MacMon;
using MonCore.Monitoring;
using NUnit.Framework;

namespace MonCore.MacOS.Tests;

public sealed class HistoryNetworkTrendTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 5, 12, 0, 0, TimeSpan.Zero);
    private static ResourceTrendValue Value(double average, double peak, double seconds = 60) => new(average * seconds, seconds, 0, peak, "en0", ResourceTrendBreak.None)
        { DeviceId = "en0", DeviceLabel = "Wi-Fi", PeakUtcTicks = Start.UtcTicks };
    private static ResourceTrendBucket Bucket(int minute, bool receive = true, bool send = true, NetworkProbeMinute[]? probes = null) => new(
        Start.AddMinutes(minute), new Dictionary<ResourceTrendMetric, ResourceTrendValue>())
        { Values = new Dictionary<ResourceTrendMetric, ResourceTrendValue>(new[] {
            new KeyValuePair<ResourceTrendMetric, ResourceTrendValue>(ResourceTrendMetric.Receive, Value(1048576, 2097152)),
            new KeyValuePair<ResourceTrendMetric, ResourceTrendValue>(ResourceTrendMetric.Send, Value(5242880, 10485760)) }.Where(pair => pair.Key == ResourceTrendMetric.Receive ? receive : send)), NetworkProbes = probes };
    private static ResourceTrendArchiveState State(params ResourceTrendBucket[] buckets) => new(3, buckets[^1].StartUtc.AddMinutes(1), buckets);
    private static NetworkProbeMinute[] Probes(string target = "test.example") => [new(target, 2, 1, 3, 40, 30)];
    private static void Metric(TrendsView view, ResourceTrendMetric metric) => view.FindControl<ComboBox>("TrendMetric")!.SelectedIndex = Array.IndexOf(TrendsView.Metrics, metric);

    [AvaloniaTest]
    public void ReceiveOverlaySharesTheLargerDirectionalScaleAndSendOnlyValuesRemainVisible()
    {
        var chart = new TrendChart();
        chart.Set([Bucket(0)], ResourceTrendMetric.Receive, Start, Start.AddHours(1), 1d / 1048576);
        Assert.That(chart.SeriesMetrics, Is.EqualTo(new[] { ResourceTrendMetric.Receive, ResourceTrendMetric.Send }));
        Assert.That(chart.PlotMaximum, Is.EqualTo(10));
        chart.Set([Bucket(0, receive: false)], ResourceTrendMetric.Receive, Start, Start.AddHours(1), 1d / 1048576);
        Assert.That(chart.PlotMaximum, Is.EqualTo(10));
        chart.Set([Bucket(0)], ResourceTrendMetric.Send, Start, Start.AddHours(1), 1d / 1048576);
        Assert.That(chart.SeriesMetrics, Is.EqualTo(new[] { ResourceTrendMetric.Send }));
    }

    [Test]
    public void DirectionalConnectionsRejectSparsePartialAndChangedSourceMinutes()
    {
        var first = Bucket(0); var next = Bucket(1); var value = first.Values[ResourceTrendMetric.Send];
        Assert.That(TrendChart.CanConnect(first, value, next, value), Is.True);
        Assert.That(TrendChart.CanConnect(first, value, Bucket(2), value), Is.False);
        Assert.That(TrendChart.CanConnect(first, value, next, value with { ObservedSeconds = 20 }), Is.False);
        Assert.That(TrendChart.CanConnect(first, value, next, value with { DeviceId = "en1" }), Is.False);
        Assert.That(TrendChart.CanConnect(first, value, next, value with { Break = ResourceTrendBreak.CollectionRestart }), Is.False);
    }

    [AvaloniaTest]
    public void TimeoutMarksDoNotRequireTrafficAndAreBoundedToVisiblePixelColumns()
    {
        var chart = new TrendChart();
        var buckets = Enumerable.Range(0, 60).Select(i => Bucket(i, false, false, Probes())).ToArray();
        chart.Set(buckets, ResourceTrendMetric.Receive, Start, Start.AddHours(1), 1);
        Assert.That(chart.TimeoutColumns(10), Has.Length.EqualTo(10));
        chart.Set([Bucket(-1, false, false, Probes()), Bucket(1, false, false, Probes()), Bucket(60, false, false, Probes())],
            ResourceTrendMetric.Receive, Start, Start.AddHours(1), 600);
        Assert.That(chart.TimeoutColumns(600), Is.EqualTo(new[] { 10 }));
        chart.Set(buckets, ResourceTrendMetric.Cpu, Start, Start.AddHours(1), 1);
        Assert.That(chart.TimeoutColumns(600), Is.Empty);
    }

    [AvaloniaTest]
    public void SelectedMinuteProbesFollowNavigationAndNeverBorrowFromAnotherMinuteOrMetric()
    {
        var view = new TrendsView(); var host = new Window { Content = view }; host.Show();
        try
        {
            view.Update(State(Bucket(0, probes: Probes("first.example")), Bucket(1, false, true, Probes("second.example")), Bucket(2)), null, false);
            Metric(view, ResourceTrendMetric.Receive);
            var plot = view.FindControl<TrendChart>("Plot")!; plot.Select(0);
            var summary = view.FindControl<TextBlock>("TrendProbeSummary")!;
            Assert.That(summary.Text, Does.Contain("first.example").And.Contain("20.0 ms").And.Contain("peak 30").And.Contain("timeouts 1").And.Contain("unavailable 3"));
            Assert.That(view.FindControl<TextBlock>("TrendSelection")!.Text, Does.Contain("Receive:").And.Contain("Send:").And.Contain("5.00 MiB/s"));
            plot.Move(1);
            Assert.That(summary.Text, Does.Contain("second.example").And.Not.Contain("first.example"));
            Assert.That(view.FindControl<TextBlock>("TrendSelection")!.Text, Does.Contain("Receive: Unavailable"));
            Assert.That(view.FindControl<Button>("CopyTrends")!.IsEnabled, Is.True);
            plot.Move(1); Assert.That(summary.Text, Is.EqualTo("No probes recorded for this minute."));
            plot.Select(-1); Assert.That(view.FindControl<Expander>("TrendProbeDetails")!.IsVisible, Is.False); Assert.That(summary.Text, Is.Empty);
            Metric(view, ResourceTrendMetric.Cpu); Assert.That(summary.Text, Is.Empty);
            view.Update(new(3, Start.AddHours(1), []), null, false); Assert.That(summary.Text, Is.Empty);
        }
        finally { host.Close(); }
    }

    [AvaloniaTest]
    public void ProbeOnlyMinutesHaveDetailsAndCopySupportWithoutInventingThroughput()
    {
        var view = new TrendsView(); view.Update(State(Bucket(0, false, false, Probes())), null, false); Metric(view, ResourceTrendMetric.Receive);
        Assert.That(view.FindControl<TextBlock>("TrendSelection")!.Text, Does.Contain("Receive: Unavailable").And.Contain("Send: Unavailable"));
        Assert.That(view.FindControl<Button>("CopyTrends")!.IsEnabled, Is.True);
        Assert.That(view.FindControl<TextBlock>("TrendProbeSummary")!.Text, Does.Contain("test.example"));
    }

    [AvaloniaTest]
    public void DetailedHistoryTimeoutMarksSelectTheirExactRetainedObservation()
    {
        MonitorSample Sample(int second, NetworkProbeOutcome outcome) => new(Start.AddSeconds(second), 10, [], 0, MonotonicTimestamp: (second + 1L) * Stopwatch.Frequency)
        { Resources = new() { NetworkProbe = new("test.example", outcome, outcome == NetworkProbeOutcome.Reply ? 3 : null), ReceiveBytesPerSecond = 1000, SendBytesPerSecond = 2000 } };
        var samples = new[] { Sample(0, NetworkProbeOutcome.Timeout), Sample(5, NetworkProbeOutcome.Reply), Sample(10, NetworkProbeOutcome.Timeout) with { IsGap = true } };
        var workspace = IncidentWorkspace.Capture(samples, [], samples[1], CaptureMetric.Network);
        var window = new HistoryWindow(workspace) { Width = 1100, Height = 850 }; window.Show(); Dispatcher.UIThread.RunJobs();
        try
        {
            var chart = window.FindControl<CpuChart>("Timeline")!;
            Assert.That(chart.HistoryProbeTimeouts.ToArray(), Is.EqualTo(new[] { samples[0] }));
            var plot = ResourceCharts.Plot(chart.Panels.Single());
            var x = plot.Right - (ProcessRanking.Moment(samples[^1]) - ProcessRanking.Moment(samples[0])) / chart.RangeSeconds * plot.Width;
            var point = chart.TranslatePoint(new Point(x, plot.Y + 31), window)!.Value;
            window.MouseDown(point, MouseButton.Left); window.MouseUp(point, MouseButton.Left);
            Assert.That(workspace.Index, Is.Zero);
            Assert.That(window.FindControl<TextBlock>("SelectedProbeDetails")!.Text, Does.Contain("Timed out; ICMP may be filtered"));
            window.FindControl<ComboBox>("MetricChoice")!.SelectedIndex = 0;
            Assert.That(chart.HistoryProbeTimeouts, Is.Empty); Assert.That(window.FindControl<TextBlock>("SelectedProbeDetails")!.IsVisible, Is.False);
        }
        finally { window.Close(); }
    }

    [AvaloniaTest]
    public void NetworkTrendsAndProbeSelectionRenderAcrossAllLanguagesAndThemes()
    {
        var output = Environment.GetEnvironmentVariable("MACMON_RENDER_OUTPUT"); if (output is not null) Directory.CreateDirectory(output);
        var buckets = Enumerable.Range(0, 1440).Where(i => i is < 300 or > 340).Select(i => Bucket(i, receive: i % 30 != 0, probes: i % 11 == 0 ? Probes() : null)).ToArray();
        try
        {
            foreach (var language in LocalizationTests.SupportedLanguages)
            foreach (var theme in new[] { "Light", "Dark" })
            {
                UiText.Apply(language); ((App)Application.Current!).ApplyAppearance(theme, "Classic");
                var window = new HistoryWindow(IncidentWorkspace.Capture([], [], null), trends: State(buckets)) { Width = 1100, Height = 950 };
                window.Show(); window.FindControl<TabControl>("HistoryMode")!.SelectedIndex = 1;
                var view = window.FindControl<TrendsView>("Trends")!; Metric(view, ResourceTrendMetric.Receive); view.FindControl<TrendChart>("Plot")!.Select(11);
                Dispatcher.UIThread.RunJobs();
                try
                {
                    Assert.That(view.FindControl<TextBlock>("TrendProbeSummary")!.Text, Does.Contain("test.example"));
                    Assert.That(view.FindControl<TextBlock>("TrendLegend")!.Text, Is.EqualTo(UiText.Get("Receive (solid) · Send (dashed) · Minute ranges and peaks · Top marks: probe timeouts")));
                    if (output is not null)
                    { using var bitmap = new RenderTargetBitmap(new PixelSize(1100, 950)); bitmap.Render(window); bitmap.Save(Path.Combine(output, $"history-network-trends-{language}-{theme}.png"), PngBitmapEncoderOptions.Default); }
                }
                finally { window.Close(); }
            }
        }
        finally { UiText.Apply("en"); ((App)Application.Current!).ApplyAppearance("Dark", "Classic"); }
    }
}

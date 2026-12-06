using Avalonia.Controls;
using Avalonia.Headless.NUnit;
using MacMon;
using MonCore.Monitoring;
using NUnit.Framework;

namespace MonCore.MacOS.Tests;

public sealed class SamplingAndHistoryWorkflowTests
{
    [Test]
    public void TrendNavigationUsesEachMetricAndSuppressesAllValuesAcrossGaps()
    {
        var sample = TablePresentationTests.Sample() with { TotalCpuPercent = 12, Resources = new()
        {
            TotalMemoryBytes = 100, UsedMemoryBytes = 80, DiskActivePercent = 3, DiskReadBytesPerSecond = 4,
            DiskWriteBytesPerSecond = 5, SecondaryDiskActivePercent = 6, SecondaryDiskReadBytesPerSecond = 7,
            SecondaryDiskWriteBytesPerSecond = 8, ReceiveBytesPerSecond = 9, SendBytesPerSecond = 10, GpuPercent = 11,
            CpuTemperature = new(Guid.NewGuid(), "cpu", "CPU", "sensor", "CPU", 70, "fixture")
        } };
        var expected = new Dictionary<ResourceTrendMetric, double?>
        {
            [ResourceTrendMetric.Cpu] = 12, [ResourceTrendMetric.MemoryBytes] = 80, [ResourceTrendMetric.MemoryPercent] = 80,
            [ResourceTrendMetric.PrimaryDiskActive] = 3, [ResourceTrendMetric.PrimaryDiskRead] = 4, [ResourceTrendMetric.PrimaryDiskWrite] = 5,
            [ResourceTrendMetric.SecondaryDiskActive] = 6, [ResourceTrendMetric.SecondaryDiskRead] = 7, [ResourceTrendMetric.SecondaryDiskWrite] = 8,
            [ResourceTrendMetric.Receive] = 9, [ResourceTrendMetric.Send] = 10, [ResourceTrendMetric.Gpu] = 11,
            [ResourceTrendMetric.CpuTemperature] = 70, [ResourceTrendMetric.GpuTemperature] = null,
            [ResourceTrendMetric.PrimaryDiskTemperature] = null, [ResourceTrendMetric.SecondaryDiskTemperature] = null
        };
        foreach (var (metric, value) in expected)
        {
            Assert.That(HistoryTrendNavigation.Value(sample, metric), Is.EqualTo(value), metric.ToString());
            Assert.That(HistoryTrendNavigation.Value(sample with { IsGap = true }, metric), Is.Null, metric.ToString());
        }
    }

    [AvaloniaTest]
    [TestCase(false)]
    [TestCase(true)]
    public async Task EventReaderFailuresCompleteWithExplicitCoverageAndAllowClosing(bool timeout)
    {
        var sample = TablePresentationTests.Sample(); var workspace = IncidentWorkspace.Capture([sample], [], sample);
        Exception error = timeout ? new TimeoutException() : new IOException("unreadable fixture");
        var window = new HistoryWindow(workspace, eventReader: (_, _, _) => Task.FromException<IncidentEventResult>(error));
        try
        {
            window.Show(); await window.EventsTask;
            var coverage = workspace.Snapshot().WindowsEvents.Coverage;
            Assert.That(coverage.Select(c => c.Log), Is.EquivalentTo(new[] { "Application", "System" }));
            Assert.That(coverage.All(c => c.Status == (timeout ? IncidentEventCoverageStatus.TimedOut : IncidentEventCoverageStatus.Unreadable)), Is.True);
            Assert.That(window.FindControl<TextBlock>("EventCoverage")!.Text, Does.Not.Contain("Reading"));
        }
        finally { window.Close(); }
    }
}

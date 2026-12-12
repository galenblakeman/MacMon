using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Headless.NUnit;
using MacMon;
using MonCore.Monitoring;
using NUnit.Framework;

namespace MonCore.MacOS.Tests;

public sealed class NativeParityFollowupTests
{
    [Test]
    public void ConnectionNamesDescribeValuesWithoutRecordInternalsOrPaths()
    {
        UiText.Apply("en");
        var row = ConnectionsPresentation.All(ConnectionsTests.Fixture(), [])[0];
        Assert.That(row.ToString(), Does.Contain(row.Name).And.Contain("PID " + row.Pids)
            .And.Contain("TCP ≈ ").And.Contain("Receive/s: Unavailable").And.Contain("Partial coverage"));
        Assert.That(row.ToString(), Does.Not.Contain("ConnectionRow").And.Not.Contain("ProcessUsage").And.Not.Contain(row.Path));
        var traffic = row with { EndpointCountsAvailable = false, Incomplete = false,
            ReceiveRateValue = 1234, SendRateValue = 0, ReceivedBytes = 5000, SentBytes = 0, TrafficIncomplete = true };
        Assert.That(traffic.ToString(), Does.Contain("TCP Unavailable").And.Contain("UDP Unavailable")
            .And.Contain("Receive/s: ≈ ").And.Contain("Sent ≈ 0").And.Contain("Incomplete"));
        Assert.That(traffic.ToString(), Does.Not.Contain("process descriptors"));
    }

    [AvaloniaTest]
    [TestCase(false, false)]
    [TestCase(false, true)]
    [TestCase(true, false)]
    [TestCase(true, true)]
    public async Task HistoryThermalOverlayFollowsDisplayedRecording(bool saved, bool fahrenheit)
    {
        var start = DateTimeOffset.UtcNow;
        MonitorSample Sample(int second, bool thermal = false, bool gap = false) =>
            new(start.AddSeconds(second), 10, [], 0, gap, (second + 1L) * Stopwatch.Frequency)
            { Resources = new() { CpuTemperature = thermal
                ? new(Guid.Parse("12345678-1234-1234-1234-123456789abc"), "cpu", "CPU", "sensor", "CPU", 70, "fixture") : null } };
        foreach (var samples in new[] { new[] { Sample(0), Sample(1) },
            new[] { Sample(0, true, true), Sample(1) },
            new[] { Sample(0), Sample(1, true), Sample(2, true, true) },
            new[] { Sample(0, true), Sample(1, true) } })
        {
            var workspace = IncidentWorkspace.Capture(samples, [], samples[0]);
            var folder = Directory.CreateTempSubdirectory("history-thermal-");
            if (saved) workspace = new(IncidentRecording.Load(IncidentLibrary.Save(workspace, folder.FullName)));
            var window = new HistoryWindow(workspace, openedRecording: saved, fahrenheit: fahrenheit);
            window.Show();
            try
            {
                var chart = window.FindControl<CpuChart>("Timeline")!;
                Assert.That(chart.SensorsEnabled, Is.EqualTo(samples.Any(s => !s.IsGap && s.Resources.CpuTemperature is not null)));
                Assert.That(chart.Fahrenheit, Is.EqualTo(fahrenheit));
                // Changing to a resource with no recorded sensor must not borrow CPU availability.
                window.FindControl<ComboBox>("MetricChoice")!.SelectedIndex = 5;
                Assert.That(chart.SensorsEnabled, Is.False);
                window.FindControl<ComboBox>("MetricChoice")!.SelectedIndex = 0;
                Assert.That(chart.SensorsEnabled, Is.EqualTo(samples.Any(s => !s.IsGap && s.Resources.CpuTemperature is not null)));
                Assert.That(SensorPresentation.Value(Sample(2, true, true), 0), Is.Null);
                Assert.That(SensorPresentation.Temperature(70, fahrenheit), Is.EqualTo(fahrenheit ? "158 °F" : "70 °C"));
            }
            finally { window.Close(); folder.Delete(true); }
        }
        await Task.CompletedTask;
    }
}

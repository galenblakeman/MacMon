using System.Diagnostics;
using MacMon.Cli;
using MacMon.Runtime;
using MonCore.Headless;
using MonCore.Monitoring;
using NUnit.Framework;

namespace MacMon.Hosts.Tests;

public sealed class TrafficWindowTests
{
    private static readonly ProcessUsage Owner = new(42, 100, "demo", 0)
        { LifetimeDomain = ProcessLifetimeDomain.UnixMicroseconds, ImagePath = "/App" };

    private static PublishedFrame Frame(long sequence, int elapsed, Guid session, int clockChange = 0)
    {
        var timestamp = (elapsed + 1L) * Stopwatch.Frequency;
        var sample = new MonitorSample(DateTimeOffset.UnixEpoch.AddHours(2).AddSeconds(elapsed + clockChange),
            0, [Owner], 0, MonotonicTimestamp: timestamp);
        var network = new ProcessNetworkFrame(timestamp, Stopwatch.Frequency, ProcessNetworkQuality.Provisional,
            [new ProcessNetworkReading(42, 100, elapsed * 10, elapsed * 5, 10, 5)
                { LifetimeDomain = Owner.LifetimeDomain, ImagePath = Owner.ImagePath, IsCurrent = true }])
            { ObservationSessionId = session, Owners = [Owner] };
        return new(sequence, new(sample) { ObservedNetwork = network }, timestamp);
    }

    private static MonCore.Terminal.TerminalTable Table(PublishedFrame[] history, PublishedFrame current, int period) =>
        InteractiveWatch.BuildConnectionGroups(current,
            new MacTraffic(current.Frame.ObservedNetwork!.ObservationSessionId, true, 0, "Provisional", "", "all", []),
            InteractiveWatch.TrafficBaseline(history, current, period), period, false, false, "", "received");

    [TestCase(-3600)]
    [TestCase(0)]
    [TestCase(3600)]
    public void OneMinuteTotalsIgnoreWallClockChanges(int clockChange)
    {
        var session = Guid.NewGuid();
        var history = new[] { Frame(1, 0, session), Frame(2, 60, session), Frame(3, 119, session), Frame(4, 120, session, clockChange) };
        var table = Table(history, history[^1], 60);
        Assert.That(table.Rows.Single().Cells[5..], Is.EqualTo(new[] { "600", "300" }));
        Assert.That(table.Note, Does.Not.Contain("partial coverage"));
    }

    [Test]
    public void ShortSessionUsesItsEarliestBaselineAndReportsPartialCoverage()
    {
        var session = Guid.NewGuid();
        var history = new[] { Frame(1, 0, Guid.NewGuid()), Frame(2, 90, session), Frame(3, 119, session), Frame(4, 120, session) };
        var table = Table(history, history[^1], 60);
        Assert.That(table.Rows.Single().Cells[5..], Is.EqualTo(new[] { "300", "150" }));
        Assert.That(table.Note, Does.Contain("partial coverage"));
    }

    [Test]
    public void MissingSessionBaselineStaysUnavailableAndSinceStartKeepsTotals()
    {
        var current = Frame(2, 120, Guid.NewGuid());
        var history = new[] { Frame(1, 60, Guid.NewGuid()), current, Frame(3, 180, current.Frame.ObservedNetwork!.ObservationSessionId) };
        var window = Table(history, current, 60);
        Assert.That(window.Rows.Single().Cells[5..], Is.EqualTo(new[] { "—", "—" }));
        Assert.That(window.Note, Does.Contain("partial coverage"));
        Assert.That(Table(history, current, 0).Rows.Single().Cells[5..], Is.EqualTo(new[] { "1200", "600" }));
    }
}

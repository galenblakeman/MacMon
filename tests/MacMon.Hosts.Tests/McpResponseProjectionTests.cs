using System.Diagnostics;
using MacMon.Mcp;
using MacMon.Runtime;
using MonCore.Mcp;
using MonCore.Headless;
using MonCore.Monitoring;
using NUnit.Framework;

namespace MacMon.Hosts.Tests;

public sealed class McpResponseProjectionTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 12, 12, 0, 0, TimeSpan.Zero);

    [TestCase(false)]
    [TestCase(true)]
    public void OnDemandDefaultsChangeOnlyFreshnessAndGap(bool historical)
    {
        var result = new MacResult(null, new[] { "observed" }, Count: 1, Truncated: true, Historical: historical);
        var gate = McpObservationEnvelope.Create(null, Now, false, result.Data, result.Status, result.Count, result.Truncated, historical);
        var actual = McpResponseProjection.Create(result, Now, false);
        Assert.That(actual.Status, Is.EqualTo(gate.Status));
        Assert.That(actual.TimestampUtc, Is.EqualTo(gate.TimestampUtc));
        Assert.That(actual.CollectionIntervalSeconds, Is.EqualTo(gate.CollectionIntervalSeconds));
        Assert.That(actual.Data, Is.SameAs(gate.Data));
        Assert.That(actual.Truncated, Is.EqualTo(gate.Truncated));
        Assert.That(actual.ReturnedCount, Is.EqualTo(gate.ReturnedCount));
        Assert.That(actual.Freshness, Is.EqualTo(historical ? "onDemand" : gate.Freshness));
        Assert.That(actual.IsGap, Is.EqualTo(historical ? false : gate.IsGap));
    }

    [TestCase(false, false)]
    [TestCase(false, true)]
    [TestCase(true, false)]
    [TestCase(true, true)]
    public void ExplicitHistoricalMetadataAlwaysWins(bool historical, bool gap)
    {
        var result = new MacResult(null, null, Historical: historical, Freshness: "saved", IsGap: gap);
        var actual = McpResponseProjection.Create(result, Now, false);
        Assert.That(actual.Freshness, Is.EqualTo("saved"));
        Assert.That(actual.IsGap, Is.EqualTo(gap));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void PublishedHistoricalDataKeepsTheSharedEnvelopeFreshnessAndGaps(bool fresh)
    {
        var timestamp = Stopwatch.GetTimestamp();
        var publication = new PublishedFrame(1, new(new MonitorSample(Now, 25, [], 0,
            MonotonicTimestamp: timestamp) { IntervalSeconds = 1 }), timestamp, null, "disabled", Guid.Empty);
        var result = new MacResult(publication, new[] { "retained" }, Count: 1, Historical: true);
        var gate = McpObservationEnvelope.Create(publication, Now, fresh, result.Data, result.Status,
            result.Count, result.Truncated, result.Historical);
        var actual = McpResponseProjection.Create(result, Now, fresh);
        Assert.That(actual.Freshness, Is.EqualTo(gate.Freshness));
        Assert.That(actual.IsGap, Is.EqualTo(gate.IsGap));
        Assert.That(actual.TimestampUtc, Is.EqualTo(gate.TimestampUtc));
        Assert.That(actual.ReturnedCount, Is.EqualTo(gate.ReturnedCount));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void InventoryTimestampComesFromItsOwnObservation(bool hardware)
    {
        var observed = Now.AddMinutes(-5);
        object data = hardware
            ? new MacHardware(observed, "Mac", "model", "26", "build", "CPU", 8, 8, 8192, new object[0], new object[0], [])
            : new MacJobs(observed, "bootstrap", 501, "Aqua", true, [], false);
        var response = McpResponseProjection.Create(new(null, data, Historical: true), Now, false);
        Assert.That(response.TimestampUtc, Is.EqualTo(observed));
        Assert.That(response.Freshness, Is.EqualTo("onDemand"));
        Assert.That(response.IsGap, Is.False);
        Assert.That(response.Data, Is.SameAs(data));
    }

    [Test]
    public async Task ServerBootstrapHonorsCancellationWithoutCreatingACollector()
    {
        var created = 0;
        var monitor = new MacMonitor(() => { created++; throw new AssertionException("Startup must not sample"); },
            _ => throw new NotSupportedException(), _ => throw new NotSupportedException());
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var listeners = Trace.Listeners.Cast<TraceListener>().ToArray();
        try
        {
            try { await McpServerHost.RunAsync(monitor, cancellation.Token).WaitAsync(TimeSpan.FromSeconds(5)); }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
            Assert.That(created, Is.Zero);
        }
        finally
        {
            Trace.Listeners.Clear();
            Trace.Listeners.AddRange(listeners);
            await monitor.DisposeAsync();
        }
    }
}

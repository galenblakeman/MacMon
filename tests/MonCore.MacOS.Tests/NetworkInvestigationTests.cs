using System.Diagnostics;
using MacMon;
using MonCore.MacOS;
using MonCore.Monitoring;
using NUnit.Framework;

namespace MonCore.MacOS.Tests;

public sealed class NetworkInvestigationTests
{
    private static MonitorSample Sample(int second, NetworkProbeReading? probe = null) => new(
        DateTimeOffset.UtcNow.AddSeconds(second), 10, [], 0, MonotonicTimestamp: (second + 10L) * Stopwatch.Frequency)
    { Resources = new() { NetworkProbe = probe }, IntervalSeconds = 1 };
    [Test]
    public void ProbeLookupNeverBorrowsFutureOrOldObservationsOrCrossesAGap()
    {
        var observed = Sample(0, new("localhost", NetworkProbeOutcome.Reply, 5));
        var future = Sample(4, new("other.example", NetworkProbeOutcome.Reply, 10));
        Assert.That(NetworkInvestigation.Probe([observed, Sample(3), future], 1), Does.Contain("localhost"));
        Assert.That(NetworkInvestigation.Probe([observed, Sample(6)], 1), Does.Not.Contain("localhost"));
        Assert.That(NetworkInvestigation.Probe([observed, Sample(1) with { IsGap = true }, Sample(2)], 2), Does.Not.Contain("localhost"));
        Assert.That(NetworkInvestigation.Probe([observed, future], 0), Does.Not.Contain("other.example"));
    }
    [Test]
    public void ProbeHistoryRoundTripsAndInvalidReplacementPreservesExistingFile()
    {
        var folder = Directory.CreateTempSubdirectory("macmon-probe-history-"); var file = Path.Combine(folder.FullName, "history.gz");
        var sample = Sample(0, new("127.0.0.1", NetworkProbeOutcome.Reply, 0));
        try
        {
            MacHistoryStore.Save(file, [new(sample, "boot")]); var bytes = File.ReadAllBytes(file);
            var loaded = MacHistoryStore.Load(file, 120, sample.Timestamp.AddSeconds(1), Stopwatch.GetTimestamp());
            Assert.That(loaded.Entries.Single().Sample.Resources.NetworkProbe, Is.EqualTo(sample.Resources.NetworkProbe));
            Assert.Throws<InvalidDataException>(() => MacHistoryStore.Save(file,
                [new(sample with { Resources = sample.Resources with { NetworkProbe = new("host", NetworkProbeOutcome.Timeout, 0) } }, "boot")]));
            Assert.That(File.ReadAllBytes(file), Is.EqualTo(bytes));
        }
        finally { folder.Delete(true); }
    }
    [Test]
    public void DisableAndReenableDiscardsTheOldPendingResultEvenForTheSameTarget()
    {
        var pending = new TaskCompletionSource<NetworkProbeReading>(); var calls = 0;
        using var sampler = new MacNetworkProbeSampler(TimeProvider.System, (target, _) =>
        { calls++; return calls == 1 ? pending.Task : Task.FromResult(new NetworkProbeReading(target, NetworkProbeOutcome.Reply, 2)); });
        string[] targets = ["localhost"];
        sampler.Capture(targets); sampler.Invalidate();
        pending.SetResult(new("localhost", NetworkProbeOutcome.Reply, 1));
        Assert.That(sampler.Capture(targets), Is.Null);
        Assert.That(sampler.Capture(targets)?.RoundTripMilliseconds, Is.EqualTo(2));
    }
    [Test]
    public void ProbeSettingsAreOptInAndInvalidPersistedTargetsCannotTriggerNetworkRequests()
    {
        Assert.That(new MacPreferences().NetworkProbesEnabled, Is.False);
        var normalized = new MacPreferences { NetworkProbesEnabled = true, NetworkProbeTargets =
            ["https://example.com", "host", "HOST", "127.0.0.1", "::1", "fourth.example"] }.Normalized("boot");
        Assert.That(normalized.NetworkProbeTargets, Is.EqualTo(new[] { "host", "127.0.0.1", "::1" }));
        using var source = new MacFrameSource();
        Assert.That(source.NetworkProbeTargets, Is.Empty);
        Assert.Throws<ArgumentException>(() => source.NetworkProbeTargets = ["bad target"]);
        Assert.That(source.NetworkProbeTargets, Is.Empty);
    }
}

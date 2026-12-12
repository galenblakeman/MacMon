using System.Diagnostics;
using System.Text.Json;
using MacMon.Runtime;
using MonCore.Headless;
using MonCore.Monitoring;
using NUnit.Framework;

namespace MacMon.Hosts.Tests;

public sealed class LiveDiagnosisTests
{
    private sealed class BusySource : IFrameSource
    {
        public CapturedFrame Capture(SamplingOptions options)
        {
            var process = new ProcessUsage(42, 100, "worker", 95, 4096)
                { LifetimeDomain = ProcessLifetimeDomain.UnixMicroseconds, ImagePath = "/private/worker" };
            return new(new MonitorSample(DateTimeOffset.UtcNow, 95, [process], 0, MonotonicTimestamp: Stopwatch.GetTimestamp())
                { IntervalSeconds = 0.1, Resources = new() { CpuPerformanceLimitPercent = 80 } });
        }
        public void Reset() { }
        public void Dispose() { }
    }

    [TestCase("slow", false)]
    [TestCase("freeze", true)]
    public async Task LiveDiagnosisReportsObservedCpuSignalsAndRequestsEventsOnlyForFreeze(string symptom, bool eventsExpected)
    {
        var eventReads = 0;
        var evidence = new MacEvidence((_, _, _) => { eventReads++; return Task.FromResult(new IncidentEventResult([], [], false)); });
        await using var monitor = new MacMonitor(() => new BusySource(), _ => throw new NotSupportedException(),
            _ => throw new NotSupportedException(), TimeSpan.FromMilliseconds(100), evidence: evidence);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var result = await monitor.DiagnoseAsync(symptom, null, "", false, null, null, timeout.Token);
        var diagnosis = (MacDiagnosis)result.Data!;
        Assert.That(result.Status, Is.EqualTo("ok"));
        Assert.That(result.Freshness, Is.EqualTo("recentObservation"));
        Assert.That(diagnosis.Source, Is.EqualTo("liveSampling"));
        Assert.That(diagnosis.Verdict, Is.EqualTo("observedSignals"));
        Assert.That(diagnosis.Findings.Select(row => row.Code), Does.Contain("cpuBusy").And.Contain("performanceLimited"));
        var cpu = diagnosis.Measurements.Single(row => row.Metric == "cpu");
        Assert.That(cpu.Average, Is.EqualTo(95).Within(0.001));
        Assert.That(cpu.Coverage, Is.InRange(0.5, 1));
        Assert.That(eventReads, Is.EqualTo(eventsExpected ? 1 : 0));
        Assert.That(diagnosis.Processes.Single().Name, Is.Empty);
        Assert.That(JsonSerializer.Serialize(diagnosis), Does.Not.Contain("/private/worker"));
    }

    [Test]
    public async Task BusyDiagnosisDoesNotStartSamplingAndCancellationReleasesTheSlot()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finish = new TaskCompletionSource<IncidentEventResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var reads = 0; var collectors = 0;
        var evidence = new MacEvidence(async (_, _, token) =>
        {
            if (Interlocked.Increment(ref reads) != 1) return new([], [], false);
            entered.TrySetResult();
            return await finish.Task.WaitAsync(token);
        });
        await using var monitor = new MacMonitor(() => { collectors++; return new BusySource(); },
            _ => throw new NotSupportedException(), _ => throw new NotSupportedException(), evidence: evidence);
        using var cancellation = new CancellationTokenSource();
        var pending = monitor.DiagnoseAsync("crash", null, "worker", false, null, null, cancellation.Token);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var busy = await monitor.DiagnoseAsync("slow", null, "", false, null, null, default);
        Assert.That(busy.Status, Is.EqualTo("busy"));
        cancellation.Cancel();
        Assert.CatchAsync<OperationCanceledException>(async () => await pending);
        // Provider cancellation and its slot-release continuation can finish after the caller observes cancellation.
        MacResult recovered;
        using var recovery = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        do
        {
            recovered = await monitor.DiagnoseAsync("crash", null, "worker", false, null, null, recovery.Token);
            if (Volatile.Read(ref reads) < 2) await Task.Delay(10, recovery.Token);
        } while (Volatile.Read(ref reads) < 2);
        Assert.That(recovered.Status, Is.EqualTo("unavailable"));
        Assert.That(((MacDiagnosis)recovered.Data!).Source, Is.EqualTo("nativeEvents"));
        Assert.That(collectors, Is.Zero);
        Assert.That(reads, Is.EqualTo(2));
    }
}

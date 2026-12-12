using System.Diagnostics;
using System.Net;
using System.Text.Json;
using MacMon.Mcp;
using MacMon.Runtime;
using MonCore.Headless;
using MonCore.MacOS;
using MonCore.Monitoring;
using NUnit.Framework;

namespace MacMon.Hosts.Tests;

public sealed class McpResponseBudgetTests
{
    private static readonly string LongName = new('測', 512);

    private sealed class LargeSource : IFrameSource
    {
        public CapturedFrame Capture(SamplingOptions options)
        {
            var processes = Enumerable.Range(1, 200).Select(pid => new ProcessUsage(pid, pid, LongName, 0.25, 4096, 10000)
                { ImagePath = "/private/app/" + pid, LifetimeDomain = ProcessLifetimeDomain.UnixMicroseconds }).ToArray();
            var sample = new MonitorSample(DateTimeOffset.UtcNow, 50, processes, 0, MonotonicTimestamp: Stopwatch.GetTimestamp())
                { IntervalSeconds = 1, IntervalCpuTicks = TimeSpan.TicksPerSecond };
            var connections = processes.Select(p => new NetworkConnection(p.ProcessId, p.CreationTicks, TransportProtocol.Tcp,
                new(IPAddress.Loopback, 1234)) { LifetimeDomain = p.LifetimeDomain }).ToArray();
            return new(sample) { Connections = new(connections, new(true), new(true)) };
        }
        public void Reset() { }
        public void Dispose() { }
    }

    private static MacMonitor Monitor() => new(() => new LargeSource(), _ => throw new NotSupportedException(),
        _ => Task.FromResult(Jobs()));

    private static LaunchdSnapshot Jobs()
    {
        var context = new LaunchdContext(Guid.NewGuid(), 501, "Aqua");
        return new(DateTimeOffset.UtcNow, context,
            Enumerable.Range(1, 200).Select(pid => new LaunchdJob(new(context, LongName + pid), pid, 0)).ToArray());
    }

    [TestCase("processes")]
    [TestCase("connections")]
    [TestCase("jobs")]
    [TestCase("usage")]
    public async Task OversizedResponsesKeepValidRowsAndAccurateCountsWithinTheWireBudget(string kind)
    {
        await using var monitor = Monitor();
        var tools = new MacTools(monitor);
        var result = kind switch
        {
            "processes" => await tools.ListProcesses(limit: 200),
            "connections" => await tools.GetNetworkConnections(limit: 200),
            "jobs" => await tools.ListJobs(limit: 200),
            _ => await tools.GetUsage(limit: 200)
        };
        var response = result.StructuredContent!.Value;
        var data = response.GetProperty("data");
        var rows = kind == "processes" ? data : data.GetProperty(kind == "usage" ? "apps" : kind);
        Assert.That(response.GetProperty("status").GetString(), Is.EqualTo("ok"));
        Assert.That(JsonSerializer.SerializeToUtf8Bytes(result, MacTools.Json).Length, Is.LessThanOrEqualTo(256 * 1024));
        Assert.That(response.GetProperty("truncated").GetBoolean(), Is.True);
        Assert.That(rows.GetArrayLength(), Is.InRange(1, 199));
        Assert.That(response.GetProperty("returnedCount").GetInt32(), Is.EqualTo(rows.GetArrayLength()));
        Assert.That(response.GetRawText(), Does.Not.Contain("/private/app/"));
        Assert.That(rows[0].GetProperty(kind == "jobs" ? "label" : "name").GetString()!.Length, Is.EqualTo(512));
        if (kind == "connections") Assert.That(rows[0].GetProperty("localAddress").ValueKind, Is.EqualTo(JsonValueKind.Null));
        if (kind == "jobs") Assert.That(data.GetProperty("truncated").GetBoolean(), Is.True);
    }

    [Test]
    public async Task SystemSnapshotReturnsOnlyTheSystemProjection()
    {
        await using var monitor = Monitor();
        var response = (await new MacTools(monitor).GetSystemSnapshot(default)).StructuredContent!.Value;
        Assert.That(response.GetProperty("status").GetString(), Is.EqualTo("ok"));
        Assert.That(response.GetProperty("returnedCount").GetInt32(), Is.EqualTo(1));
        Assert.That(response.GetProperty("data").GetProperty("cpuPercent").GetDouble(), Is.EqualTo(50));
        Assert.That(response.GetRawText(), Does.Not.Contain("/private/app/").And.Not.Contain("startToken"));
    }

    [Test]
    public void CancelledRequestsPropagateCancellation()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        Assert.CatchAsync<OperationCanceledException>(async () =>
        {
            await using var monitor = Monitor();
            await new MacTools(monitor).GetSystemSnapshot(cancellation.Token);
        });
    }
}

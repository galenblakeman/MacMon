using System.Diagnostics;
using System.Net;
using System.Text.Json;
using MacMon.Cli;
using MacMon.Mcp;
using MacMon.Runtime;
using MonCore.MacOS;
using MonCore.Monitoring;
using NUnit.Framework;

namespace MacMon.Hosts.Tests;

[TestFixture]
public sealed class HostTests
{
    [Test]
    public async Task CliAndMcpUseTheSameNativeMetricSemanticsWithoutPaths()
    {
        var output = new StringWriter();
        var exit = await CliCommand.Create(Create, output, new StringWriter())
            .Parse(["processes", "--format", "json", "--top", "1"]).InvokeAsync();
        await using var monitor = Create();
        var result = await new MacTools(monitor).ListProcesses(limit: 1);
        using var cli = JsonDocument.Parse(output.ToString());
        var process = cli.RootElement.GetProperty("data")[0];
        var mcpProcess = result.StructuredContent!.Value.GetProperty("data")[0];
        Assert.Multiple(() =>
        {
            Assert.That(exit, Is.Zero);
            Assert.That(process.GetProperty("cpuPercent").GetDouble(), Is.EqualTo(25));
            Assert.That(mcpProcess.GetProperty("residentBytes").GetUInt64(), Is.EqualTo(4096));
            Assert.That(process.GetProperty("identity").GetProperty("domain").GetString(), Is.EqualTo("UnixMicroseconds"));
            Assert.That(result.StructuredContent.Value.GetRawText(), Does.Not.Contain("private/path"));
            Assert.That(output.ToString(), Does.Not.Contain("private/path"));
            Assert.That(output.ToString().Contains('\u001b'), Is.False);
        });
    }

    [Test]
    public async Task ExpectedIdentityRejectsReusedPidAndForeignDomain()
    {
        await using var monitor = Create();
        var tools = new MacTools(monitor);
        var reused = await tools.GetProcessDetails(42, "124", "UnixMicroseconds");
        var foreign = await tools.GetProcessDetails(42, "123", "WindowsFileTime");
        Assert.Multiple(() =>
        {
            Assert.That(reused.StructuredContent!.Value.GetProperty("status").GetString(), Is.EqualTo("identityMismatch"));
            Assert.That(reused.StructuredContent.Value.GetProperty("data").ValueKind, Is.EqualTo(JsonValueKind.Null));
            Assert.That(foreign.StructuredContent!.Value.GetProperty("status").GetString(), Is.EqualTo("invalidInput"));
        });
    }

    [Test]
    public async Task ConnectionsPreservePartialCoverageAndRequireEndpointOptIn()
    {
        await using var monitor = Create();
        var hidden = (MacConnections)(await monitor.ConnectionsAsync(42, "123", "UnixMicroseconds", 10, false, default)).Data!;
        var disclosed = (MacConnections)(await monitor.ConnectionsAsync(42, "123", "UnixMicroseconds", 10, true, default)).Data!;
        Assert.Multiple(() =>
        {
            Assert.That(hidden.Incomplete, Is.True);
            Assert.That(hidden.ScanLimitReached, Is.True);
            Assert.That(hidden.UnavailableProcesses, Is.EqualTo(3));
            Assert.That(hidden.Connections, Has.Count.EqualTo(1));
            Assert.That(hidden.Connections[0].Identity!.Domain, Is.EqualTo("UnixMicroseconds"));
            Assert.That(hidden.Connections[0].LocalAddress, Is.Null);
            Assert.That(hidden.Connections[0].LocalPort, Is.Null);
            Assert.That(disclosed.Connections[0].LocalAddress, Is.EqualTo("127.0.0.1"));
        });
    }

    [Test]
    public async Task InvalidInputDoesNotCreateCollector()
    {
        var created = 0;
        await using var monitor = Create(() => { created++; return new Source(); });
        var tools = new MacTools(monitor);
        foreach (var task in new[] { tools.ListProcesses(sort: "handles"), tools.ListProcesses(limit: 201),
                     tools.GetNetworkConnections(expectedStartToken: "123"), tools.SamplePerformance(durationSeconds: 61) })
            Assert.That((await task).StructuredContent!.Value.GetProperty("status").GetString(), Is.EqualTo("invalidInput"));
        Assert.That(created, Is.Zero);
    }

    [Test]
    public async Task JobsAndHardwareAreOnDemandAndDoNotStartSamplingOrDiscloseInventoryPaths()
    {
        var created = 0;
        await using var monitor = Create(() => { created++; return new Source(); });
        var tools = new MacTools(monitor);
        var jobs = (await tools.ListJobs()).StructuredContent!.Value;
        var hardware = (await tools.GetHardwareInfo(default)).StructuredContent!.Value;
        Assert.Multiple(() =>
        {
            Assert.That(created, Is.Zero);
            Assert.That(jobs.GetProperty("freshness").GetString(), Is.EqualTo("onDemand"));
            Assert.That(jobs.GetProperty("data").GetProperty("scope").GetString(), Does.Contain("bootstrap"));
            Assert.That(hardware.GetRawText(), Does.Not.Contain("secret-volume").And.Not.Contain("10.1.2.3").And.Not.Contain("secret-mount"));
        });
    }

    [Test]
    public async Task HardwareConcurrencyReturnsBusyUntilTheNativeReadFinishes()
    {
        var completion = new TaskCompletionSource<MacHardwareInventory>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var monitor = new MacMonitor(() => new Source(), _ => completion.Task, _ => Task.FromResult(Jobs()));
        var first = monitor.HardwareAsync(default);
        var second = await monitor.HardwareAsync(default);
        completion.SetResult(Hardware());
        await first;
        Assert.That(second.Status, Is.EqualTo("busy"));
    }

    [Test]
    public async Task UsageDoesNotFilterOnHiddenPathsOrPublishExecutableKeys()
    {
        await using var monitor = Create();
        var result = await monitor.UsageAsync("cpu-time", "private/path", 10, 0, default);
        Assert.That(((MacUsage)result.Data!).Apps, Is.Empty);
        var visible = await monitor.UsageAsync("cpu-time", "", 10, 0, default);
        Assert.That(JsonSerializer.Serialize(visible.Data), Does.Not.Contain("private/path"));
    }

    [Test]
    public async Task PerformanceUsesMacGpuAndDiskUnits()
    {
        await using var monitor = Create();
        var result = await monitor.PerformanceAsync(1, 1, null, null, null, default);
        var performance = (MacPerformance)result.Data!;
        Assert.Multiple(() =>
        {
            Assert.That(performance.Metrics["gpuPercent"].Unit, Is.EqualTo("percentOfDeviceUtilization"));
            Assert.That(performance.Metrics["diskActivePercent"].Unit, Is.EqualTo("percentEstimatedIoActivity"));
            Assert.That(performance.Metrics.ContainsKey("processResidentBytes"), Is.True);
            Assert.That(performance.Metrics.ContainsKey("processGpuPercent"), Is.False);
            Assert.That(performance.Trend, Is.Not.Empty);
        });
    }

    [Test]
    public void RuntimeAndHostsDoNotReferenceDesktopAssemblies()
    {
        foreach (var assembly in new[] { typeof(MacMonitor).Assembly, typeof(CliCommand).Assembly, typeof(MacTools).Assembly })
            Assert.That(assembly.GetReferencedAssemblies().Select(a => a.Name),
                Does.Not.Contain("MacMon").And.Not.Contain("Avalonia").And.Not.Contain("MonCore.Windows"));
    }

    private static MacMonitor Create() => Create(() => new Source());
    private static MacMonitor Create(Func<IFrameSource> source) => new(source, _ => Task.FromResult(Hardware()),
        _ => Task.FromResult(Jobs()), TimeSpan.FromMilliseconds(10));

    private static LaunchdSnapshot Jobs()
    {
        var context = new LaunchdContext(Guid.NewGuid(), 501, "Aqua");
        return new(DateTimeOffset.UtcNow, context, [new(new(context, "example.job"), 42, 0,
            new(42, 123, ProcessLifetimeDomain.UnixMicroseconds))]);
    }

    private static MacHardwareInventory Hardware() => new(DateTimeOffset.UtcNow, "Mac", "Mac-test", "26", "test",
        "CPU", 8, 8, 8192, [], [], [], [new("secret-volume", "disk1", "/secret-mount", "apfs", 8192, 4096, true)],
        [new("alias", "custom", "Ethernet", "Up", 1000, ["10.1.2.3"])], []);

    private sealed class Source : IFrameSource
    {
        public CapturedFrame Capture(SamplingOptions options)
        {
            var process = new ProcessUsage(42, 123, "worker", 25, 4096)
            { LifetimeDomain = ProcessLifetimeDomain.UnixMicroseconds, ImagePath = "/private/path/worker", ThreadCount = 2 };
            var sample = new MonitorSample(DateTimeOffset.UtcNow, 25, [process], 0,
                MonotonicTimestamp: Stopwatch.GetTimestamp())
            { IntervalSeconds = 0.01, IntervalCpuTicks = 100000, Resources = new() { GpuPercent = 15, DiskActivePercent = 3 } };
            var native = new NetworkConnection(42, 123, TransportProtocol.Tcp, new(IPAddress.Loopback, 1234))
                { LifetimeDomain = ProcessLifetimeDomain.UnixMicroseconds };
            var foreign = native with { LifetimeDomain = ProcessLifetimeDomain.WindowsFileTime };
            return new CapturedFrame(sample) { Connections = new([native, foreign], new(true), new(true))
                { Incomplete = true, LimitReached = true, UnavailableProcesses = 3, UnavailableSockets = 4 } };
        }
        public void Reset() { }
        public void Dispose() { }
    }
}

using MacMon;
using MonCore.MacOS;
using NUnit.Framework;
using MonCore.Monitoring;

namespace MonCore.MacOS.Tests;

public sealed class MacProcessInspectionTests
{
    private static NativeProcessInfo Info => new(42, 1, 10, 500, "Example", null, null, null)
    { PhysicalFootprintBytes = 123456, Nice = -5 };
    private static ProcessUsage Expected => new(42, 10_000_500, "Example", 0)
    { LifetimeDomain = ProcessLifetimeDomain.UnixMicroseconds, ImagePath = "/Applications/Example.app/Contents/MacOS/Example" };
    private sealed class Processes : IMacProcessApi
    {
        public NativeProcessInfo? First = Info, Last = Info;
        public string Path = Expected.ImagePath;
        public int[]? EnumeratePids() => [42];
        public NativeProcessInfo? ReadInfo(int pid) => First;
        public NativeProcessInfo? ReadIdentity(int pid) => Last;
        public string ReadPath(int pid) => Path;
    }
    private sealed class Descriptors : IMacSocketApi
    {
        public MacDescriptorBatch Result = new(true, [], OpenFileCount: 17);
        public MacDescriptorBatch ReadDescriptors(int pid) => Result;
        public MacSocketRead ReadSocket(int pid, int descriptor) => throw new InvalidOperationException();
    }
    [Test]
    public void NativeResourceInspectionRejectsExitReusePathChangesAndForeignIdentityDomains()
    {
        var inspector = new MacProcessInspector(new Processes(), new Descriptors());
        var result = inspector.Read(Expected)!;
        Assert.That(result.Identity, Is.EqualTo(Expected.Identity));
        Assert.That(result.PhysicalFootprintBytes, Is.EqualTo(123456));
        Assert.That(result.OpenFileCount, Is.EqualTo(17)); Assert.That(result.Nice, Is.EqualTo(-5));
        foreach (var api in new[] { new Processes { First = null }, new Processes { Last = null },
            new Processes { Last = Info with { StartMicroseconds = 501 } },
            new Processes { First = Info with { ProcessId = 43 } }, new Processes { Path = Expected.ImagePath.ToLowerInvariant() } })
            Assert.That(new MacProcessInspector(api, new Descriptors()).Read(Expected), Is.Null);
        Assert.That(inspector.Read(Expected with { LifetimeDomain = ProcessLifetimeDomain.WindowsFileTime }), Is.Null);
        Assert.That(inspector.Read(Expected with { ProcessId = 1 }), Is.Null);
    }
    [Test]
    public void MissingNativeMetricsStayUnknownAndInvalidNiceIsRejected()
    {
        var result = new MacProcessInspector(new Processes { First = Info with { PhysicalFootprintBytes = null, Nice = 99 } }, new Descriptors { Result = new(true, [], OpenFileCount: 0) }).Read(Expected)!;
        Assert.That(result.PhysicalFootprintBytes, Is.Null); Assert.That(result.OpenFileCount, Is.Zero); Assert.That(result.Nice, Is.Null);
        foreach (var descriptors in new[] { new MacDescriptorBatch(false, [], OpenFileCount: 17), new(true, [], true, 17), new(true, []) })
            Assert.That(new MacProcessInspector(new Processes(), new Descriptors { Result = descriptors }).Read(Expected)!.OpenFileCount, Is.Null);
    }
    [Test]
    public void CurrentResourcesAreNotPresentedAsHistoricalSamplesOrGroupedTotals()
    {
        var resources = new MacProcessInspector(new Processes(), new Descriptors()).Read(Expected)!;
        var sample = new MonitorSample(DateTimeOffset.UtcNow.AddMinutes(-5), 0, [Expected], 0);
        var selected = new PinnedProcess(Expected, PinnedProcessState.Present);
        var text = ProcessDetails.Text(selected, sample, true, true, resources: resources);
        Assert.That(text, Does.Contain("representative PID (not group totals)"));
        Assert.That(text, Does.Contain("Open files: 17")); Assert.That(text, Does.Contain("Unix nice value: -5"));
        Assert.That(text, Does.Contain("not Windows private committed bytes"));
        var wrong = resources with { Identity = new(43, 1, ProcessLifetimeDomain.UnixMicroseconds) };
        var rejected = ProcessDetails.Text(selected, sample, false, true, resources: wrong);
        Assert.That(rejected, Does.Contain("Physical footprint: —"));
        Assert.That(rejected, Does.Not.Contain("Open files: 17"));
        Assert.That(rejected, Does.Not.Contain("Native resources observed:"));
    }
    [Test]
    public async Task NativeOpenFileCountTracksARealDescriptorRatherThanTableCapacity()
    {
        if (!OperatingSystem.IsMacOS()) { Assert.Ignore("libproc requires macOS."); return; }
        using var child = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("/bin/sh")
        {
            ArgumentList = { "-c", "exec 9</dev/null; echo opened; read first; exec 9<&-; echo closed; read second" },
            RedirectStandardInput = true, RedirectStandardOutput = true, UseShellExecute = false
        })!;
        try
        {
            Assert.That(await child.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(5)), Is.EqualTo("opened"));
            var api = new DarwinProcessApi(); var native = api.ReadIdentity(child.Id)!;
            var expected = new ProcessUsage(child.Id, checked((long)(native.StartSeconds * 1_000_000 + native.StartMicroseconds)), native.Name, 0)
            { LifetimeDomain = ProcessLifetimeDomain.UnixMicroseconds, ImagePath = api.ReadPath(child.Id) };
            var inspector = new MacProcessInspector(); var opened = inspector.Read(expected)!.OpenFileCount;
            await child.StandardInput.WriteLineAsync("close"); await child.StandardInput.FlushAsync();
            Assert.That(await child.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(5)), Is.EqualTo("closed"));
            var closed = inspector.Read(expected)!.OpenFileCount;
            Assert.That(opened, Is.Not.Null); Assert.That(closed, Is.EqualTo(opened - 1));
            await child.StandardInput.WriteLineAsync("finish"); await child.StandardInput.FlushAsync();
            await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
        }
        finally { if (!child.HasExited) { child.Kill(); await child.WaitForExitAsync(); } }
    }
    [Test]
    public void NativeSelfInspectionUsesTheActualLibprocLayouts()
    {
        if (!OperatingSystem.IsMacOS()) { Assert.Ignore("libproc requires macOS."); return; }
        var api = new DarwinProcessApi(); var info = api.ReadInfo(Environment.ProcessId)!;
        var expected = new ProcessUsage(Environment.ProcessId, checked((long)(info.StartSeconds * 1_000_000 + info.StartMicroseconds)), info.Name, 0)
        { LifetimeDomain = ProcessLifetimeDomain.UnixMicroseconds, ImagePath = api.ReadPath(Environment.ProcessId) };
        var inspector = new MacProcessInspector(); var result = inspector.Read(expected)!;
        Assert.That(result.PhysicalFootprintBytes, Is.GreaterThan(0));
        Assert.That(result.OpenFileCount, Is.GreaterThan(0)); Assert.That(result.Nice, Is.InRange(-20, 20));
        Assert.That(inspector.Read(expected with { CreationTicks = expected.CreationTicks + 1 }), Is.Null);
    }
}

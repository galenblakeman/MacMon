using System.Diagnostics;
using MacMon;
using MonCore.MacOS;
using NUnit.Framework;

namespace MonCore.MacOS.Tests;

public sealed class GpuPowerTests
{
    private static readonly Guid Generation = Guid.NewGuid();
    private static MacGpuEnergySnapshot Energy(long counter, int second = 1) => new("apple", Generation, counter, 1e-9, second * Stopwatch.Frequency);

    [Test]
    public void PowerConvertsEnergyDeltasAndRejectsDiscontinuitiesAndUnknownUnits()
    {
        var first = Energy(1_000_000_000);
        var second = Energy(3_000_000_000, 2);
        Assert.That(DarwinGpuPower.Calculate(first, second, "apple", true), Is.EqualTo(2));
        Assert.That(DarwinGpuPower.Calculate(first, second with { Counter = first.Counter }, "apple", true), Is.Zero);
        Assert.That(DarwinGpuPower.Calculate(first, second, "apple", false), Is.Null);
        Assert.That(DarwinGpuPower.Calculate(null, second, "apple", true), Is.Null);
        Assert.That(DarwinGpuPower.Calculate(first, second, "other", true), Is.Null);
        foreach (var bad in new[] { second with { Counter = 0 }, second with { Generation = Guid.NewGuid() },
            second with { JoulesPerUnit = 1 }, second with { Timestamp = first.Timestamp }, Energy(3_000_000_000, 9) })
            Assert.That(DarwinGpuPower.Calculate(first, bad, "apple", true), Is.Null);
        Assert.That(DarwinGpuPower.UnitScale("nJ"), Is.EqualTo(1e-9));
        Assert.That(DarwinGpuPower.UnitScale("unknown"), Is.Null);
    }

    [Test]
    public void FramePowerMetadataMatchesTheLiveSampleAndClearsOnReset()
    {
        SystemObservation Observation(int second, long counter) => new(DateTimeOffset.UnixEpoch.AddSeconds(second),
            (second + 1L) * Stopwatch.Frequency, new(10, 10, (uint)(100 + second), 0), 4, 1000, "/data", 500, 1000)
            { Gpu = new("apple", "Apple GPU", 20, null), GpuEnergy = Energy(counter, second + 1) };
        using var source = new MacFrameSource(new Reader([Observation(0, 1_000_000_000), Observation(1, 3_000_000_000)]));
        source.Capture(new()); Assert.That(source.GpuPower.Watts, Is.Null);
        var sample = source.Capture(new()).Full;
        Assert.That(source.GpuPower.Watts, Is.EqualTo(2));
        Assert.That(SensorPresentation.GpuPowerText(sample, source.GpuPower), Is.EqualTo("2.00 W"));
        source.Reset(); Assert.That(source.GpuPower.Watts, Is.Null);
    }

    [Test]
    public void NativeEnergyReaderReturnsMatchedFinitePowerWhenSupported()
    {
        if (!OperatingSystem.IsMacOS()) Assert.Ignore("macOS native check");
        using var reader = new DarwinSystemReader();
        var first = reader.Read("/System/Volumes/Data");
        if (first.GpuEnergy is null) Assert.Ignore("Optional GPU energy channel unavailable");
        Thread.Sleep(150);
        var second = reader.Read("/System/Volumes/Data");
        var watts = DarwinGpuPower.Calculate(first.GpuEnergy, second.GpuEnergy, second.Gpu.Id, true);
        Assert.That(watts, Is.InRange(0d, 10000d));
        TestContext.Progress.WriteLine($"Native GPU power estimate: {watts:0.000} W");
    }

    private sealed class Reader(IEnumerable<SystemObservation> observations) : IMacSystemReader
    {
        private readonly Queue<SystemObservation> _queue = new(observations);
        public SystemObservation Read(string path, string? networkId = null) => _queue.Dequeue();
        public void Dispose() { }
    }
}

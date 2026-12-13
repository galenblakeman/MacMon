using System.Diagnostics;
using System.IO.Compression;
using MonCore.Monitoring;
using NUnit.Framework;
using MacMon;

namespace MonCore.MacOS.Tests;

public sealed class ProcessGpuTests
{
    private static MacGpuClient Client(ulong id, params ulong[] counters) => new(id, 123, "Metal", counters);
    private static MacProcessGpuObservation At(int second, params MacGpuClient[] clients) => new((second + 1) * Stopwatch.Frequency, clients);

    [Test]
    public void ClientDeltasDoNotIncludeOldWorkFromNewClientsOrLoseOtherClientsWhenOneCloses()
    {
        var before = At(0, Client(1, 1_000_000_000), Client(2, 9_000_000_000));
        var after = At(1, Client(1, 1_250_000_000), Client(3, 90_000_000_000));
        Assert.That(DarwinProcessGpuReader.Percent(before, after), Is.EqualTo(25));
        Assert.That(DarwinProcessGpuReader.Percent(after, At(2, Client(3, 90_000_000_000))), Is.Zero);
        Assert.That(DarwinProcessGpuReader.Percent(after, At(2)), Is.Null);
    }

    [Test]
    public void FirstSamplesResetsChangedLayoutsAndMissingReadingsRemainUnavailable()
    {
        var before = At(0, Client(1, 100, 200));
        Assert.That(DarwinProcessGpuReader.Percent(null, before), Is.Null);
        Assert.That(DarwinProcessGpuReader.Percent(before, null), Is.Null);
        Assert.That(DarwinProcessGpuReader.Percent(before, At(1, Client(1, 99, 400))), Is.Null);
        Assert.That(DarwinProcessGpuReader.Percent(before, At(1, Client(1, 400))), Is.Null);
        Assert.That(DarwinProcessGpuReader.Percent(before, At(1, Client(1, 200, 400) with { Layout = "direct" })), Is.Null);
        Assert.That(DarwinProcessGpuReader.Percent(before, At(4, Client(1, 200, 400))), Is.Null);
        Assert.That(DarwinProcessGpuReader.Percent(before, before), Is.Null);
        Assert.That(DarwinProcessGpuReader.Percent(At(0, Client(1, 0)), At(1, Client(1, 1_500_000_000))), Is.EqualTo(150));
    }

    [TestCase("pid 123, app", 123)]
    [TestCase("pid 0, app", null)]
    [TestCase("pid -1, app", null)]
    [TestCase("123", null)]
    [TestCase("pid 999999999999, app", null)]
    public void CreatorPidRequiresDriverFormat(string creator, int? expected) =>
        Assert.That(DarwinProcessGpuReader.CreatorPid(creator), Is.EqualTo(expected));

    [Test]
    public void SavedHistoryPreservesGpuIncludingMissingZeroAndOverlappingWork()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".mmh.gz");
        var processes = new double?[] { null, 0, 150 }.Select((gpu, i) => new ProcessUsage(i + 1, 1, "app", 1)
        { LifetimeDomain = ProcessLifetimeDomain.UnixMicroseconds, GpuPercent = gpu }).ToArray();
        try
        {
            MacHistoryStore.Save(path, [new(new(DateTimeOffset.UtcNow, 1, processes, 0,
                MonotonicTimestamp: Stopwatch.GetTimestamp()), "boot")]);
            using var file = File.OpenRead(path);
            var archive = MacHistoryStore.ReadArchive(file);
            Assert.That(archive.Entries.Single().Sample.Processes.Select(p => p.GpuPercent), Is.EqualTo(new double?[] { null, 0, 150 }));
        }
        finally { File.Delete(path); }
    }

    [TestCase(6), TestCase(7)]
    public void PreviousHistoryVersionsLoadProcessesWithoutInventingGpuReadings(int version)
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".mmh.gz");
        try
        {
            MacHistoryStore.Save(path, [new(new(DateTimeOffset.UtcNow, 1,
                [new(123, 1, "app", 1) { LifetimeDomain = ProcessLifetimeDomain.UnixMicroseconds }], 0,
                MonotonicTimestamp: Stopwatch.GetTimestamp()), "boot")]);
            byte[] bytes;
            using (var file = File.OpenRead(path))
            using (var zip = new GZipStream(file, CompressionMode.Decompress))
            using (var decoded = new MemoryStream())
            { zip.CopyTo(decoded); bytes = decoded.ToArray(); }
            // Versions 6 and 7 predate resource-only provenance; v6 also omits process GPU.
            using (var decoded = new MemoryStream(bytes))
            using (var reader = new BinaryReader(decoded))
            {
                decoded.Position = 16;
                var strings = reader.ReadInt32();
                for (var i = 0; i < strings; i++) { var length = reader.ReadInt32(); decoded.Position += length; }
                _ = reader.ReadInt32(); // observation count
                decoded.Position += 4 + 10 + 8; // boot string, timestamp and monotonic tick
                if (reader.ReadBoolean()) _ = reader.ReadDouble();
                decoded.Position += 4 + 4 + 1 + 1; // unavailable, compacted, gap and independent
                var provenance = (int)decoded.Position;
                Assert.That(bytes[provenance], Is.Zero);
                bytes = bytes[..provenance].Concat(bytes[(provenance + 1)..]).ToArray();
            }
            BitConverter.GetBytes(version).CopyTo(bytes, 4);
            Assert.That(bytes[^5], Is.Zero);
            using (var file = File.Create(path))
            using (var zip = new GZipStream(file, CompressionLevel.Fastest))
            {
                if (version == 6) { zip.Write(bytes.AsSpan(0, bytes.Length - 5)); zip.Write(bytes.AsSpan(bytes.Length - 4)); }
                else zip.Write(bytes);
            }
            using var archiveFile = File.OpenRead(path);
            var process = MacHistoryStore.ReadArchive(archiveFile).Entries.Single().Sample.Processes.Single();
            Assert.That(process.ProcessId, Is.EqualTo(123));
            Assert.That(process.GpuPercent, Is.Null);
        }
        finally { File.Delete(path); }
    }

    [Test]
    public void NativeRegistrySnapshotHasUniqueClientsAndProducesRealRates()
    {
        if (!OperatingSystem.IsMacOS()) Assert.Ignore("macOS integration test");
        using var source = new MacFrameSource();
        source.Capture(new());
        Thread.Sleep(150);
        var sample = source.Capture(new()).Full;
        var measured = sample.Processes.Where(p => p.GpuPercent.HasValue).ToArray();
        TestContext.Out.WriteLine($"Native GPU process readings: {measured.Length}; " +
            string.Join(", ", measured.OrderByDescending(p => p.GpuPercent).Take(5).Select(p => $"{p.Name}={p.GpuPercent:F2}%")));
        Assert.That(sample.Processes.Where(p => p.GpuPercent.HasValue).All(p => double.IsFinite(p.GpuPercent!.Value) && p.GpuPercent >= 0), Is.True);
        var clients = DarwinProcessGpuReader.Read();
        Assert.That(clients.Select(c => c.RegistryId).Distinct().Count(), Is.EqualTo(clients.Count));
    }
}

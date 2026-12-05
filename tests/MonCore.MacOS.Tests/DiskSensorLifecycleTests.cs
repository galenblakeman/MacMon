using System.Diagnostics;
using MonCore.MacOS;
using MonCore.Monitoring;
using NUnit.Framework;

namespace MonCore.MacOS.Tests;

public sealed class DiskSensorLifecycleTests
{
    private static readonly MacDiskSensorTarget A = new("physical-a", 100, 200), B = new("physical-b", 101, 201);

    [Test]
    public async Task AcquisitionIsOptInAndReconfigurationCannotPublishThePreviousDisk()
    {
        if (!OperatingSystem.IsMacOS()) { Assert.Ignore("Executable helper requires macOS."); return; }
        var directory = Path.Combine(Path.GetTempPath(), "macmon-disk-worker-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "helper");
        File.WriteAllText(path, """
            #!/bin/sh
            printf '{"DriverId":%s,"MediaId":%s,"Status":"Monitoring","Celsius":31.85}\n' "$1" "$2"
            """ + "\n");
        File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        var reader = new MacDiskSensorReader(path);
        try
        {
            reader.Configure(false, A, null); Assert.That(reader.Snapshot.Primary.Status, Is.EqualTo(MacDiskSensorStatus.Off));
            reader.Configure(true, null, null); await reader.Completion;
            Assert.That(reader.Snapshot.Primary.Status, Is.EqualTo(MacDiskSensorStatus.NotSelected));
            reader.Configure(true, A, null); await Until(() => reader.Snapshot.Primary.Status == MacDiskSensorStatus.Monitoring);
            var generation = reader.Snapshot.Primary.Generation;
            reader.Configure(true, null, B);
            Assert.That(reader.Snapshot.Primary.Celsius, Is.Null);
            Assert.That(reader.Snapshot.Secondary.Celsius, Is.Null);
            await Until(() => reader.Snapshot.Secondary.Status == MacDiskSensorStatus.Monitoring);
            Assert.That(reader.Snapshot.Secondary.Target, Is.EqualTo(B));
            Assert.That(reader.Snapshot.Secondary.Generation, Is.Not.EqualTo(generation));
            reader.Retry(); Assert.That(reader.Snapshot.Secondary.Celsius, Is.Null);
            await Until(() => reader.Snapshot.Secondary.Status == MacDiskSensorStatus.Monitoring);
            reader.Configure(false, null, B);
            Assert.That(reader.Snapshot.Secondary.Celsius, Is.Null); await reader.Completion.WaitAsync(TimeSpan.FromSeconds(5));
        }
        finally { reader.Dispose(); await reader.Completion; Directory.Delete(directory, true); }
    }

    [Test]
    public async Task HungDiskQueryCannotBlockOtherDiskSnapshotsOrTeardown()
    {
        if (!OperatingSystem.IsMacOS()) { Assert.Ignore("Executable helper requires macOS."); return; }
        var directory = Path.Combine(Path.GetTempPath(), "macmon-disk-hang-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "helper");
        File.WriteAllText(path, """
            #!/bin/sh
            if [ "$1" = "100" ]; then sleep 30; fi
            printf '{"DriverId":%s,"MediaId":%s,"Status":"Monitoring","Celsius":31.85}\n' "$1" "$2"
            """ + "\n");
        File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        var reader = new MacDiskSensorReader(path);
        try
        {
            reader.Configure(true, A, B);
            await Until(() => reader.Snapshot.Secondary.Status == MacDiskSensorStatus.Monitoring);
            Assert.That(reader.Snapshot.Primary.Celsius, Is.Null);
            var watch = Stopwatch.StartNew(); for (var i = 0; i < 10000; i++) _ = reader.Snapshot;
            Assert.That(watch.Elapsed.TotalSeconds, Is.LessThan(1));
            await Until(() => reader.Snapshot.Primary.Status == MacDiskSensorStatus.Unavailable, 8);
            Assert.That(reader.Snapshot.Secondary.Celsius, Is.EqualTo(31.85));
            reader.Configure(false, A, B); await reader.Completion.WaitAsync(TimeSpan.FromSeconds(5));
        }
        finally { reader.Dispose(); await reader.Completion; Directory.Delete(directory, true); }
    }

    [Test]
    public void FrameSourceProjectsOnlyTheSelectedPhysicalDiskAndClearsItOnGapsAndDisable()
    {
        using var disk = new FakeDiskReader();
        using var source = new MacFrameSource(new SystemReader(), sensors: new SensorReader(), diskSensors: disk);
        var options = new SamplingOptions();
        Assert.That(source.Capture(options).Full.Resources.DiskTemperatureCelsius, Is.Null);
        source.HardwareSensorsEnabled = true;
        Assert.That(source.Capture(options).Full.Resources.DiskTemperatureCelsius, Is.Null, "Aggregate cannot borrow the internal SSD reading");
        source.PrimaryDiskId = A.DeviceId;
        var primary = source.Capture(options).Full;
        Assert.That(primary.Resources.DiskTemperature?.DeviceId, Is.EqualTo(A.DeviceId));
        Assert.That(primary.Resources.DiskTemperatureCelsius, Is.EqualTo(31.85));
        source.PrimaryDiskId = "missing";
        Assert.That(source.Capture(options).Full.Resources.DiskTemperatureCelsius, Is.Null);
        source.SecondaryDiskId = A.DeviceId;
        Assert.That(source.Capture(options).Full.Resources.SecondaryDiskTemperature?.DeviceId, Is.EqualTo(A.DeviceId));
        var retries = disk.Retries; source.Reset(); Assert.That(disk.Retries, Is.EqualTo(retries + 1));
        source.HardwareSensorsEnabled = false;
        Assert.That(source.Capture(options).Full.Resources.SecondaryDiskTemperatureCelsius, Is.Null);
    }
    private sealed class SensorReader : IMacSensorReader
    {
        public bool Enabled { get; set; }
        public MacSensorSnapshot Snapshot => MacSensorSnapshot.Off;
        public void Retry() { }
        public void Dispose() { }
    }
    private sealed class SystemReader : IMacSystemReader
    {
        private int _second;
        public SystemObservation Read(string path, string? networkId = null)
        {
            var second = ++_second;
            return new(DateTimeOffset.UnixEpoch.AddSeconds(second), second * Stopwatch.Frequency,
                new((uint)(second * 10), 0, (uint)(second * 90), 0), 1, 100, "/data", 50, 100)
            {
                Activity = MacActivitySnapshot.Empty with { Disks = [new(A.DeviceId, "disk0 · SSD", "counter", 1, 1, 100)
                    { DriverRegistryId = A.DriverRegistryId, MediaRegistryId = A.MediaRegistryId }] }
            };
        }
        public void Dispose() { }
    }
    private sealed class FakeDiskReader : IMacDiskSensorReader
    {
        public MacDiskSensorSnapshot Snapshot { get; private set; } = MacDiskSensorSnapshot.Off;
        public int Retries;
        public void Configure(bool enabled, MacDiskSensorTarget? primary, MacDiskSensorTarget? secondary)
        {
            MacDiskSensorObservation Value(MacDiskSensorTarget? target) => !enabled ? MacDiskSensorObservation.Empty(MacDiskSensorStatus.Off) : target is null
                ? MacDiskSensorObservation.Empty(MacDiskSensorStatus.NotSelected) : new(target, Guid.NewGuid(), MacDiskSensorStatus.Monitoring, 31.85, Stopwatch.GetTimestamp(), DateTimeOffset.UtcNow);
            Snapshot = new(Value(primary), Value(secondary));
        }
        public void Retry() { Retries++; Snapshot = MacDiskSensorSnapshot.Off; }
        public void Dispose() { }
    }
    private static async Task Until(Func<bool> ready, int seconds = 5)
    {
        var start = Stopwatch.GetTimestamp();
        while (!ready() && Stopwatch.GetElapsedTime(start).TotalSeconds < seconds) await Task.Delay(20);
        Assert.That(ready(), Is.True, "Disk sensor did not reach its expected state");
    }
}

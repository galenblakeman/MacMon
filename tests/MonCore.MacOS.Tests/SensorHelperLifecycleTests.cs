using System.Diagnostics;
using MonCore.MacOS;
using NUnit.Framework;

namespace MonCore.MacOS.Tests;

public sealed class SensorHelperLifecycleTests
{
    [Test]
    public async Task HelperIsOptInRetriesWithNewGenerationAndClosesOnDisable()
    {
        if (!OperatingSystem.IsMacOS()) { Assert.Ignore("Executable helper lifecycle requires macOS."); return; }
        var directory = Path.Combine(Path.GetTempPath(), "macmon-sensor-worker-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var helper = Path.Combine(directory, "helper");
        File.WriteAllText(helper, """
            #!/bin/sh
            while read command; do
              echo '{"Status":"Monitoring","Cpu":{"Id":"TCAD","Name":"CPU package","Celsius":50},"Gpu":null,"FanCount":0,"Fans":[]}'
            done
            """ + "\n");
        File.SetUnixFileMode(helper, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        var reader = new MacSensorReader(helper);
        try
        {
            Assert.That(reader.Snapshot.Status, Is.EqualTo(MacSensorStatus.Off));
            Assert.That(reader.Completion.IsCompleted, Is.True);
            reader.Enabled = true;
            await Until(() => reader.Snapshot.Cpu is not null);
            var first = reader.Snapshot.Generation;
            reader.Retry();
            Assert.That(reader.Snapshot.Cpu, Is.Null, "Retry invalidates the previous generation synchronously");
            await Until(() => reader.Snapshot.Cpu is not null && reader.Snapshot.Generation != first);
            reader.Enabled = false;
            Assert.That(reader.Snapshot.Status, Is.EqualTo(MacSensorStatus.Off));
            await reader.Completion.WaitAsync(TimeSpan.FromSeconds(5));
            reader.Enabled = true;
            await Until(() => reader.Snapshot.Cpu is not null);
            reader.Dispose();
            await reader.Completion.WaitAsync(TimeSpan.FromSeconds(5));
        }
        finally { reader.Dispose(); await reader.Completion; Directory.Delete(directory, true); }
    }

    [Test]
    public async Task HungHelperCannotBlockSnapshotOrDisable()
    {
        if (!OperatingSystem.IsMacOS()) { Assert.Ignore("Executable helper lifecycle requires macOS."); return; }
        var directory = Path.Combine(Path.GetTempPath(), "macmon-sensor-hang-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var helper = Path.Combine(directory, "helper");
        File.WriteAllText(helper, "#!/bin/sh\nread command\nsleep 30\n");
        File.SetUnixFileMode(helper, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        var reader = new MacSensorReader(helper);
        try
        {
            reader.Enabled = true;
            var started = Stopwatch.GetTimestamp();
            for (var i = 0; i < 10000; i++) _ = reader.Snapshot;
            Assert.That(Stopwatch.GetElapsedTime(started).TotalSeconds, Is.LessThan(1));
            await Until(() => reader.Snapshot.Status == MacSensorStatus.Unavailable, 8);
            Assert.That(reader.Snapshot.Cpu, Is.Null);
            reader.Enabled = false;
            await reader.Completion.WaitAsync(TimeSpan.FromSeconds(5));
        }
        finally { reader.Dispose(); await reader.Completion; Directory.Delete(directory, true); }
    }
    private static async Task Until(Func<bool> ready, int seconds = 5)
    {
        var start = Stopwatch.GetTimestamp();
        while (!ready() && Stopwatch.GetElapsedTime(start).TotalSeconds < seconds) await Task.Delay(20);
        Assert.That(ready(), Is.True, "Sensor worker did not reach the expected state");
    }
}

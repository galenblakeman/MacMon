using MacMon;
using MonCore.MacOS;
using NUnit.Framework;
using MonCore.Monitoring;

namespace MonCore.MacOS.Tests;

public sealed class LaunchdCsvTests
{
    [Test]
    public void ExportUsesRawObservationsEscapesLabelsAndPreservesUnknownLifetimes()
    {
        var context = new LaunchdContext(Guid.NewGuid(), 501, "Aqua");
        var snapshot = new LaunchdSnapshot(DateTimeOffset.UnixEpoch, context,
            [new(new(context, "=unsafe,\"label\""), null, -9),
             new(new(context, "verified"), 42, 0, new(42, 1234, ProcessLifetimeDomain.UnixMicroseconds))]);
        var directory = Path.Combine(Path.GetTempPath(), "macmon-csv-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "jobs.csv");
        try
        {
            File.WriteAllText(path, "old"); LaunchdCsv.Write(path, [snapshot]);
            var lines = File.ReadAllLines(path);
            Assert.That(lines.Length, Is.EqualTo(3));
            Assert.That(lines[1], Does.Contain("\"'=unsafe,\"\"label\"\"\",,-9,,,"));
            Assert.That(lines[2], Does.EndWith(",42,0,42,UnixMicroseconds,1234"));
            Assert.That(Directory.GetFiles(directory).Length, Is.EqualTo(1));
            var history = new LaunchdHistory();
            history.Record(snapshot, 1);
            Assert.That(history.Snapshots(DateTimeOffset.UnixEpoch.AddSeconds(1)), Is.Empty);
            Assert.That(history.Snapshots(), Has.Length.EqualTo(1));
        }
        finally { Directory.Delete(directory, true); }
    }
}

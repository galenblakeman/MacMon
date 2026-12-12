using System.Diagnostics;
using MacMon;
using MonCore.Monitoring;
using NUnit.Framework;

namespace MonCore.MacOS.Tests;

public sealed class CorrelatedHistoryTests
{
    private static MonitorSession Session() => new(() => throw new NotSupportedException(), () => new(), action => action(),
        identityPolicy: ProcessIdentityPolicy.ExactPaths, retainUsageHistory: true, retainConnectionProcessSamples: false);
    private static MonitorSample Sample(int second) => new(DateTimeOffset.UtcNow.AddSeconds(second - 10), 50,
        [new(42, 100, "app", 10) { LifetimeDomain = ProcessLifetimeDomain.UnixMicroseconds, ImagePath = "/App" }],
        0, MonotonicTimestamp: second * Stopwatch.Frequency) { IntervalSeconds = 1, IntervalCpuTicks = 10_000_000 };

    [Test]
    public void MatchingSidecarRestoresPeriodUsageAndStaleSidecarNeverJoinsNewResourceBytes()
    {
        var folder = Path.Combine(Path.GetTempPath(), "macmon-correlated-" + Guid.NewGuid()); Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, "history.mmh.gz"); var session = Session();
        var samples = Enumerable.Range(1, 5).Select(Sample).ToArray(); foreach (var sample in samples) session.Record(sample, sample);
        try
        {
            MacHistoryFiles.Save(path, samples.Select(sample => new MacHistoryEntry(sample, "boot-a")).ToArray(), session.CaptureInvestigation());
            if (!OperatingSystem.IsWindows())
                foreach (var file in new[] { path, MacHistoryFiles.Sidecar(path) })
                    Assert.That(File.GetUnixFileMode(file), Is.EqualTo(UnixFileMode.UserRead | UnixFileMode.UserWrite));
            var files = MacHistoryFiles.Load(path, 1800, DateTimeOffset.UtcNow, 100 * Stopwatch.Frequency);
            Assert.That(files.History.Error, Is.Null); Assert.That(files.Investigation, Is.Not.Null);
            var restored = Session(); foreach (var entry in files.History.Entries) restored.Record(entry.Sample);
            restored.RestoreInvestigation(files.Investigation!.Rebase(files.History.Entries.Select(entry => entry.Sample).ToArray(), files.History.RebasedKeys));
            Assert.That(restored.UsageHistory.Query(restored.Latest!, 10)!.Apps.Single().CpuTicks, Is.EqualTo(5_000_000));
            MacHistoryStore.Save(path, [new(Sample(6), "boot-a")]); // Resource-first interruption before the new sidecar commits.
            var stale = MacHistoryFiles.Load(path, 1800, DateTimeOffset.UtcNow, 100 * Stopwatch.Frequency);
            Assert.That(stale.History.Entries, Has.Count.EqualTo(1)); Assert.That(stale.Investigation, Is.Null);
        }
        finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
    }

    [Test]
    public void InvalidSidecarProtectsBothExistingFilesAndUnknownBootsNeverShareAnInvestigation()
    {
        var folder = Path.Combine(Path.GetTempPath(), "macmon-correlated-" + Guid.NewGuid()); Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, "history.mmh.gz");
        try
        {
            MacHistoryStore.Save(path, [new(Sample(1), "boot-a")]); File.WriteAllText(MacHistoryFiles.Sidecar(path), "preserve");
            var result = MacHistoryFiles.Load(path, 1800, DateTimeOffset.UtcNow, 100 * Stopwatch.Frequency);
            Assert.That(result.History.CanSave, Is.False); Assert.That(File.ReadAllText(MacHistoryFiles.Sidecar(path)), Is.EqualTo("preserve"));
            var saved = Sample(1); var current = Sample(2); var other = Sample(3);
            var provenance = new HistoryProvenance(null); provenance.Restore([new(saved, null)]);
            Assert.That(provenance.SameInvestigationContext(saved, current), Is.False);
            Assert.That(provenance.SameInvestigationContext(current, other), Is.True);
            provenance = new HistoryProvenance("boot-b"); provenance.Restore([new(saved, "boot-a")]);
            Assert.That(provenance.SameInvestigationContext(saved, current), Is.False);
        }
        finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
    }
}

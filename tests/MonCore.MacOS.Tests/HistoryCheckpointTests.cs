using System.Diagnostics;
using MacMon;
using MonCore.Monitoring;
using NUnit.Framework;

namespace MonCore.MacOS.Tests;

public sealed class HistoryCheckpointTests
{
    private static MacHistoryEntry[] Entries() => [new(new MonitorSample(DateTimeOffset.UtcNow, 10, [], 0,
        MonotonicTimestamp: Stopwatch.GetTimestamp()), "test-boot")];

    [Test]
    public async Task PeriodicCheckpointRecoversWithoutAnOrderlyApplicationClose()
    {
        var file = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".mmh.gz");
        long now = 0;
        var writer = new HistoryCheckpointWriter(file, clock: () => now);
        try
        {
            await writer.SetEnabled(true);
            Assert.That(writer.TryCheckpoint(Entries), Is.False);
            now = 61 * Stopwatch.Frequency;
            Assert.That(writer.TryCheckpoint(Entries), Is.True);
            await writer.Complete();
            var recovered = MacHistoryStore.Load(file, 1800, DateTimeOffset.UtcNow, Stopwatch.GetTimestamp());
            Assert.That(recovered.Error, Is.Null);
            Assert.That(recovered.Entries, Has.Count.EqualTo(1));
            Assert.That(recovered.Entries[0].BootId, Is.EqualTo("test-boot"));
        }
        finally { File.Delete(file); }
    }

    [Test]
    public async Task DisableWaitsForInflightWriteThenDeletesWithoutResurrection()
    {
        var file = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".mmh.gz");
        using var entered = new ManualResetEventSlim(); using var release = new ManualResetEventSlim();
        long now = 0;
        var writer = new HistoryCheckpointWriter(file, clock: () => now, write: (path, entries) =>
        {
            entered.Set();
            if (!release.Wait(TimeSpan.FromSeconds(5))) throw new TimeoutException();
            MacHistoryStore.Save(path, entries);
        });
        try
        {
            await writer.SetEnabled(true); now = 61 * Stopwatch.Frequency;
            Assert.That(writer.TryCheckpoint(Entries), Is.True);
            Assert.That(entered.Wait(TimeSpan.FromSeconds(5)), Is.True);
            now *= 2;
            Assert.That(writer.TryCheckpoint(() => throw new AssertionException("Cannot capture another pending write")), Is.False);
            var disabled = writer.SetEnabled(false, deleteDisabledHistory: true);
            release.Set(); await disabled; await writer.Complete();
            Assert.That(File.Exists(file), Is.False);
            Assert.That(writer.TryCheckpoint(Entries), Is.False);
        }
        finally { release.Set(); File.Delete(file); }
    }

    [Test]
    public async Task FailedCheckpointPreservesExistingFileAndDoesNotPreventDisable()
    {
        var file = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".mmh.gz");
        long now = 0; Exception? failure = null;
        File.WriteAllText(file, "preserve");
        var writer = new HistoryCheckpointWriter(file, error => failure = error, clock: () => now,
            write: (_, _) => throw new InvalidDataException("invalid snapshot"));
        try
        {
            await writer.SetEnabled(true); now = 61 * Stopwatch.Frequency;
            writer.TryCheckpoint(Entries);
            await writer.SetEnabled(false);
            Assert.That(File.ReadAllText(file), Is.EqualTo("preserve"));
            await writer.SetEnabled(false, deleteDisabledHistory: true);
            await writer.Complete();
            Assert.That(failure, Is.TypeOf<InvalidDataException>());
            Assert.That(File.Exists(file), Is.False);
        }
        finally { File.Delete(file); }
    }
}

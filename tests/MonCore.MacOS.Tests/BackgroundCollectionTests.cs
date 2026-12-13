using System.Diagnostics;
using MacMon;
using MacMon.Runtime;
using MonCore.Monitoring;
using NUnit.Framework;

namespace MonCore.MacOS.Tests;

public sealed class BackgroundCollectionTests
{
    private string _directory = null!;
    [SetUp] public void Setup() => _directory = Path.Combine(Path.GetTempPath(), "macmon-background-" + Guid.NewGuid().ToString("N"));
    [TearDown] public void Cleanup() { if (Directory.Exists(_directory)) Directory.Delete(_directory, true); }
    private static MonitorSample Sample(DateTimeOffset time, long stamp, bool gap = false) => new(time, gap ? null : 25, [], 0, gap, stamp)
    {
        ResourceOnly = true, IntervalSeconds = gap ? 0 : 2,
        Resources = new() { TotalMemoryBytes = 1024, UsedMemoryBytes = 512, ReceiveBytesPerSecond = gap ? null : 100 }
    };
    private sealed class Clock : TimeProvider
    {
        public long Seconds = 1000;
        public override long TimestampFrequency => Stopwatch.Frequency;
        public override long GetTimestamp() => Seconds * TimestampFrequency;
        public override DateTimeOffset GetUtcNow() => new DateTimeOffset(2026, 12, 12, 12, 0, 0, TimeSpan.Zero).AddSeconds(Seconds);
    }
    private static async Task Record(MacBackgroundHistory files, Clock clock, int count = 4)
    {
        var remaining = count;
        await new MacBackgroundRecorder(files, clock).RunAsync(() => Sample(clock.GetUtcNow(), clock.GetTimestamp(), remaining == count - 1), "boot", default,
            _ => { clock.Seconds += 2; return ValueTask.FromResult(remaining-- > 0); });
    }
    [Test] public async Task RecorderCommitsResourceOnlyRecentAndMinuteHistoryAndHealthOnFinalFlush()
    {
        var files = new MacBackgroundHistory(_directory); var clock = new Clock();
        await Record(files, clock);
        var recent = files.ReadRecent(); var trends = await files.ReadTrendsAsync(); var health = await files.ReadHealthAsync();
        Assert.Multiple(() =>
        {
            Assert.That(recent!.Entries, Has.Count.EqualTo(4));
            Assert.That(recent.Entries.All(entry => entry.Sample.ResourceOnly && entry.Sample.Processes.Count == 0), Is.True);
            Assert.That(trends!.Buckets, Is.Not.Empty);
            Assert.That(health!.RecentFailed || health.TrendFailed, Is.False);
            Assert.That(health.AvailableMetrics, Is.EquivalentTo(new[] { "cpu", "memory", "network" }));
            Assert.That(health.RecentCommitUtc, Is.Not.Null);
            Assert.That(health.TrendCommitUtc, Is.Not.Null);
        });
    }
    [Test] public async Task RejectedRecentSnapshotIsPreservedAndOtherArchiveContinues()
    {
        if (OperatingSystem.IsWindows()) Directory.CreateDirectory(_directory);
        else Directory.CreateDirectory(_directory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        var files = new MacBackgroundHistory(_directory); File.WriteAllText(files.RecentPath, "preserve");
        await Record(files, new Clock());
        Assert.Multiple(() =>
        {
            Assert.That(File.ReadAllText(files.RecentPath), Is.EqualTo("preserve"));
            Assert.That(File.Exists(files.TrendPath), Is.True);
        });
        Assert.That((await files.ReadHealthAsync())!.RecentFailed, Is.True);
        files.Clear(); await Record(files, new Clock());
        Assert.That(files.ReadRecent()!.Entries, Is.Not.Empty);
    }
    [Test] public async Task ClearWaitsForWriterAndCannotResurrectOldSnapshots()
    {
        var files = new MacBackgroundHistory(_directory); var clock = new Clock();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var stop = new CancellationTokenSource();
        var worker = new MacBackgroundRecorder(files, clock).RunAsync(() => Sample(clock.GetUtcNow(), clock.GetTimestamp()), "boot", stop.Token,
            async token => { entered.TrySetResult(); await Task.Delay(Timeout.Infinite, token); return false; });
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Throws<IOException>(files.Clear);
        stop.Cancel(); await worker;
        var generation = files.Generation;
        File.WriteAllText(Path.Combine(_directory, "unrelated.txt"), "keep");
        files.Clear();
        Assert.Multiple(() =>
        {
            Assert.That(files.Generation, Is.Not.EqualTo(generation));
            Assert.That(File.Exists(files.RecentPath), Is.False);
            Assert.That(File.ReadAllText(Path.Combine(_directory, "unrelated.txt")), Is.EqualTo("keep"));
        });
    }
    [Test] public void PrivateDirectoryAndSymlinkValidationRejectUnsafeStorage()
    {
        if (OperatingSystem.IsWindows()) { Assert.Ignore("Unix permissions"); return; }
        Directory.CreateDirectory(_directory);
        File.SetUnixFileMode(_directory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute | UnixFileMode.OtherWrite);
        Assert.Throws<UnauthorizedAccessException>(() => new MacBackgroundHistory(_directory).Clear());
        File.SetUnixFileMode(_directory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        File.CreateSymbolicLink(Path.Combine(_directory, "health.json"), Path.Combine(_directory, "elsewhere"));
        Assert.Throws<IOException>(() => new MacBackgroundHistory(_directory).Clear());
    }
    [Test] public void MergePrefersDesktopPreservesKeysAndMarksBackgroundWithoutProcessAbsence()
    {
        var now = DateTimeOffset.UtcNow; var stamp = 100 * Stopwatch.Frequency;
        var desktopSample = Sample(now.AddSeconds(-2), stamp - 2 * Stopwatch.Frequency) with { ResourceOnly = false };
        var desktop = new HistoryLoadResult([new(desktopSample, "boot")]);
        var background = new MacHistoryArchive(Stopwatch.Frequency,
            [new(Sample(now.AddSeconds(-8), stamp - 8 * Stopwatch.Frequency), "boot"),
             new(Sample(now.AddSeconds(-2), stamp - 2 * Stopwatch.Frequency), "boot")]);
        var merged = MacBackgroundMerge.Merge(desktop, background, 60, now, stamp);
        Assert.Multiple(() =>
        {
            Assert.That(merged.Entries, Has.Count.EqualTo(2));
            Assert.That(merged.Entries[^1].Sample.MonotonicTimestamp, Is.EqualTo(desktopSample.MonotonicTimestamp));
            Assert.That(merged.Entries[0].Sample.ResourceOnly, Is.True);
            Assert.That(merged.Entries[^1].Sample.ResourceOnly, Is.False);
            Assert.That(new HistoryProvenance("boot").CanPin(merged.Entries[0].Sample, true, true), Is.False);
        });
    }
    [Test] public void KnownSleepGapDoesNotDiscardTheEntireBackgroundSnapshot()
    {
        var now = DateTimeOffset.UtcNow;
        var background = new MacHistoryArchive(Stopwatch.Frequency,
            [new(Sample(now.AddMinutes(-10), 100 * Stopwatch.Frequency), "boot"),
             new(Sample(now.AddSeconds(-4), 102 * Stopwatch.Frequency, true), "boot"),
             new(Sample(now.AddSeconds(-2), 104 * Stopwatch.Frequency), "boot")]);
        var merged = MacBackgroundMerge.Merge(new([]), background, 3600, now, 1000 * Stopwatch.Frequency);
        Assert.That(merged.Entries, Has.Count.EqualTo(3));
        Assert.That(merged.Entries[1].Sample.IsGap, Is.True);
        Assert.That(merged.Entries[2].Sample.IsGap, Is.False);
    }
    [Test] public async Task BackgroundTrendQueriesReadCommittedFilesWithoutStartingOrModifyingTheCollector()
    {
        var files = new MacBackgroundHistory(Path.Combine(_directory, "Background")); var clock = new Clock();
        await Record(files, clock);
        var before = Directory.GetFiles(files.DirectoryPath).ToDictionary(path => path, File.ReadAllBytes);
        var result = await new MacArchives(_directory, clock).TrendsAsync("Cpu", 1, clock.GetUtcNow().AddMinutes(1), null, 120, null, default, MacArchiveSource.Background);
        Assert.That(result.Status, Is.EqualTo("ok"));
        Assert.That(((MacResourceTrends)result.Data!).Source, Is.EqualTo(MacArchiveSource.Background));
        foreach (var file in before) Assert.That(File.ReadAllBytes(file.Key), Is.EqualTo(file.Value));
        Assert.Throws<ArgumentException>(() => new MacArchives(_directory).TrendsAsync("Cpu", 1, null, null, 120, files.TrendPath, default, MacArchiveSource.Background));
    }
    [Test] public void IncidentExportKeepsResourceOnlyProvenance()
    {
        Directory.CreateDirectory(_directory);
        var path = Path.Combine(_directory, "test.mmincident");
        var sample = Sample(DateTimeOffset.UtcNow, Stopwatch.GetTimestamp());
        new IncidentRecording(IncidentRecording.CurrentVersion, Stopwatch.Frequency,
            [new(sample, null, [], null, null)], CaptureMetric.Cpu, 0).Save(path);
        Assert.That(IncidentRecording.Load(path).Observations[0].Sample.ResourceOnly, Is.True);
    }
    [Test] public void OversizedGenerationMarkerDoesNotAllocateItsPayloadOrRepairTheFile()
    {
        if (OperatingSystem.IsWindows()) Directory.CreateDirectory(_directory);
        else Directory.CreateDirectory(_directory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        var files = new MacBackgroundHistory(_directory);
        _ = files.Generation;
        File.WriteAllText(files.GenerationPath, new string('x', 4 << 20));
        var allocated = GC.GetAllocatedBytesForCurrentThread();
        Assert.That(files.Generation, Is.EqualTo(Guid.Empty));
        allocated = GC.GetAllocatedBytesForCurrentThread() - allocated;
        Assert.That(allocated, Is.LessThan(128 << 10));
        Assert.That(new FileInfo(files.GenerationPath).Length, Is.EqualTo(4 << 20));
    }
    [Test] public void CodecRoundTripKeepsBootAndResourceOnlyProvenance()
    {
        Directory.CreateDirectory(_directory);
        var path = Path.Combine(_directory, "history.bin");
        MacHistoryStore.Save(path, [new(Sample(DateTimeOffset.UtcNow, Stopwatch.GetTimestamp()), "boot-a")]);
        using var file = File.OpenRead(path); var restored = MacHistoryStore.ReadArchive(file);
        Assert.Multiple(() => { Assert.That(restored.Entries[0].Sample.ResourceOnly, Is.True); Assert.That(restored.Entries[0].BootId, Is.EqualTo("boot-a")); });
    }
    [Test] public async Task NativeResourceSamplerExcludesAllProcessAndConnectionInventory()
    {
        if (!OperatingSystem.IsMacOS()) Assert.Ignore("Darwin native collector");
        using var sampler = new MacResourceTrendSampler(); var first = sampler.Sample();
        await Task.Delay(100); var second = sampler.Sample();
        Assert.Multiple(() =>
        {
            Assert.That(first.IsGap, Is.True);
            Assert.That(second.ResourceOnly, Is.True);
            Assert.That(second.Processes, Is.Empty);
            Assert.That(second.Resources.ProcessCount, Is.Null);
            Assert.That(second.TotalCpuPercent, Is.Not.Null);
            Assert.That(second.Resources.UsedMemoryBytes, Is.GreaterThan(0));
        });
    }
}

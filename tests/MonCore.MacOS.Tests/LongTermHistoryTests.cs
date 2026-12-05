using System.Diagnostics;
using MacMon;
using MonCore.Monitoring;
using NUnit.Framework;

namespace MonCore.MacOS.Tests;

public sealed class LongTermHistoryTests
{
    private static MonitorSample Sample() => new(DateTimeOffset.UtcNow, 50,
        [new(42, 100, "app", 10) { LifetimeDomain = ProcessLifetimeDomain.UnixMicroseconds, ImagePath = "/App" }],
        0, MonotonicTimestamp: Stopwatch.GetTimestamp())
    { IntervalSeconds = 1, IntervalCpuTicks = 10_000_000, Resources = new() { TotalMemoryBytes = 4096, UsedMemoryBytes = 1024 } };

    [Test]
    public async Task ClearingTrendsKeepsUsageAndRecordingEnabledAndPersistsOnlyNewSamples()
    {
        var folder = Path.Combine(Path.GetTempPath(), "macmon-clear-trends-" + Guid.NewGuid());
        var store = new LongTermHistory(folder, "boot-a");
        try
        {
            await store.Load(); var first = Sample(); store.Record(first);
            Assert.That(store.TrendSnapshot()!.Buckets, Is.Not.Empty);
            var day = store.Usage!.CalendarDate(first.Timestamp);
            var usage = store.Usage.Query(day, day).ObservedSeconds;
            await store.ClearResourceTrends();
            Assert.That(store.TrendsEnabled, Is.True);
            Assert.That(store.TrendSnapshot()!.Buckets, Is.Empty);
            Assert.That(store.Usage.Query(day, day).ObservedSeconds, Is.EqualTo(usage));
            var next = first with { Timestamp = first.Timestamp.AddSeconds(1), MonotonicTimestamp = first.MonotonicTimestamp + Stopwatch.Frequency };
            store.Record(next);
            Assert.That(store.TrendSnapshot()!.Buckets, Is.Not.Empty);
            await store.Complete();
            var restored = new LongTermHistory(folder, "boot-a");
            try
            {
                await restored.Load();
                Assert.That(restored.TrendSnapshot()!.Buckets, Is.Not.Empty);
            }
            finally { await restored.Complete(); }
        }
        finally { await store.Complete(); if (Directory.Exists(folder)) Directory.Delete(folder, true); }
    }

    [Test]
    public async Task DailyUsageAndMinuteTrendsPersistWithoutReplayingRestoredSamples()
    {
        var folder = Path.Combine(Path.GetTempPath(), "macmon-long-term-" + Guid.NewGuid());
        var first = new LongTermHistory(folder, "boot-a"); var second = new LongTermHistory(folder, "boot-a");
        try
        {
            await first.Load(); var sample = Sample(); first.Record(sample); await first.Complete();
            await second.Load();
            var day = second.Usage!.CalendarDate(sample.Timestamp);
            var result = second.Usage.Query(day, day);
            Assert.That(result.ObservedSeconds, Is.EqualTo(1));
            Assert.That(result.Period.Apps.Single().CpuTicks, Is.EqualTo(1_000_000));
            Assert.That(result.Period.Complete, Is.False);
            Assert.That(second.Trends!.GetBuckets(DateTimeOffset.UtcNow.AddMinutes(1), TimeSpan.FromHours(1)), Is.Not.Empty);
            await second.Complete();
        }
        finally { await first.Complete(); await second.Complete(); if (Directory.Exists(folder)) Directory.Delete(folder, true); }
    }

    [Test]
    public async Task AnotherWriterCannotOverwriteTheUsageArchive()
    {
        var folder = Path.Combine(Path.GetTempPath(), "macmon-long-term-" + Guid.NewGuid()); Directory.CreateDirectory(folder);
        var file = Path.Combine(folder, "usage-history.json");
        await UsageArchive.SaveAsync(file, new UsageArchive(identityPolicy: ProcessIdentityPolicy.ExactPaths, lifetimeEpoch: "boot-a").Export());
        var original = File.ReadAllBytes(file); var store = new LongTermHistory(folder, "boot-a");
        try
        {
            using var lease = new FileStream(file + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            await store.Load(); Assert.That(store.Usage, Is.Null);
            store.Record(Sample()); await store.Complete();
            Assert.That(File.ReadAllBytes(file), Is.EqualTo(original));
        }
        finally { await store.Complete(); if (Directory.Exists(folder)) Directory.Delete(folder, true); }
    }

    [Test]
    public async Task InvalidArchivesArePreservedAndTurningTrendsOffClearsOnlyTheirArchive()
    {
        var folder = Path.Combine(Path.GetTempPath(), "macmon-long-term-" + Guid.NewGuid()); Directory.CreateDirectory(folder);
        var usageFile = Path.Combine(folder, "usage-history.json"); var trendFile = Path.Combine(folder, "resource-trends.json.gz");
        File.WriteAllText(usageFile, "preserve");
        var store = new LongTermHistory(folder, "boot-a");
        try
        {
            await store.Load(); Assert.That(store.Usage, Is.Null);
            store.Record(Sample()); await store.SetTrendsEnabled(false); await store.Complete();
            Assert.That(File.ReadAllText(usageFile), Is.EqualTo("preserve"));
            Assert.That(File.Exists(trendFile), Is.False);
        }
        finally { await store.Complete(); if (Directory.Exists(folder)) Directory.Delete(folder, true); }
    }
}

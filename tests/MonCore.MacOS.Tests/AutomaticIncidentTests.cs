using System.Diagnostics;
using MacMon;
using MonCore.Monitoring;
using NUnit.Framework;

namespace MonCore.MacOS.Tests;

public sealed class AutomaticIncidentTests
{
    private static MonitorSample Sample(int second) => new(DateTimeOffset.UnixEpoch.AddSeconds(second),
        90, [], 0, MonotonicTimestamp: (second + 1L) * Stopwatch.Frequency) { IntervalSeconds = 1 };
    private static CaptureFired Trigger(MonitorSample peak, MonitorSample fired) =>
        new(new(CaptureMetric.Cpu, true, 80, 2), fired, peak, 90, [90, 90]);

    [Test]
    public async Task IncidentKeepsPrePeakAndPostTriggerContextAndReopensAtThePeak()
    {
        var folder = Path.Combine(Path.GetTempPath(), "macmon-auto-" + Guid.NewGuid());
        var fired = Trigger(Sample(38), Sample(40)); var record = MacCaptureReports.Create(fired, folder);
        Exception? failure = null;
        var recorder = new AutomaticIncidentRecorder((_, _, error) => failure = error);
        try
        {
            Assert.That(recorder.Arm(record, fired, Enumerable.Range(0, 41).Select(Sample).ToArray(), []), Is.True);
            foreach (var second in Enumerable.Range(41, 30)) recorder.Observe(Sample(second), null);
            await recorder.Complete();
            Assert.That(failure, Is.Null);
            var saved = IncidentRecording.Load(AutomaticIncidentRecorder.PathFor(record));
            if (!OperatingSystem.IsWindows())
                Assert.That(File.GetUnixFileMode(AutomaticIncidentRecorder.PathFor(record)),
                    Is.EqualTo(UnixFileMode.UserRead | UnixFileMode.UserWrite));
            Assert.That(saved.Observations[0].Sample.Timestamp, Is.EqualTo(Sample(8).Timestamp));
            Assert.That(saved.Observations[^1].Sample.Timestamp, Is.EqualTo(Sample(70).Timestamp));
            Assert.That(saved.Observations[saved.SelectedIndex].Sample.Timestamp, Is.EqualTo(fired.Peak.Timestamp));
            Assert.That(saved.Trigger!.Metric, Is.EqualTo(CaptureMetric.Cpu));
        }
        finally { await recorder.Complete(); if (Directory.Exists(folder)) Directory.Delete(folder, true); }
    }

    [Test]
    public async Task ShutdownFinishesAvailableContextAndPendingCapturesStayBounded()
    {
        var folder = Path.Combine(Path.GetTempPath(), "macmon-auto-" + Guid.NewGuid());
        var fired = Trigger(Sample(1), Sample(2));
        var completed = new List<string>();
        var recorder = new AutomaticIncidentRecorder((_, path, error) => { Assert.That(error, Is.Null); if (path is not null) completed.Add(path); });
        try
        {
            for (var i = 0; i < AutomaticIncidentRecorder.MaximumPending; i++)
                Assert.That(recorder.Arm(MacCaptureReports.Create(fired, folder), fired, [Sample(1), Sample(2)], []), Is.True);
            Assert.That(recorder.Arm(MacCaptureReports.Create(fired, folder), fired, [], []), Is.False);
            recorder.Observe(Sample(3), null); await recorder.Complete();
            Assert.That(completed, Has.Count.EqualTo(AutomaticIncidentRecorder.MaximumPending));
            foreach (var file in completed)
                Assert.That(IncidentRecording.Load(file).Observations[^1].Sample.Timestamp, Is.EqualTo(Sample(3).Timestamp));
            Assert.That(recorder.PendingCount, Is.Zero);
            Assert.That(recorder.Arm(MacCaptureReports.Create(fired, folder), fired, [], []), Is.False);
        }
        finally { await recorder.Complete(); if (Directory.Exists(folder)) Directory.Delete(folder, true); }
    }
    [Test]
    public async Task AutomaticRetentionKeepsTwoHundredOwnedBundlesAndPreservesManualAndCorruptFiles()
    {
        var folder = Path.Combine(Path.GetTempPath(), "macmon-auto-retention-" + Guid.NewGuid());
        var fired = Trigger(Sample(1), Sample(2)); var record = MacCaptureReports.Create(fired, folder);
        var incidentFolder = Path.GetDirectoryName(AutomaticIncidentRecorder.PathFor(record))!;
        Directory.CreateDirectory(incidentFolder);
        var recording = IncidentWorkspace.Capture([Sample(1), Sample(2)], [], Sample(1)).Snapshot() with
            { Trigger = new(CaptureMetric.Cpu, 80, 2, 90, "", null, null) };
        var manual = IncidentLibrary.Save(new IncidentWorkspace(recording), incidentFolder);
        var corrupt = Path.Combine(incidentFolder, $"MacMon-{Guid.NewGuid():N}.mmincident");
        File.WriteAllText(corrupt, "preserve"); File.SetLastWriteTimeUtc(corrupt, DateTime.UnixEpoch);
        Exception? failure = null;
        var recorder = new AutomaticIncidentRecorder((_, _, error) => failure = error, afterSeconds: 0);
        try
        {
            for (var i = 0; i < 201; i++) recording.Save(Path.Combine(incidentFolder, $"MacMon-{Guid.NewGuid():N}.mmincident"));
            Assert.That(recorder.Arm(record, fired, [Sample(1), Sample(2)], []), Is.True);
            await recorder.Complete();
            Assert.That(failure, Is.Null);
            Assert.That(File.Exists(manual), Is.True);
            Assert.That(File.ReadAllText(corrupt), Is.EqualTo("preserve"));
            Assert.That(Directory.EnumerateFiles(incidentFolder, "*.mmincident").Count(file => file != manual && file != corrupt), Is.EqualTo(200));
        }
        finally { await recorder.Complete(); if (Directory.Exists(folder)) Directory.Delete(folder, true); }
    }

}

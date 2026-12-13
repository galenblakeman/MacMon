using System.Diagnostics;
using MacMon;
using MonCore.MacOS;
using NUnit.Framework;
using MonCore.Monitoring;

namespace MonCore.MacOS.Tests;

public sealed class ProcessPresentationTests
{
    private static ProcessUsage Process(int pid, string path, double cpu, ulong memory = 100) =>
        new(pid, pid * 100, "worker", cpu, memory)
        { LifetimeDomain = ProcessLifetimeDomain.UnixMicroseconds, ImagePath = path, ThreadCount = 2 };

    private static MonitorSample Sample(int second, params ProcessUsage[] processes) =>
        new(DateTimeOffset.UnixEpoch.AddSeconds(second), 20, processes, 0,
            MonotonicTimestamp: (second + 1) * Stopwatch.Frequency) { IndependentProcessReadings = true };

    [Test]
    public void GpuSortUsesGpuRatherThanCpuAndKeepsMissingReadingsLast()
    {
        var sample = Sample(1, Process(1, "/A", 99), Process(2, "/B", 1) with { GpuPercent = 25 },
            Process(3, "/C", 50) with { GpuPercent = 0 });
        var rows = ProcessPresentation.Rows([sample], sample, false, ProcessSort.Gpu, "",
            new(MacFrameSource.IdentityPolicy), false);
        Assert.That(rows.Select(row => row.Process.ProcessId), Is.EqualTo(new[] { 2, 3, 1 }));
        Assert.That(rows.Select(row => row.Gpu), Is.EqualTo(new[] { "25.0%", "0.0%", "—" }));
        Assert.That(rows[0].Trail.Values, Is.EqualTo(new double?[] { 25 }));
        Assert.That(rows[0].Trail.Maximum, Is.EqualTo(100));
        Assert.That((rows[0] with { State = PinnedProcessState.Exited }).Gpu, Is.EqualTo("—"));
    }

    [Test]
    public void GroupedGpuAndItsTrailUseTheBusiestMemberLikeWinMon()
    {
        var sample = Sample(1, Process(1, "/A", 1) with { GpuPercent = 150 },
            Process(2, "/A", 50) with { GpuPercent = 75 }, Process(3, "/A", 0));
        var row = ProcessPresentation.Rows([sample], sample, true, ProcessSort.Gpu, "",
            new(MacFrameSource.IdentityPolicy), false).Single();
        Assert.That(row.Process.GpuPercent, Is.EqualTo(150));
        Assert.That(row.Trail.Values, Is.EqualTo(new double?[] { 150 }));
        Assert.That(row.Trail.Maximum, Is.EqualTo(150));
    }

    [Test]
    public void GroupingUsesExactPathsAndSortsByResidentSum()
    {
        var sample = Sample(1, Process(1, "/A", 2, 100), Process(2, "/A", 3, 200), Process(3, "/a", 1, 250));
        var rows = ProcessPresentation.Rows([sample], sample, true, ProcessSort.Memory, "",
            new(MacFrameSource.IdentityPolicy), false);
        Assert.Multiple(() =>
        {
            Assert.That(rows, Has.Length.EqualTo(2));
            Assert.That(rows[0].Process.ImagePath, Is.EqualTo("/A"));
            Assert.That(rows[0].Process.MemberCount, Is.EqualTo(2));
            Assert.That(rows[0].Process.WorkingSetBytes, Is.EqualTo(300));
            Assert.That(rows[0].Process.ObservedCpuPercent, Is.EqualTo(5));
            Assert.That(rows[0].Path, Does.Contain("shared pages"));
        });
    }

    [Test]
    public void ProcessHistoriesShareOneScaleAcrossRows()
    {
        var sample = Sample(1, Process(1, "/A", 1, 100), Process(2, "/B", 50, 900));
        var pins = new ProcessPins(MacFrameSource.IdentityPolicy);
        var cpu = ProcessPresentation.Rows([sample], sample, false, ProcessSort.Cpu, "", pins, false);
        Assert.That(cpu.Select(row => row.Trail.Maximum), Is.All.EqualTo(100));
        var memory = ProcessPresentation.Rows([sample], sample, false, ProcessSort.Memory, "", pins, false);
        Assert.That(memory.Select(row => row.Trail.Maximum), Is.All.EqualTo(900));
    }

    [Test]
    public void GroupSearchMatchesMemberPidAndKeepsWholeGroup()
    {
        var sample = Sample(1, Process(11, "/A", 2), Process(22, "/A", 3));
        var rows = ProcessPresentation.Rows([sample], sample, true, ProcessSort.Cpu, "22",
            new(MacFrameSource.IdentityPolicy), false);
        Assert.That(rows.Single().Process.MemberCount, Is.EqualTo(2));
    }

    [TestCase(false), TestCase(true)]
    public void ResourceOnlyMomentDoesNotTurnPinsIntoApparentProcessExits(bool grouped)
    {
        var original = Process(1, "/A", 2);
        var pins = new ProcessPins(MacFrameSource.IdentityPolicy);
        pins.Toggle(original, grouped);
        var first = Sample(1, original);
        var background = Sample(2) with { ResourceOnly = true };
        Assert.That(ProcessPresentation.Rows([first, background], background, grouped, ProcessSort.Cpu, "", pins,
            false, historical: true), Is.Empty);
    }

    [Test]
    public void IndividualPinCannotFollowReusedPidAndIsNotDuplicated()
    {
        var original = Process(1, "/A", 2);
        var pins = new ProcessPins(MacFrameSource.IdentityPolicy);
        pins.Toggle(original, false);
        var first = Sample(1, original);
        Assert.That(ProcessPresentation.Rows([first], first, false, ProcessSort.Cpu, "", pins, false), Has.Length.EqualTo(1));
        var latest = Sample(2, original with { CreationTicks = 999, CpuPercent = 10 });
        var rows = ProcessPresentation.Rows([first, latest], latest, false, ProcessSort.Cpu, "", pins, false);
        Assert.Multiple(() =>
        {
            Assert.That(rows, Has.Length.EqualTo(2));
            Assert.That(rows[0].Pinned, Is.True);
            Assert.That(rows[0].State, Is.EqualTo(PinnedProcessState.Exited));
            Assert.That(rows[0].Cpu, Is.EqualTo("—"));
            Assert.That(rows[1].Process.CreationTicks, Is.EqualTo(999));
        });
    }

    [Test]
    public void GroupPinFollowsNewLifetimeAndMissingTrailValuesStayMissing()
    {
        var original = Process(1, "/A", 2);
        var pins = new ProcessPins(MacFrameSource.IdentityPolicy);
        pins.Toggle(original, true);
        var latest = Sample(3, Process(2, "/A", 4));
        var rows = ProcessPresentation.Rows([Sample(1, original), Sample(2), latest], latest,
            true, ProcessSort.Cpu, "", pins, true);
        Assert.Multiple(() =>
        {
            Assert.That(rows.Single().State, Is.EqualTo(PinnedProcessState.Present));
            Assert.That(rows[0].Trail.Values, Is.EqualTo(new double?[] { 2, null, 4 }));
        });
    }

    [Test]
    public void TrailBreaksAcrossWakeGapAndUnavailableGroupMember()
    {
        var first = Sample(1, Process(1, "/A", 2));
        var last = Sample(10, Process(1, "/A", 4), Process(2, "/A", 0) with { CpuAvailable = false });
        var row = ProcessPresentation.Rows([first, last], last, true, ProcessSort.Cpu, "",
            new(MacFrameSource.IdentityPolicy), false).Single();
        Assert.That(row.Trail.Values, Is.EqualTo(new double?[] { 2, null, null }));
    }
}

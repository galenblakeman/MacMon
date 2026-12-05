using System.Diagnostics;
using MonCore.MacOS;
using MonCore.Monitoring;
using NUnit.Framework;

namespace MonCore.MacOS.Tests;

public sealed class ProcessSuspensionTests
{
    private static ProcessUsage Selected => new(123, 100000456, "Example", 0)
    { LifetimeDomain = ProcessLifetimeDomain.UnixMicroseconds, ImagePath = "/Applications/Example.app/Contents/MacOS/Example" };
    private sealed class Api : IMacSignalApi
    {
        public uint UserId => 501;
        public int SelfPid => 999;
        internal uint Status = 2, Owner = 501, Version = 1;
        internal ulong Start = 100;
        internal bool Missing, Absent;
        internal int Error;
        internal List<(int Signal, uint Version)> Signals = [];
        public bool IsAbsent(int pid) => Absent;
        public MacActionSnapshot? ReadTarget(int pid) => Missing || pid != 123 ? null : new(
            new(123, 1, Start, 456, "Example", 0, 0, 1) { EffectiveUserId = Owner, Status = Status },
            new() { Value7 = Version }, Selected.ImagePath);
        public int Signal(AuditToken token, int signal)
        { Signals.Add((signal, token.Value7)); return Error; }
    }
    [Test]
    public void OwnershipRejectsExternalStopsAndKeepsOriginalGenerationThroughResume()
    {
        var api = new Api { Status = 4 }; var stops = new MacProcessSuspensions(api);
        Assert.That(stops.Suspend(Selected), Is.Not.Null); Assert.That(api.Signals, Is.Empty);
        Assert.That(stops.Resume(Selected), Is.Not.Null);
        api.Status = 2;
        Assert.That(stops.Suspend(Selected), Is.Null); Assert.That(stops.Count, Is.EqualTo(1));
        Assert.That(stops.Suspend(Selected), Is.Not.Null);
        Assert.That(stops.IsSuspended(Selected), Is.False);
        api.Status = 4; Assert.That(stops.IsSuspended(Selected), Is.True);
        api.Missing = true; Assert.That(stops.IsSuspended(Selected), Is.Null); api.Missing = false;
        api.Version = 2; // The original audit-token version, not the fresh lookup, must be sent.
        Assert.That(stops.Resume(Selected), Is.Null);
        Assert.That(api.Signals, Is.EqualTo(new[] { (17, 1u), (19, 1u) }));
        Assert.That(stops.Count, Is.Zero);
    }
    [Test]
    public void ResumeNeverSignalsAReusedPidAndFailedCleanupRemainsRetryable()
    {
        var api = new Api(); var stops = new MacProcessSuspensions(api);
        Assert.That(stops.Suspend(Selected), Is.Null);
        api.Status = 4; api.Error = 1;
        Assert.That(stops.ResumeAll(), Has.Length.EqualTo(1)); Assert.That(stops.Count, Is.EqualTo(1));
        api.Error = 0; api.Start = 101;
        Assert.That(stops.ResumeAll(), Is.Empty); Assert.That(stops.Count, Is.Zero);
        Assert.That(api.Signals.Count(s => s.Signal == 19), Is.EqualTo(1), "No signal is delivered to the replacement");
    }
    [Test]
    public void CriticalPathsOwnersAndInaccessibleTargetsStayProtected()
    {
        foreach (var path in new[] { "/System/Library/CoreServices/Finder.app/Contents/MacOS/Finder", "/usr/libexec/example", "/Applications/MacMon.app/Contents/MacOS/MacMon" })
            Assert.That(MacProcessSuspensions.Eligible(Selected with { ImagePath = path }), Is.False);
        var api = new Api { Owner = 0 }; var stops = new MacProcessSuspensions(api);
        Assert.That(stops.Suspend(Selected), Is.Not.Null); Assert.That(api.Signals, Is.Empty);
        api.Owner = 501; stops.Suspend(Selected); api.Missing = true;
        Assert.That(stops.ResumeAll(), Has.Length.EqualTo(1)); Assert.That(stops.Count, Is.EqualTo(1));
        api.Absent = true; Assert.That(stops.ResumeAll(), Is.Empty); Assert.That(stops.Count, Is.Zero);
    }
    [Test]
    public async Task NativeDisposableChildStopsAndResumesBeforeCleanup()
    {
        if (!OperatingSystem.IsMacOS()) Assert.Ignore("macOS integration");
        using var child = Process.Start(new ProcessStartInfo("/bin/sleep") { UseShellExecute = false, ArgumentList = { "30" } })!;
        var api = new DarwinProcessApi(); var info = api.ReadIdentity(child.Id)!;
        var selected = new ProcessUsage(child.Id, checked((long)(info.StartSeconds * 1000000 + info.StartMicroseconds)), "sleep", 0)
            { LifetimeDomain = ProcessLifetimeDomain.UnixMicroseconds, ImagePath = api.ReadPath(child.Id) };
        var stops = new MacProcessSuspensions();
        try
        {
            Assert.That(stops.Suspend(selected), Is.Null);
            var timeout = Stopwatch.StartNew();
            while (api.ReadIdentity(child.Id)?.Status != 4 && timeout.Elapsed < TimeSpan.FromSeconds(2)) await Task.Delay(10);
            Assert.That(api.ReadIdentity(child.Id)?.Status, Is.EqualTo(4));
            Assert.That(stops.ResumeAll(), Is.Empty);
            timeout.Restart();
            while (api.ReadIdentity(child.Id)?.Status == 4 && timeout.Elapsed < TimeSpan.FromSeconds(2)) await Task.Delay(10);
            Assert.That(api.ReadIdentity(child.Id)?.Status, Is.Not.EqualTo(4));
        }
        finally { stops.ResumeAll(); if (!child.HasExited) child.Kill(); await child.WaitForExitAsync(); }
    }
}

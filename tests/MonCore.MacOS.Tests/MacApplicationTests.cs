using MacMon;
using MonCore.MacOS;
using NUnit.Framework;
using MonCore.Monitoring;

namespace MonCore.MacOS.Tests;

public sealed class MacApplicationTests
{
    private const string PathValue = "/Applications/Example.app/Contents/MacOS/Example";
    private static NativeProcessInfo Native => new(42, 1, 10, 500, "Example", null, null, null);
    private static ProcessUsage Expected => new(42, 10_000_500, "Example", 0)
    { LifetimeDomain = ProcessLifetimeDomain.UnixMicroseconds, ImagePath = PathValue };
    private sealed class Processes : IMacProcessApi
    {
        public NativeProcessInfo? Before = Native;
        public NativeProcessInfo? After = Native;
        public string Path = PathValue;
        private int _reads;
        public int[]? EnumeratePids() => [42];
        public NativeProcessInfo? ReadInfo(int pid) => Before;
        public NativeProcessInfo? ReadIdentity(int pid) => _reads++ == 0 ? Before : After;
        public string ReadPath(int pid) => Path;
    }
    private sealed class Applications(NativeApplicationInfo? application) : IMacApplicationApi
    {
        public int Calls;
        public NativeApplicationInfo? Read(int pid) { Calls++; return application; }
    }

    [TestCase(0, MacApplicationKind.Regular)]
    [TestCase(1, MacApplicationKind.Accessory)]
    [TestCase(2, MacApplicationKind.Background)]
    public void RegistrationPolicyRequiresExactNativeLifetimeAndPath(long policy, MacApplicationKind kind)
    {
        var snapshot = new MacApplicationInspector(new Processes(), new Applications(new(42, PathValue, policy))).Read(Expected);
        Assert.That(snapshot!.Identity, Is.EqualTo(Expected.Identity)); Assert.That(snapshot.Kind, Is.EqualTo(kind));
        Assert.That(snapshot.ObservedAt, Is.GreaterThan(DateTimeOffset.UtcNow.AddSeconds(-10)));
    }

    [Test]
    public void MissingRegistrationDoesNotInventAWindowOrGlobalApplicationState()
    {
        var result = new MacApplicationInspector(new Processes(), new Applications(null)).Read(Expected);
        Assert.That(result!.Kind, Is.EqualTo(MacApplicationKind.NotTracked));
        Assert.That(Expected.HasAppWindow, Is.Null);
        Assert.That(ApplicationClassification.Description(result), Is.EqualTo("Not tracked as a user application"));
    }

    [Test]
    public void ReusedPidsPathsTerminatedApplicationsAndUnknownPoliciesStayUnavailable()
    {
        foreach (var processes in new[] { new Processes { Before = Native with { StartMicroseconds = 501 } },
                     new Processes { After = Native with { StartMicroseconds = 501 } }, new Processes { Path = PathValue.ToLowerInvariant() },
                     new Processes { Before = null }, new Processes { After = null } })
            Assert.That(new MacApplicationInspector(processes, new Applications(new(42, PathValue, 0))).Read(Expected), Is.Null);
        foreach (var native in new[] { new NativeApplicationInfo(43, PathValue, 0), new(42, PathValue + "new", 0),
                     new(42, PathValue, 3), new(42, PathValue, 0, true) })
            Assert.That(new MacApplicationInspector(new Processes(), new Applications(native)).Read(Expected), Is.Null);
        var applications = new Applications(new(42, PathValue, 0));
        Assert.That(new MacApplicationInspector(new Processes(), applications).Read(Expected with { LifetimeDomain = ProcessLifetimeDomain.WindowsFileTime }), Is.Null);
        Assert.That(applications.Calls, Is.Zero);
    }

    [Test]
    public void PresentationRejectsUnknownRolesAndMismatchedObservationIdentities()
    {
        var snapshot = new MacApplicationSnapshot(Expected.Identity, (MacApplicationKind)99, DateTimeOffset.UtcNow);
        Assert.That(ApplicationClassification.Description(snapshot), Is.EqualTo("Unavailable"));
        var wrong = snapshot with { Identity = new(43, 10_000_500, ProcessLifetimeDomain.UnixMicroseconds), Kind = MacApplicationKind.Regular };
        var selected = new PinnedProcess(Expected, PinnedProcessState.Present);
        var sample = new MonitorSample(DateTimeOffset.UtcNow, 0, [Expected], 0);
        var text = ProcessDetails.Text(selected, sample, false, false, application: wrong, applicationChecked: true);
        Assert.That(text, Does.Contain("Current macOS application role: Unavailable"));
        Assert.That(text, Does.Not.Contain("Application role observed:"));
    }

    [Test]
    public void NativeSelfInspectionMatchesLifetimeAndRejectsATamperedToken()
    {
        if (!OperatingSystem.IsMacOS()) { Assert.Ignore("AppKit/libproc require macOS."); return; }
        var api = new DarwinProcessApi(); var info = api.ReadIdentity(Environment.ProcessId)!;
        var process = new ProcessUsage(Environment.ProcessId, checked((long)(info.StartSeconds * 1_000_000 + info.StartMicroseconds)), info.Name, 0)
        { LifetimeDomain = ProcessLifetimeDomain.UnixMicroseconds, ImagePath = api.ReadPath(Environment.ProcessId) };
        var inspector = new MacApplicationInspector(); var snapshot = inspector.Read(process);
        Assert.That(snapshot, Is.Not.Null); Assert.That(snapshot!.Identity, Is.EqualTo(process.Identity));
        Assert.That(inspector.Read(process with { CreationTicks = process.CreationTicks + 1 }), Is.Null);
    }
}

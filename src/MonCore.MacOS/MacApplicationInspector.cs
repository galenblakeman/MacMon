using System.Runtime.InteropServices;
using MonCore.Monitoring;

namespace MonCore.MacOS;

public enum MacApplicationKind { NotTracked, Regular, Accessory, Background }
public sealed record MacApplicationSnapshot(ProcessLifetimeIdentity Identity, MacApplicationKind Kind, DateTimeOffset ObservedAt);
internal sealed record NativeApplicationInfo(int ProcessId, string ExecutablePath, long ActivationPolicy, bool Terminated = false);
internal interface IMacApplicationApi { NativeApplicationInfo? Read(int pid); }

/// <summary>On-demand Launch Services registration, with BSD lifetime/path checks around the native query.</summary>
public sealed class MacApplicationInspector
{
    private readonly IMacProcessApi _processes;
    private readonly IMacApplicationApi _applications;
    public MacApplicationInspector() : this(new DarwinProcessApi(), new DarwinApplicationApi()) { }
    internal MacApplicationInspector(IMacProcessApi processes, IMacApplicationApi applications)
    { _processes = processes; _applications = applications; }
    public MacApplicationSnapshot? Read(ProcessUsage expected)
    {
        if (expected.ProcessId <= 1 || expected.LifetimeDomain != ProcessLifetimeDomain.UnixMicroseconds ||
            expected.CreationTicks <= 0 || string.IsNullOrEmpty(expected.ImagePath)) return null;
        if (!Matches(expected, _processes.ReadIdentity(expected.ProcessId), _processes.ReadPath(expected.ProcessId))) return null;
        var application = _applications.Read(expected.ProcessId);
        if (!Matches(expected, _processes.ReadIdentity(expected.ProcessId), _processes.ReadPath(expected.ProcessId))) return null;
        if (application is null) return new(expected.Identity, MacApplicationKind.NotTracked, DateTimeOffset.UtcNow);
        return DescribeApplication(expected, application);
    }
    private static MacApplicationSnapshot? DescribeApplication(ProcessUsage expected, NativeApplicationInfo application)
    {
        if (application.Terminated || application.ProcessId != expected.ProcessId || application.ExecutablePath != expected.ImagePath ||
            application.ActivationPolicy is < 0 or > 2) return null;
        return new(expected.Identity, application.ActivationPolicy switch
        { 0 => MacApplicationKind.Regular, 1 => MacApplicationKind.Accessory, _ => MacApplicationKind.Background }, DateTimeOffset.UtcNow);
    }

    internal static bool Matches(ProcessUsage expected, NativeProcessInfo? actual, string path) =>
        actual is not null && actual.ProcessId == expected.ProcessId && actual.StartMicroseconds < 1_000_000 &&
        (UInt128)actual.StartSeconds * 1_000_000 + actual.StartMicroseconds == (UInt128)expected.CreationTicks &&
        path == expected.ImagePath;
}

internal sealed class DarwinApplicationApi : IMacApplicationApi
{
    private static readonly Lazy<nint> Framework = new(() => NativeLibrary.Load("/System/Library/Frameworks/AppKit.framework/AppKit"));
    private const string ObjC = "/usr/lib/libobjc.A.dylib";
    public NativeApplicationInfo? Read(int pid)
    {
        if (!OperatingSystem.IsMacOS()) throw new PlatformNotSupportedException();
        _ = Framework.Value;
        var pool = Send(Class("NSAutoreleasePool"), Selector("new"));
        try
        {
            var application = SendPid(Class("NSRunningApplication"), Selector("runningApplicationWithProcessIdentifier:"), pid);
            if (application == 0) return null;
            var nativePid = SendInt(application, Selector("processIdentifier"));
            var policy = (long)Send(application, Selector("activationPolicy"));
            var url = Send(application, Selector("executableURL"));
            var path = url == 0 ? "" : Text(Send(url, Selector("path")));
            return new(nativePid, path, policy, SendBool(application, Selector("isTerminated")));
        }
        finally { if (pool != 0) Send(pool, Selector("drain")); }
    }
    private static string Text(nint value)
    {
        if (value == 0 || (long)Send(value, Selector("length")) is < 1 or > 4096) return "";
        var pointer = Send(value, Selector("UTF8String"));
        return pointer == 0 ? "" : Marshal.PtrToStringUTF8(pointer) ?? "";
    }
    [DllImport(ObjC, EntryPoint = "objc_getClass")] private static extern nint Class([MarshalAs(UnmanagedType.LPUTF8Str)] string name);
    [DllImport(ObjC, EntryPoint = "sel_registerName")] private static extern nint Selector([MarshalAs(UnmanagedType.LPUTF8Str)] string name);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern nint Send(nint receiver, nint selector);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern int SendInt(nint receiver, nint selector);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")][return: MarshalAs(UnmanagedType.I1)] private static extern bool SendBool(nint receiver, nint selector);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern nint SendPid(nint receiver, nint selector, int pid);
}

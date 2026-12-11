using MonCore.Monitoring;

namespace MonCore.MacOS;

/// <summary>Only audit-token-bound stops initiated here can be resumed. POSIX stops are not reference counted.</summary>
public sealed class MacProcessSuspensions
{
    private readonly IMacSignalApi _api;
    private readonly Dictionary<ProcessLifetimeIdentity, MacProcessActionTarget> _owned = [];
    public MacProcessSuspensions() : this(new DarwinSignalApi()) { }
    internal MacProcessSuspensions(IMacSignalApi api) => _api = api;
    public int Count => _owned.Count;
    public bool Owns(ProcessUsage process) => _owned.ContainsKey(process.Identity);
    public bool? IsSuspended(ProcessUsage process)
    {
        if (!Owns(process)) return false;
        var current = _api.ReadTarget(process.ProcessId);
        if (current is null) return null;
        if (!SameLifetime(process, current)) return false;
        return current.Info.Status is 2 or 3 ? false : current.Info.Status == 4 ? true : null;
    }
    public static bool Eligible(ProcessUsage process) => process.ProcessId > 1 && process.ImagePath.StartsWith('/') &&
        !process.ImagePath.StartsWith("/System/", StringComparison.Ordinal) &&
        !process.ImagePath.StartsWith("/usr/libexec/", StringComparison.Ordinal) &&
        !process.ImagePath.Contains("/MacMon.app/", StringComparison.Ordinal) && process.Name != "MacMon";
    public string? Suspend(ProcessUsage process)
    {
        if (!Eligible(process) || Owns(process) || Count >= 32) return "This process cannot be suspended.";
        if (IsAncestor(process.ProcessId)) return "This process cannot be suspended.";
        var target = new MacProcessActions(_api).Prepare(process);
        var snapshot = _api.ReadTarget(process.ProcessId);
        if (target is null || snapshot is null || snapshot.Info.Status is not (2 or 3) ||
            !SameLifetime(process, snapshot) || snapshot.Info.EffectiveUserId != _api.UserId || snapshot.ImagePath != process.ImagePath)
            return "The process changed, is already stopped, or cannot be suspended.";
        var error = _api.Signal(target.Token, 17);
        if (error != 0) return "macOS rejected the suspension request.";
        _owned.Add(process.Identity, target);
        return null;
    }
    public string? Resume(ProcessUsage process)
    {
        if (!_owned.TryGetValue(process.Identity, out var target)) return "MacMon did not suspend this process.";
        var current = _api.ReadTarget(process.ProcessId);
        if (current is null)
        {
            if (!_api.IsAbsent(process.ProcessId)) return "The suspended process is inaccessible; resume could not be verified.";
        }
        else if (SameLifetime(process, current))
        {
            if (current.Info.EffectiveUserId != _api.UserId) return "The suspended process changed owner; resume was refused.";
            // Always send CONT for an owned stop: STOP may still be pending when BSD reports running.
            if (current.Info.Status is 2 or 3 or 4)
            {
                var error = _api.Signal(target.Token, 19);
                if (error != 0) return "macOS rejected the resume request.";
            }
            else if (current.Info.Status != 5) return "The suspended process state is unavailable.";
        }
        // A new lifetime at this PID proves the owned lifetime has exited; never signal its replacement.
        _owned.Remove(process.Identity);
        return null;
    }
    public string[] ResumeAll() => _owned.Values.ToArray().Select(t => Resume(t.Process)).Where(e => e is not null).Select(e => e!).ToArray();
    private static bool SameLifetime(ProcessUsage selected, MacActionSnapshot current) =>
        current.Info.ProcessId == selected.ProcessId && selected.LifetimeDomain == ProcessLifetimeDomain.UnixMicroseconds &&
        (UInt128)current.Info.StartSeconds * 1000000 + current.Info.StartMicroseconds == (UInt128)selected.CreationTicks;
    private bool IsAncestor(int pid)
    {
        // Never stop this monitor's ancestors, which can own its terminal or launch environment.
        var parent = _api.SelfPid;
        var visited = new HashSet<int>();
        while (parent > 1 && visited.Count < 64 && visited.Add(parent))
        {
            if (parent == pid) return true;
            var ancestor = _api.ReadTarget(parent);
            if (ancestor?.Info.ProcessId != parent) break;
            parent = ancestor.Info.ParentProcessId;
        }
        return false;
    }
}

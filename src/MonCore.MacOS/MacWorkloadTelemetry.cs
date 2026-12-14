using System.Diagnostics;
using System.Runtime.InteropServices;

namespace MonCore.MacOS;

/// <summary>Read-only machine telemetry without process, disk or network collection.</summary>
public sealed class MacWorkloadTelemetry : IDisposable
{
    private readonly uint _host;
    private CpuLoad? _previous;
    private CpuLoad[]? _previousCores;
    private long _lastRead;
    private bool _disposed;
    public MacWorkloadTelemetry()
    {
        if (!OperatingSystem.IsMacOS()) throw new PlatformNotSupportedException();
        _host = HostSelf();
    }
    public MacWorkloadObservation Read(string? metalRegistryId)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var now = Stopwatch.GetTimestamp();
        uint count = 4;
        CpuLoad? current = Statistics(_host, 3, out var load, ref count) == 0 && count == 4 ? load : null;
        var interval = _lastRead == 0 ? 0 : (now - _lastRead) / (double)Stopwatch.Frequency;
        var cpu = interval is > 0 and <= 2.5 && _previous is { } before && current is { } after ? Percent(before, after) : null;
        var cores = ReadCores();
        var corePercent = interval is > 0 and <= 2.5 && cores is not null && _previousCores?.Length == cores.Length
            ? cores.Select((value, index) => Percent(_previousCores[index], value)).ToArray() : null;
        _previousCores = cores;
        _previous = current; _lastRead = now;
        var devices = DarwinGpuReader.ReadDevices();
        var matches = ulong.TryParse(metalRegistryId, out var id) ? devices.Where(device => device.RegistryId == id).ToArray() : [];
        var selected = matches.Length == 1 ? matches[0] : null;
        return new(now, cpu, selected?.Percent, selected is not null && devices.Count == 1, corePercent);
    }
    private CpuLoad[]? ReadCores()
    {
        nint buffer = 0; uint words = 0;
        try
        {
            if (ProcessorInfo(_host, 2, out var processors, out buffer, out words) != 0 ||
                buffer == 0 || processors is 0 or > 256 || words != processors * 4) return null;
            var counters = new int[words]; Marshal.Copy(buffer, counters, 0, counters.Length);
            return Enumerable.Range(0, (int)processors).Select(index => new CpuLoad
            {
                User = unchecked((uint)counters[index * 4]), System = unchecked((uint)counters[index * 4 + 1]),
                Idle = unchecked((uint)counters[index * 4 + 2]), Nice = unchecked((uint)counters[index * 4 + 3])
            }).ToArray();
        }
        finally { if (buffer != 0 && words > 0) _ = VmDeallocate(TaskSelf(), buffer, (nuint)words * sizeof(uint)); }
    }
    [DllImport("/usr/lib/libSystem.B.dylib", EntryPoint = "host_processor_info")] private static extern int ProcessorInfo(uint host, int flavor, out uint processors, out nint info, out uint count);
    [DllImport("/usr/lib/libSystem.B.dylib", EntryPoint = "vm_deallocate")] private static extern int VmDeallocate(uint task, nint address, nuint size);
    private static double? Percent(CpuLoad before, CpuLoad after)
    {
        // Native CPU tick counters are unsigned and wrap; calculate each delta modulo 2^32.
        var user = unchecked(after.User - before.User); var system = unchecked(after.System - before.System);
        var idle = unchecked(after.Idle - before.Idle); var nice = unchecked(after.Nice - before.Nice);
        var total = (double)user + system + idle + nice;
        return total > 0 ? (user + (double)system + nice) / total * 100 : null;
    }
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_host != 0) _ = Deallocate(TaskSelf(), _host);
    }
    [StructLayout(LayoutKind.Sequential)] private struct CpuLoad { public uint User, System, Idle, Nice; }
    [DllImport("/usr/lib/libSystem.B.dylib", EntryPoint = "mach_host_self")] private static extern uint HostSelf();
    [DllImport("/usr/lib/libSystem.B.dylib", EntryPoint = "task_self_trap")] private static extern uint TaskSelf();
    [DllImport("/usr/lib/libSystem.B.dylib", EntryPoint = "mach_port_deallocate")] private static extern int Deallocate(uint task, uint name);
    [DllImport("/usr/lib/libSystem.B.dylib", EntryPoint = "host_statistics")] private static extern int Statistics(uint host, int flavor, out CpuLoad load, ref uint count);
}

public sealed record MacWorkloadObservation(long ObservedAt, double? CpuPercent, double? GpuPercent, bool GpuTemperatureMatches, double?[]? CpuCores = null);

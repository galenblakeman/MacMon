using System.Diagnostics;
using MonCore.Monitoring;

namespace MonCore.MacOS;

internal sealed record MacProcessObservation(ProcessLifetimeIdentity Identity, DateTimeOffset? StartedAtUtc,
    string Name, string ImagePath, int ParentProcessId, ulong? CpuNanoseconds, ulong? ResidentBytes,
    long? ThreadCount, long MonotonicTimestamp)
{
    public MacProcessGpuObservation? Gpu { get; init; }
    public ulong? DiskReadBytes { get; init; }
    public ulong? DiskWriteBytes { get; init; }
}

internal sealed record MacProcessBatch(IReadOnlyList<MacProcessObservation> Processes, int UnavailableProcesses,
    bool EnumerationAvailable = true);

internal interface IMacProcessReader : IDisposable
{
    MacProcessBatch Read();
}

internal sealed record NativeProcessInfo(int ProcessId, int ParentProcessId, ulong StartSeconds,
    ulong StartMicroseconds, string Name, ulong? CpuNanoseconds, ulong? ResidentBytes, long? ThreadCount)
{
    public uint? EffectiveUserId { get; init; }
    public uint Status { get; init; }
    public ulong? DiskReadBytes { get; init; }
    public ulong? DiskWriteBytes { get; init; }
    public ulong? PhysicalFootprintBytes { get; init; }
    public int? Nice { get; init; }
}

internal interface IMacProcessApi
{
    int[]? EnumeratePids();
    NativeProcessInfo? ReadInfo(int pid);
    string ReadPath(int pid);
    NativeProcessInfo? ReadIdentity(int pid);
}

internal sealed class MacProcessReader(IMacProcessApi api, Func<IReadOnlyList<MacGpuClient>>? readGpu = null) : IMacProcessReader
{
    public MacProcessReader() : this(new DarwinProcessApi(), DarwinProcessGpuReader.Read) { }
    private Dictionary<ProcessLifetimeIdentity, (string Name, string Path)> _metadata = [];

    public MacProcessBatch Read()
    {
        var pids = api.EnumeratePids();
        if (pids is null) { _metadata.Clear(); return new MacProcessBatch([], 0, false); }
        var result = new List<MacProcessObservation>(pids.Length);
        var metadata = new Dictionary<ProcessLifetimeIdentity, (string Name, string Path)>(_metadata.Count);
        var pending = new List<(NativeProcessInfo Info, string Path, long Instant)>();
        var unavailable = CollectPending(pids, pending);

        // All initial identities precede the registry scan; verify again afterwards to reject PID reuse.
        IReadOnlyList<MacGpuClient> clients;
        try { clients = readGpu?.Invoke() ?? []; }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or
            DllNotFoundException or EntryPointNotFoundException) { clients = []; }
        var gpuTimestamp = Stopwatch.GetTimestamp();
        var byPid = clients.ToLookup(client => client.ProcessId);
        foreach (var (info, path, instant) in pending)
        {
            var pid = info.ProcessId;
            var verified = api.ReadIdentity(pid);
            if (verified is null || verified.ProcessId != pid || verified.StartSeconds != info.StartSeconds ||
                verified.StartMicroseconds != info.StartMicroseconds)
            {
                unavailable++;
                continue;
            }

            var token = checked((long)(info.StartSeconds * 1_000_000 + info.StartMicroseconds));
            var identity = new ProcessLifetimeIdentity(pid, token, ProcessLifetimeIdentity.UnixMicroseconds);
            var name = info.Name;
            var imagePath = path;
            // Always read and verify fresh metadata. Share only equal immutable
            // strings so retained observations do not hold a copy per second.
            if (_metadata.TryGetValue(identity, out var previous))
            {
                if (name == previous.Name) name = previous.Name;
                if (imagePath == previous.Path) imagePath = previous.Path;
            }
            metadata.Add(identity, (name, imagePath));
            DateTimeOffset? start = null;
            // Display time is optional and never participates in identity equality.
            if (info.StartSeconds <= 253402300799UL)
                start = DateTimeOffset.FromUnixTimeSeconds((long)info.StartSeconds)
                    .AddTicks((long)info.StartMicroseconds * 10);
            result.Add(new MacProcessObservation(
                identity, start, name, imagePath, info.ParentProcessId, info.CpuNanoseconds, info.ResidentBytes,
                info.ThreadCount, instant) { Gpu = new(gpuTimestamp, byPid[pid].ToArray()), DiskReadBytes = info.DiskReadBytes, DiskWriteBytes = info.DiskWriteBytes });
        }

        _metadata = metadata; // Drop exited, denied and unverified lifetimes on every census.
        return new MacProcessBatch(result, unavailable);
    }

    public void Dispose() => _metadata.Clear();
    private int CollectPending(int[] pids, List<(NativeProcessInfo Info, string Path, long Instant)> pending)
    {
        var unavailable = 0;
        foreach (var pid in pids.Distinct())
        {
            if (pid <= 0) continue;
            var info = api.ReadInfo(pid);
            var instant = Stopwatch.GetTimestamp();
            if (info is null || info.ProcessId != pid || info.StartSeconds == 0 ||
                info.StartMicroseconds >= 1_000_000 ||
                info.StartSeconds > ((ulong)long.MaxValue - info.StartMicroseconds) / 1_000_000)
            {
                unavailable++;
                continue;
            }

            var path = api.ReadPath(pid);
            pending.Add((info, path, instant));
        }

        return unavailable;
    }
}

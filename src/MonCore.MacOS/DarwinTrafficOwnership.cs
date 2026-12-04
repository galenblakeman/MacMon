using System.Buffers.Binary;
using System.Runtime.InteropServices;
using MonCore.Monitoring;

namespace MonCore.MacOS;

internal readonly record struct MacTrafficProcessIdentity(ulong UniqueId, Guid ExecutableUuid);
internal interface IMacTrafficOwnership
{
    MacTrafficProcessIdentity? Verify(MacProcessObservation process);
}

internal sealed unsafe partial class DarwinTrafficOwnership : IMacTrafficOwnership
{
    private readonly DarwinProcessApi _api = new();
    public MacTrafficProcessIdentity? Verify(MacProcessObservation process)
    {
        if (process.Identity.Domain != ProcessLifetimeDomain.UnixMicroseconds || process.ImagePath.Length == 0 ||
            !Matches(_api.ReadIdentity(process.Identity.ProcessId), process.Identity) ||
            _api.ReadPath(process.Identity.ProcessId) != process.ImagePath) return null;
        Span<byte> unique = stackalloc byte[56]; unique.Clear();
        int length;
        fixed (byte* pointer = unique) length = ProcPidInfo(process.Identity.ProcessId, 17, 0, pointer, unique.Length);
        if (length != unique.Length || _api.ReadPath(process.Identity.ProcessId) != process.ImagePath) return null;
        Span<byte> verified = stackalloc byte[56]; verified.Clear();
        fixed (byte* pointer = verified) length = ProcPidInfo(process.Identity.ProcessId, 17, 0, pointer, verified.Length);
        if (length != verified.Length || !unique[..24].SequenceEqual(verified[..24]) ||
            !Matches(_api.ReadIdentity(process.Identity.ProcessId), process.Identity)) return null;
        var id = BinaryPrimitives.ReadUInt64LittleEndian(unique[16..]);
        var uuid = new Guid(unique[..16]);
        return id > 0 && uuid != Guid.Empty ? new(id, uuid) : null;
    }
    private static bool Matches(NativeProcessInfo? info, ProcessLifetimeIdentity identity) =>
        info is { StartSeconds: > 0, StartMicroseconds: < 1_000_000 } && info.ProcessId == identity.ProcessId &&
        info.StartSeconds <= ((ulong)long.MaxValue - info.StartMicroseconds) / 1_000_000 &&
        (long)(info.StartSeconds * 1_000_000 + info.StartMicroseconds) == identity.StartToken;
    [LibraryImport("/usr/lib/libproc.dylib", EntryPoint = "proc_pidinfo")]
    private static partial int ProcPidInfo(int pid, int flavor, ulong arg, void* buffer, int length);
}

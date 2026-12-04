using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using MonCore.Monitoring;

namespace MonCore.MacOS;

internal sealed record MacSocketObservation(ulong SocketId, ulong Generation, TransportProtocol Protocol,
    IPEndPoint Local, IPEndPoint? Remote, TcpState? State);
internal sealed record MacDescriptorBatch(bool Available, int[] SocketDescriptors, bool LimitReached = false, uint? OpenFileCount = null);
internal sealed record MacSocketRead(bool Available, MacSocketObservation? Socket);
internal interface IMacSocketApi
{
    MacDescriptorBatch ReadDescriptors(int pid);
    MacSocketRead ReadSocket(int pid, int descriptor);
}
internal interface IMacConnectionsReader
{
    NetworkConnectionsFrame Read(MacProcessBatch processes);
}

/// <summary>Descriptor observations, never traffic counters. All ownership is verified within this pass.</summary>
internal sealed class MacConnectionsReader(IMacProcessApi processes, IMacSocketApi sockets, TimeProvider? time = null) : IMacConnectionsReader
{
    public MacConnectionsReader() : this(new DarwinProcessApi(), new DarwinSocketApi()) { }
    private readonly TimeProvider _time = time ?? TimeProvider.System;
    internal const int MaximumProcesses = 4096, MaximumEndpoints = 16384, MaximumSocketQueries = 32768;
    public NetworkConnectionsFrame Read(MacProcessBatch batch)
    {
        var endpoints = new List<NetworkConnection>();
        var unavailable = batch.UnavailableProcesses;
        var failedSockets = 0;
        var readable = 0;
        var queries = 0;
        var limited = false;
        var started = _time.GetTimestamp();
        var seenPids = new HashSet<int>();
        foreach (var process in batch.Processes)
        {
            if (!seenPids.Add(process.Identity.ProcessId)) continue;
            if (seenPids.Count > MaximumProcesses || queries >= MaximumSocketQueries ||
                endpoints.Count >= MaximumEndpoints || _time.GetElapsedTime(started).TotalMilliseconds >= 150)
            { limited = true; break; }
            if (process.Identity.Domain != ProcessLifetimeIdentity.UnixMicroseconds || process.Identity.ProcessId <= 0 || process.Identity.StartToken <= 0)
            { unavailable++; continue; }
            var pid = process.Identity.ProcessId;
            bool SameOwner() => Identity(processes.ReadIdentity(pid)) == process.Identity &&
                processes.ReadPath(pid) == process.ImagePath;
            if (!SameOwner()) { unavailable++; continue; }
            var descriptors = sockets.ReadDescriptors(pid);
            limited |= descriptors.LimitReached;
            if (!descriptors.Available) { unavailable++; continue; }
            var owned = new List<NetworkConnection>();
            var seenSockets = new HashSet<(ulong Socket, ulong Generation)>();
            foreach (var fd in descriptors.SocketDescriptors.Distinct())
            {
                if (++queries > MaximumSocketQueries || endpoints.Count + owned.Count >= MaximumEndpoints ||
                    _time.GetElapsedTime(started).TotalMilliseconds >= 150)
                { limited = true; break; }
                var result = sockets.ReadSocket(pid, fd);
                if (!result.Available) { failedSockets++; continue; }
                if (result.Socket is not { } socket) continue; // Non-IP and non-TCP/UDP descriptors are outside this inventory.
                if (socket.SocketId != 0 && !seenSockets.Add((socket.SocketId, socket.Generation))) continue;
                owned.Add(new(pid, process.Identity.StartToken, socket.Protocol, socket.Local, socket.Remote, socket.State)
                    { LifetimeDomain = process.Identity.Domain });
            }
            // Reject an exited/reused process or changed executable, including every endpoint collected for it.
            if (!SameOwner()) { unavailable++; continue; }
            readable++;
            endpoints.AddRange(owned);
        }
        var available = batch.EnumerationAvailable && readable > 0;
        // An actually empty process census is a successful empty observation.
        available |= batch.EnumerationAvailable && batch.Processes.Count == 0 && batch.UnavailableProcesses == 0;
        return new NetworkConnectionsFrame(endpoints.ToArray(), new(available), new(available))
        {
            LifetimeDomain = ProcessLifetimeIdentity.UnixMicroseconds, ObservedMonotonicTimestamp = Stopwatch.GetTimestamp(),
            Incomplete = !batch.EnumerationAvailable || unavailable > 0 || failedSockets > 0 || limited,
            UnavailableProcesses = unavailable, UnavailableSockets = failedSockets, LimitReached = limited
        };
    }
    private static ProcessLifetimeIdentity? Identity(NativeProcessInfo? info) => info is { ProcessId: > 0, StartSeconds: > 0, StartMicroseconds: < 1_000_000 } &&
        info.StartSeconds <= ((ulong)long.MaxValue - info.StartMicroseconds) / 1_000_000
        ? new(info.ProcessId, (long)(info.StartSeconds * 1_000_000 + info.StartMicroseconds), ProcessLifetimeIdentity.UnixMicroseconds) : null;
}

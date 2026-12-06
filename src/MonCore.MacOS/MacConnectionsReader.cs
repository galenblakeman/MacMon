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
        var pass = new ReadPass(batch.UnavailableProcesses, _time.GetTimestamp());
        foreach (var process in batch.Processes)
        {
            if (!pass.SeenPids.Add(process.Identity.ProcessId)) continue;
            if (PassLimitReached(pass)) { pass.Limited = true; break; }
            if (!ValidIdentity(process.Identity)) { pass.Unavailable++; continue; }
            ReadProcess(process, pass);
        }
        return Frame(batch, pass);
    }

    private sealed class ReadPass(int unavailable, long started)
    {
        internal readonly List<NetworkConnection> Endpoints = [];
        internal readonly HashSet<int> SeenPids = [];
        internal readonly long Started = started;
        internal int Unavailable = unavailable, FailedSockets, Readable, Queries;
        internal bool Limited;
    }
    private bool PassLimitReached(ReadPass pass) => pass.SeenPids.Count > MaximumProcesses ||
        pass.Queries >= MaximumSocketQueries || pass.Endpoints.Count >= MaximumEndpoints ||
        _time.GetElapsedTime(pass.Started).TotalMilliseconds >= 150;
    private static bool ValidIdentity(ProcessLifetimeIdentity identity) =>
        identity.Domain == ProcessLifetimeIdentity.UnixMicroseconds && identity.ProcessId > 0 && identity.StartToken > 0;
    private bool SameOwner(MacProcessObservation process) =>
        Identity(processes.ReadIdentity(process.Identity.ProcessId)) == process.Identity &&
        processes.ReadPath(process.Identity.ProcessId) == process.ImagePath;

    private void ReadProcess(MacProcessObservation process, ReadPass pass)
    {
        if (!SameOwner(process)) { pass.Unavailable++; return; }
        var descriptors = sockets.ReadDescriptors(process.Identity.ProcessId);
        pass.Limited |= descriptors.LimitReached;
        if (!descriptors.Available) { pass.Unavailable++; return; }
        var owned = ReadSockets(process, descriptors, pass);
        // Reject an exited/reused process or changed executable, including every endpoint collected for it.
        if (!SameOwner(process)) { pass.Unavailable++; return; }
        pass.Readable++;
        pass.Endpoints.AddRange(owned);
    }

    private List<NetworkConnection> ReadSockets(MacProcessObservation process, MacDescriptorBatch descriptors, ReadPass pass)
    {
        var owned = new List<NetworkConnection>();
        var seenSockets = new HashSet<(ulong Socket, ulong Generation)>();
        foreach (var fd in descriptors.SocketDescriptors.Distinct())
        {
            if (++pass.Queries > MaximumSocketQueries || pass.Endpoints.Count + owned.Count >= MaximumEndpoints ||
                _time.GetElapsedTime(pass.Started).TotalMilliseconds >= 150)
            { pass.Limited = true; break; }
            var result = sockets.ReadSocket(process.Identity.ProcessId, fd);
            if (!result.Available) { pass.FailedSockets++; continue; }
            if (result.Socket is not { } socket) continue; // Non-IP and non-TCP/UDP descriptors are outside this inventory.
            if (socket.SocketId != 0 && !seenSockets.Add((socket.SocketId, socket.Generation))) continue;
            owned.Add(new(process.Identity.ProcessId, process.Identity.StartToken, socket.Protocol, socket.Local, socket.Remote, socket.State)
                { LifetimeDomain = process.Identity.Domain });
        }
        return owned;
    }

    private static NetworkConnectionsFrame Frame(MacProcessBatch batch, ReadPass pass)
    {
        var available = batch.EnumerationAvailable && pass.Readable > 0;
        // An actually empty process census is a successful empty observation.
        available |= batch.EnumerationAvailable && batch.Processes.Count == 0 && batch.UnavailableProcesses == 0;
        return new NetworkConnectionsFrame(pass.Endpoints.ToArray(), new(available), new(available))
        {
            LifetimeDomain = ProcessLifetimeIdentity.UnixMicroseconds, ObservedMonotonicTimestamp = Stopwatch.GetTimestamp(),
            Incomplete = !batch.EnumerationAvailable || pass.Unavailable > 0 || pass.FailedSockets > 0 || pass.Limited,
            UnavailableProcesses = pass.Unavailable, UnavailableSockets = pass.FailedSockets, LimitReached = pass.Limited
        };
    }
    private static ProcessLifetimeIdentity? Identity(NativeProcessInfo? info) => info is { ProcessId: > 0, StartSeconds: > 0, StartMicroseconds: < 1_000_000 } &&
        info.StartSeconds <= ((ulong)long.MaxValue - info.StartMicroseconds) / 1_000_000
        ? new(info.ProcessId, (long)(info.StartSeconds * 1_000_000 + info.StartMicroseconds), ProcessLifetimeIdentity.UnixMicroseconds) : null;
}

using System.Buffers.Binary;
using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using MonCore.MacOS;
using NUnit.Framework;
using MonCore.Monitoring;

namespace MonCore.MacOS.Tests;

public sealed class MacConnectionsTests
{
    private static byte[] SocketBytes(bool v6 = false, bool udp = false)
    {
        var bytes = new byte[792];
        void Int(int offset, int value) => BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(offset), value);
        Int(176, udp ? 2 : 1); Int(180, udp ? 17 : 6); Int(184, v6 ? 30 : 2); Int(256, udp ? 1 : 2);
        bytes[288] = v6 ? (byte)2 : (byte)1;
        BinaryPrimitives.WriteUInt16BigEndian(bytes.AsSpan(268), 43210);
        BinaryPrimitives.WriteUInt16BigEndian(bytes.AsSpan(264), 443);
        (v6 ? IPAddress.IPv6Loopback : IPAddress.Loopback).GetAddressBytes().CopyTo(bytes, v6 ? 312 : 324);
        (v6 ? IPAddress.Parse("2001:db8::5") : IPAddress.Parse("192.0.2.5")).GetAddressBytes().CopyTo(bytes, v6 ? 296 : 308);
        Int(344, 4);
        return bytes;
    }
    [TestCase(false, false)] [TestCase(true, false)] [TestCase(false, true)] [TestCase(true, true)]
    public void SdkLayoutDecodesFamiliesNetworkByteOrderAndTcpState(bool v6, bool udp)
    {
        var decoded = DarwinSocketApi.Decode(SocketBytes(v6, udp));
        Assert.That(decoded.Available, Is.True);
        var socket = decoded.Socket!;
        Assert.That(socket.Local.Port, Is.EqualTo(43210));
        Assert.That(socket.Local.Address, Is.EqualTo(v6 ? IPAddress.IPv6Loopback : IPAddress.Loopback));
        Assert.That(socket.Protocol, Is.EqualTo(udp ? TransportProtocol.Udp : TransportProtocol.Tcp));
        Assert.That(socket.State, Is.EqualTo(udp ? null : TcpState.Established));
        Assert.That(socket.Remote?.Port, udp ? Is.Null : Is.EqualTo(443));
    }
    [Test]
    public void UnknownStatesInvalidLayoutsNonIpAndScopedAddressesDoNotInventPeers()
    {
        Assert.That(DarwinSocketApi.Decode(new byte[791]).Available, Is.False);
        var bytes = SocketBytes();
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(344), 1234);
        Assert.That(DarwinSocketApi.Decode(bytes).Socket!.State, Is.Null);
        BinaryPrimitives.WriteUInt16BigEndian(bytes.AsSpan(264), 0);
        Assert.That(DarwinSocketApi.Decode(bytes).Socket!.Remote, Is.Null);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(184), 1);
        Assert.That(DarwinSocketApi.Decode(bytes).Socket, Is.Null);
        bytes = SocketBytes();
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(256), 99);
        Assert.That(DarwinSocketApi.Decode(bytes).Available, Is.False, "Unknown TCP layouts are incomplete, not empty");
        bytes = SocketBytes();
        BinaryPrimitives.WriteUInt16BigEndian(bytes.AsSpan(268), 0);
        Assert.That(DarwinSocketApi.Decode(bytes).Socket, Is.Null, "Unbound sockets are not endpoints");
        bytes = SocketBytes(true);
        IPAddress.Parse("fe80::1").GetAddressBytes().CopyTo(bytes, 312);
        bytes[314] = 0; bytes[315] = 9;
        Assert.That(DarwinSocketApi.Decode(bytes).Socket!.Local.Address.ToString(), Is.EqualTo("fe80::1%9"));
        bytes = SocketBytes();
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(184), 30); // Dual-mode socket with an IPv4 PCB.
        Assert.That(DarwinSocketApi.Decode(bytes).Socket!.Local.AddressFamily, Is.EqualTo(AddressFamily.InterNetwork));
    }
    private sealed class Api : IMacProcessApi, IMacSocketApi
    {
        public bool Denied, Changed, PathChanged;
        public int Reads;
        public int[] Descriptors = [3, 4];
        public MacSocketObservation Socket = new(100, 1, TransportProtocol.Tcp, new(IPAddress.Loopback, 4000), new(IPAddress.Loopback, 5000), TcpState.Established);
        public int[]? EnumeratePids() => [42];
        public NativeProcessInfo? ReadInfo(int pid) => ReadIdentity(pid);
        public string ReadPath(int pid) => PathChanged && Reads >= 2 ? "/replacement" : "/app";
        public NativeProcessInfo? ReadIdentity(int pid) { Reads++; return new(pid, 1, Changed && Reads >= 2 ? 20UL : 10UL, 0, "app", null, null, null); }
        public MacDescriptorBatch ReadDescriptors(int pid) => new(!Denied, Descriptors);
        public MacSocketRead ReadSocket(int pid, int descriptor) => new(true, Socket);
    }
    private static MacProcessBatch Batch() => new([new(new(42, 10_000_000, ProcessLifetimeIdentity.UnixMicroseconds),
        DateTimeOffset.UnixEpoch, "app", "/app", 1, null, null, null, 1)], 0);
    [Test]
    public void DuplicateSocketDescriptorsAreDeduplicatedAndOwnershipRacesDiscardTheWholeProcess()
    {
        var api = new Api();
        var reader = new MacConnectionsReader(api, api);
        var frame = reader.Read(Batch());
        Assert.That(frame.Connections, Has.Count.EqualTo(1));
        Assert.That(frame.Connections[0].Identity, Is.EqualTo(Batch().Processes[0].Identity));
        api.Changed = true; api.Reads = 0;
        frame = reader.Read(Batch());
        Assert.That(frame.Connections, Is.Empty); Assert.That(frame.Incomplete, Is.True);
        Assert.That(frame.UnavailableProcesses, Is.EqualTo(1));
        api.Changed = false; api.Reads = 0; api.PathChanged = true;
        Assert.That(reader.Read(Batch()).Connections, Is.Empty);
        api.PathChanged = false; api.Denied = true;
        frame = reader.Read(Batch());
        Assert.That(frame.Available, Is.False); Assert.That(frame.Incomplete, Is.True);
        var empty = reader.Read(new([], 0));
        Assert.That(empty.Available, Is.True); Assert.That(empty.Incomplete, Is.False);
        Assert.That(reader.Read(new([], 0, false)).Available, Is.False);
    }

    [Test]
    public void ScanWorkIsBoundedAndPartialResultsNeverPretendToBeACompleteInventory()
    {
        var api = new Api { Descriptors = Enumerable.Range(0, 40000).ToArray() };
        var frame = new MacConnectionsReader(api, api).Read(Batch());
        Assert.That(frame.LimitReached, Is.True);
        Assert.That(frame.PartiallyAvailable, Is.True);
        Assert.That(frame.Connections, Has.Count.EqualTo(1));
    }

    private sealed class SystemReader : IMacSystemReader
    {
        private int _tick;
        public void Dispose() { }
        public SystemObservation Read(string volumePath, string? networkId = null) => new(DateTimeOffset.UnixEpoch.AddSeconds(++_tick),
            _tick * Stopwatch.Frequency, new((uint)(_tick * 20), 0, (uint)(_tick * 80), 0), 1, 1000, "/", 100, 1000);
    }
    private sealed class ProcessReader : IMacProcessReader
    {
        public void Dispose() { }
        public MacProcessBatch Read() => Batch();
    }
    private sealed class EndpointReader : IMacConnectionsReader
    {
        public bool Fail;
        public NetworkConnectionsFrame Read(MacProcessBatch processes) => Fail ? throw new IOException("Unavailable")
            : new([], new(true), new(true)) { LifetimeDomain = ProcessLifetimeIdentity.UnixMicroseconds };
    }
    [Test]
    public void EndpointFailuresDoNotDiscardCpuAndConnectionObservationsBelongToTheirSample()
    {
        var endpoints = new EndpointReader();
        using var source = new MacFrameSource(new SystemReader(), new ProcessReader(), endpoints);
        Assert.That(source.Capture(new()).Connections!.Available, Is.True);
        endpoints.Fail = true;
        var second = source.Capture(new());
        Assert.That(second.Full.TotalCpuPercent, Is.EqualTo(20));
        Assert.That(second.Connections!.Available, Is.False);
        Assert.That(second.Connections.Incomplete, Is.True);
        Assert.That(second.Full.Processes, Has.Count.EqualTo(1));
    }
    [DllImport("/usr/lib/libSystem.B.dylib", EntryPoint = "dup", SetLastError = true)]
    private static extern int Dup(int descriptor);
    [DllImport("/usr/lib/libSystem.B.dylib", EntryPoint = "close")]
    private static extern int Close(int descriptor);

    [Test]
    public void NativeOrdinaryUserTcpAndUdpEndpointsHaveVerifiedUnixOwners()
    {
        if (!OperatingSystem.IsMacOS()) Assert.Ignore("Native macOS integration.");
        foreach (var address in new[] { IPAddress.Loopback, IPAddress.IPv6Loopback })
        {
            using var listener = new TcpListener(address, 0);
            listener.Start();
            using var client = new TcpClient(address.AddressFamily);
            client.Connect((IPEndPoint)listener.LocalEndpoint);
            using var accepted = listener.AcceptTcpClient();
            using var udp = new UdpClient(new IPEndPoint(address, 0));
            udp.Connect(address, ((IPEndPoint)listener.LocalEndpoint).Port); // Configure a UDP peer without sending any data.
            var duplicate = Dup(client.Client.Handle.ToInt32());
            Assert.That(duplicate, Is.GreaterThanOrEqualTo(0));
            try
            {
            var batch = new MacProcessReader().Read();
            var self = new MacProcessBatch(batch.Processes.Where(p => p.Identity.ProcessId == Environment.ProcessId).ToArray(), 0);
            var frame = new MacConnectionsReader().Read(self);
            Assert.That(frame.Available, Is.True);
            Assert.That(frame.Incomplete, Is.False);
            Assert.That(frame.Connections.Any(c => c.Protocol == TransportProtocol.Tcp && c.LocalEndpoint.Equals(listener.LocalEndpoint) && c.State == TcpState.Listen), Is.True);
            Assert.That(frame.Connections.Count(c => c.State == TcpState.Established && c.LocalEndpoint.Equals(client.Client.LocalEndPoint) &&
                c.RemoteEndpoint?.Equals(client.Client.RemoteEndPoint) == true), Is.EqualTo(1), "Duplicated descriptors describe one socket with the exact peer");
            Assert.That(frame.Connections.Any(c => c.Protocol == TransportProtocol.Udp && c.LocalEndpoint.Equals(udp.Client.LocalEndPoint) && c.RemoteEndpoint is null && c.State is null), Is.True);
            Assert.That(frame.Connections.All(c => c.Identity == self.Processes.Single().Identity), Is.True);
            }
            finally { _ = Close(duplicate); }
        }
    }
}

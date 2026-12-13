using System.Buffers.Binary;
using System.Net;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using MonCore.Monitoring;

namespace MonCore.MacOS;

/// <summary>Fixed public libproc SDK layouts (sys/proc_info.h); no shell, DNS, payloads or elevation.</summary>
internal sealed unsafe partial class DarwinSocketApi(Func<int, byte[], (int Written, int Error)>? readDescriptors = null) : IMacSocketApi
{
    internal const int SocketInfoSize = 792, DescriptorSize = 8, MaximumDescriptors = 32768;
    private const string LibProc = "/usr/lib/libproc.dylib";
    private byte[] _descriptors = new byte[256 * DescriptorSize];
    private readonly Func<int, byte[], (int Written, int Error)> _readDescriptors = readDescriptors ?? ReadNativeDescriptors;
    public MacDescriptorBatch ReadDescriptors(int pid)
    {
        while (true)
        {
            // A short reply is already a complete fresh census. Avoid a sizing
            // syscall for every process; retry full buffers without publishing
            // their potentially truncated prefixes.
            var (written, error) = _readDescriptors(pid, _descriptors);
            if (InvalidDescriptorLength(written, error) || written > _descriptors.Length) return new(false, []);
            if (written < _descriptors.Length) return DecodeDescriptors(_descriptors.AsSpan(0, written));
            if (_descriptors.Length == MaximumDescriptors * DescriptorSize) return new(false, [], true);
            _descriptors = new byte[Math.Min(MaximumDescriptors * DescriptorSize, _descriptors.Length * 2)];
        }
    }
    private static (int Written, int Error) ReadNativeDescriptors(int pid, byte[] storage)
    {
        int written;
        fixed (byte* buffer = storage) written = ProcPidInfo(pid, 1, 0, buffer, storage.Length);
        return (written, Marshal.GetLastPInvokeError());
    }
    private static bool InvalidDescriptorLength(int length, int error) =>
        length < 0 || length == 0 && error != 0 || length % DescriptorSize != 0;

    public MacSocketRead ReadSocket(int pid, int descriptor)
    {
        var buffer = stackalloc byte[SocketInfoSize];
        if (ProcPidFdInfo(pid, descriptor, 3, buffer, SocketInfoSize) != SocketInfoSize) return new(false, null);
        return Decode(new ReadOnlySpan<byte>(buffer, SocketInfoSize));
    }
    internal static MacSocketRead Decode(ReadOnlySpan<byte> data)
    {
        if (data.Length != SocketInfoSize) return new(false, null);
        var family = Int(data, 184);
        var type = Int(data, 176);
        var protocol = Int(data, 180);
        var kind = Int(data, 256);
        if (!InternetSocket(family, type, protocol))
            return new(true, null);
        if (kind != (type == 1 ? 2 : 1)) return new(false, null);
        if (!ValidEndpointLayout(data)) return new(false, null);
        var v6 = family == 30 && (data[288] & 2) != 0;
        var local = Address(data.Slice(312, 16), v6, BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(340, 2)));
        var remote = Address(data.Slice(296, 16), v6, BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(340, 2)));
        var localPort = BinaryPrimitives.ReadUInt16BigEndian(data.Slice(268, 2));
        if (localPort == 0) return new(true, null); // Unbound sockets have no observable local endpoint yet.
        var remotePort = BinaryPrimitives.ReadUInt16BigEndian(data.Slice(264, 2));
        var transport = type == 1 ? TransportProtocol.Tcp : TransportProtocol.Udp;
        var peer = Peer(transport, remote, remotePort);
        return new(true, new(BinaryPrimitives.ReadUInt64LittleEndian(data.Slice(160, 8)),
            BinaryPrimitives.ReadUInt64LittleEndian(data.Slice(272, 8)), transport, new(local, localPort), peer,
            transport == TransportProtocol.Tcp ? TcpStateFor(Int(data, 344)) : null));
    }
    private static IPAddress Address(ReadOnlySpan<byte> bytes, bool v6, ushort index)
    {
        if (!v6) return new IPAddress(bytes.Slice(12, 4));
        var address = new IPAddress(bytes);
        if (!address.IsIPv6LinkLocal && !(bytes[0] == 0xff && (bytes[1] & 15) == 2)) return address;
        var copy = bytes.ToArray();
        var embeddedScope = BinaryPrimitives.ReadUInt16BigEndian(bytes.Slice(2, 2));
        copy[2] = copy[3] = 0;
        return new IPAddress(copy, embeddedScope == 0 ? index : embeddedScope);
    }
    internal static TcpState? TcpStateFor(int state) => state switch
    {
        0 => TcpState.Closed, 1 => TcpState.Listen, 2 => TcpState.SynSent, 3 => TcpState.SynReceived,
        4 => TcpState.Established, 5 => TcpState.CloseWait, 6 => TcpState.FinWait1, 7 => TcpState.Closing,
        8 => TcpState.LastAck, 9 => TcpState.FinWait2, 10 => TcpState.TimeWait, _ => null
    };
    [LibraryImport(LibProc, EntryPoint = "proc_pidinfo", SetLastError = true)]
    private static partial int ProcPidInfo(int pid, int flavor, ulong argument, void* buffer, int size);
    [LibraryImport(LibProc, EntryPoint = "proc_pidfdinfo", SetLastError = true)]
    private static partial int ProcPidFdInfo(int pid, int descriptor, int flavor, void* buffer, int size);

    private static int Int(ReadOnlySpan<byte> bytes, int offset) => BinaryPrimitives.ReadInt32LittleEndian(bytes.Slice(offset, 4));
    private static bool InternetSocket(int family, int type, int protocol) =>
        (family is 2 or 30) && (type == 1 && protocol == 6 || type == 2 && protocol == 17);
    private static bool ValidEndpointLayout(ReadOnlySpan<byte> data) =>
        (data[288] & 3) != 0 && Int(data, 264) is >= 0 and <= 65535 && Int(data, 268) is >= 0 and <= 65535;
    private static IPEndPoint? Peer(TransportProtocol transport, IPAddress remote, ushort port) =>
        transport == TransportProtocol.Tcp && port != 0 && !remote.Equals(IPAddress.Any) && !remote.Equals(IPAddress.IPv6Any)
            ? new(remote, port) : null;
    private static MacDescriptorBatch DecodeDescriptors(ReadOnlySpan<byte> descriptors)
    {
        var result = new List<int>();
        for (var offset = 0; offset < descriptors.Length; offset += DescriptorSize)
            if (BinaryPrimitives.ReadUInt32LittleEndian(descriptors[(offset + 4)..]) == 2)
            {
                var descriptor = BinaryPrimitives.ReadInt32LittleEndian(descriptors[offset..]);
                if (descriptor < 0) return new(false, []);
                result.Add(descriptor);
            }
        return new(true, result.ToArray(), OpenFileCount: (uint)(descriptors.Length / DescriptorSize));
    }
}

using System.Buffers.Binary;

namespace MonCore.MacOS;

internal sealed record MacTrafficUpdate(ulong Source, uint Provider, int ProcessId, ulong UniqueId,
    Guid ExecutableUuid, ulong Started, ulong Observed, ulong Received, ulong Sent, bool Closing, bool Lost);
internal sealed record MacTrafficMessage(ulong Context, uint Type, ushort Flags, uint Error = 0,
    ulong Source = 0, MacTrafficUpdate? Update = null);

/// <summary>Private XNU nstat v1 framing. Unknown layouts fail closed, without interpreting addresses or payload.</summary>
internal static class DarwinTrafficProtocol
{
    internal static readonly uint[] Providers = [2, 4, 3, 5, 8];
    internal const int MaximumDatagram = 1_048_576;

    internal static byte[] Subscribe(uint provider)
    {
        var bytes = Header(provider, 1002, 56);
        // Suppress standalone SRC_ADDED; poll and final close return combined counts/descriptions.
        BinaryPrimitives.WriteUInt64LittleEndian(bytes.AsSpan(16), 0x300000);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(32), provider);
        return bytes;
    }

    internal static byte[] Query(ulong context)
    {
        var bytes = Header(context, 1007, 24);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(14), 3); // aggregate + continuation support
        BinaryPrimitives.WriteUInt64LittleEndian(bytes.AsSpan(16), ulong.MaxValue);
        return bytes;
    }

    private static byte[] Header(ulong context, uint type, ushort length)
    {
        var bytes = new byte[length];
        BinaryPrimitives.WriteUInt64LittleEndian(bytes, context);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(8), type);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(12), length);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(14), 1);
        return bytes;
    }

    internal static IReadOnlyList<MacTrafficMessage> Parse(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length is 0 or >= MaximumDatagram) throw new InvalidDataException("Invalid nstat datagram size.");
        var messages = new List<MacTrafficMessage>();
        while (!bytes.IsEmpty)
        {
            if (bytes.Length < 16) throw new InvalidDataException("Truncated nstat header.");
            var context = BinaryPrimitives.ReadUInt64LittleEndian(bytes);
            var type = BinaryPrimitives.ReadUInt32LittleEndian(bytes[8..]);
            var length = BinaryPrimitives.ReadUInt16LittleEndian(bytes[12..]);
            var flags = BinaryPrimitives.ReadUInt16LittleEndian(bytes[14..]);
            if (length < 16 || length > bytes.Length) throw new InvalidDataException("Invalid nstat message length.");
            var message = bytes[..length];
            switch (type)
            {
                case 0 when length == 16:
                    messages.Add(new(context, type, flags)); break;
                case 1 when length >= 24:
                    messages.Add(new(context, type, flags, BinaryPrimitives.ReadUInt32LittleEndian(message[16..]))); break;
                case 10002 when length == 24:
                    messages.Add(new(context, type, flags, Source: BinaryPrimitives.ReadUInt64LittleEndian(message[16..]))); break;
                case 10006 when length >= 152:
                {
                    var provider = BinaryPrimitives.ReadUInt32LittleEndian(message[144..]);
                    var tcp = provider is 2 or 3 or 8;
                    if (!Providers.Contains(provider) || length != 152 + (tcp ? 344 : 280))
                        throw new InvalidDataException("Unsupported nstat provider/descriptor layout.");
                    var descriptor = message[152..];
                    var source = BinaryPrimitives.ReadUInt64LittleEndian(message[16..]);
                    var pid = BinaryPrimitives.ReadUInt32LittleEndian(descriptor[(tcp ? 116 : 128)..]);
                    var update = new MacTrafficUpdate(source, provider, pid <= int.MaxValue ? (int)pid : 0,
                        BinaryPrimitives.ReadUInt64LittleEndian(descriptor),
                        new Guid(descriptor.Slice(tcp ? 260 : 200, 16)),
                        BinaryPrimitives.ReadUInt64LittleEndian(descriptor[16..]),
                        BinaryPrimitives.ReadUInt64LittleEndian(descriptor[24..]),
                        BinaryPrimitives.ReadUInt64LittleEndian(message[40..]),
                        BinaryPrimitives.ReadUInt64LittleEndian(message[56..]),
                        (flags & 4) != 0,
                        (flags & 8) != 0 || (BinaryPrimitives.ReadUInt64LittleEndian(message[24..]) & 0x80000000) != 0);
                    messages.Add(new(context, type, flags, Source: source, Update: update));
                    break;
                }
                default: throw new InvalidDataException("Unsupported nstat message layout.");
            }
            bytes = bytes[length..];
        }
        return messages;
    }
}

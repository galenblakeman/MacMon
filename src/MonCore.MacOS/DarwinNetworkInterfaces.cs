using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Text;

namespace MonCore.MacOS;

internal sealed record MacNetworkInterfaceObservation(string Id, bool Up, NetworkInterfaceType Type,
    ulong? Received, ulong? Sent, long? Speed);

internal static unsafe partial class DarwinNetworkInterfaces
{
    [StructLayout(LayoutKind.Sequential)]
    private struct NativeInterface
    {
        internal fixed byte Name[16];
        internal ulong Received, Sent, Speed;
        internal uint Type, Up;
    }
    [LibraryImport("libMacMonCollectors", EntryPoint = "macmon_network_interfaces")]
    private static partial int ReadNative(NativeInterface* output, int capacity);

    // Darwin's GIF/STF and basic ISDN codes differ from managed interface types.
    // Other unrecognized link types remain Unknown, as in the managed reader.
    private static NetworkInterfaceType NetworkType(uint native) => native switch
    {
        20 => NetworkInterfaceType.Isdn,
        55 or 57 => NetworkInterfaceType.Tunnel,
        6 or 9 or 15 or 21 or 23 or 24 or 26 or 28 or 37 or 48 or 71 or 144 => (NetworkInterfaceType)native,
        _ => NetworkInterfaceType.Unknown
    };

    internal static IReadOnlyList<MacNetworkInterfaceObservation>? Read()
    {
        if (!OperatingSystem.IsMacOS()) return null;
        try
        {
            for (var capacity = 64; capacity <= 4096; capacity *= 2)
            {
                var buffer = new NativeInterface[capacity];
                fixed (NativeInterface* pointer = buffer)
                {
                    var count = ReadNative(pointer, capacity);
                    if (count == -2) continue;
                    if (count < 0 || count > capacity) return null;
                    var result = new MacNetworkInterfaceObservation[count];
                    for (var index = 0; index < count; index++)
                    {
                        var item = pointer + index;
                        var name = new ReadOnlySpan<byte>(item->Name, 16);
                        var end = name.IndexOf((byte)0);
                        if (end <= 0) return null;
                        result[index] = new(Encoding.UTF8.GetString(name[..end]), item->Up != 0,
                            NetworkType(item->Type),
                            item->Received <= long.MaxValue ? item->Received : null,
                            item->Sent <= long.MaxValue ? item->Sent : null,
                            item->Speed is > 0 and <= long.MaxValue ? (long)item->Speed : null);
                    }
                    return result;
                }
            }
        }
        catch (Exception error) when (error is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException) { }
        return null;
    }
}

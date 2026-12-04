using System.Runtime.InteropServices;

namespace MonCore.MacOS;

internal interface IMacTrafficTransport : IDisposable
{
    ulong ContinuousTimestamp { get; }
    void Send(ReadOnlySpan<byte> bytes);
    int Receive(Span<byte> bytes, int waitMilliseconds);
}

internal sealed unsafe partial class DarwinTrafficTransport : IMacTrafficTransport
{
    private int _fd = -1;
    private readonly ulong _kernelTicksPerSecond;
    // nstat descriptors contain kernel Mach ticks. Rosetta's mach_continuous_time
    // uses a different timebase, so normalize continuous nanoseconds using the
    // kernel's own frequency rather than comparing process-local Mach units.
    public ulong ContinuousTimestamp => KernelTicks(ContinuousNanoseconds(4), _kernelTicksPerSecond);
    internal static ulong KernelTicks(ulong nanoseconds, ulong ticksPerSecond)
    {
        if (nanoseconds == 0 || ticksPerSecond == 0) throw new InvalidDataException("Native traffic clock unavailable.");
        var ticks = (UInt128)nanoseconds * ticksPerSecond / 1_000_000_000;
        return ticks <= ulong.MaxValue ? (ulong)ticks : throw new InvalidDataException("Native traffic clock overflow.");
    }
    internal DarwinTrafficTransport()
    {
        if (!OperatingSystem.IsMacOS()) throw new PlatformNotSupportedException("nstat requires macOS.");
        nuint size = sizeof(ulong);
        if (SysctlByName("hw.tbfrequency", out _kernelTicksPerSecond, ref size, IntPtr.Zero, 0) != 0 ||
            size != sizeof(ulong) || _kernelTicksPerSecond == 0) throw Failure("read kernel timebase");
        _fd = OpenNative();
        if (_fd < 0) throw Failure("open control socket");
    }

    public void Send(ReadOnlySpan<byte> bytes)
    {
        ObjectDisposedException.ThrowIf(_fd < 0, this);
        fixed (byte* pointer = bytes)
            if (SendNative(_fd, pointer, (nuint)bytes.Length, 0x80) != bytes.Length) throw Failure("send");
    }
    public int Receive(Span<byte> bytes, int waitMilliseconds)
    {
        ObjectDisposedException.ThrowIf(_fd < 0, this);
        if (waitMilliseconds > 0)
        {
            var descriptor = new PollDescriptor { Fd = _fd, Events = 1 };
            var ready = Poll(&descriptor, 1, waitMilliseconds);
            if (ready < 0) { if (Marshal.GetLastPInvokeError() == 4) return 0; throw Failure("poll"); }
            if (ready == 0) return 0;
        }
        nint length;
        fixed (byte* pointer = bytes) length = Recv(_fd, pointer, (nuint)bytes.Length, 0x80);
        if (length < 0)
        {
            if (Marshal.GetLastPInvokeError() is 35 or 4) return 0; // EAGAIN, EINTR
            throw Failure("receive");
        }
        if (length == 0 || length >= bytes.Length) throw new IOException("nstat socket closed or datagram truncated.");
        return (int)length;
    }
    private static IOException Failure(string operation) => new($"nstat {operation} failed (errno {Marshal.GetLastPInvokeError()}).");
    public void Dispose() { if (_fd < 0) return; _ = Close(_fd); _fd = -1; }
    [StructLayout(LayoutKind.Sequential)] private struct PollDescriptor { internal int Fd; internal short Events, Returned; }
    [LibraryImport("libMacMonCollectors.dylib", EntryPoint = "macmon_nstat_open", SetLastError = true)] private static partial int OpenNative();
    [LibraryImport("/usr/lib/libSystem.B.dylib", EntryPoint = "send", SetLastError = true)] private static partial nint SendNative(int fd, byte* bytes, nuint length, int flags);
    [LibraryImport("/usr/lib/libSystem.B.dylib", EntryPoint = "recv", SetLastError = true)] private static partial nint Recv(int fd, byte* bytes, nuint length, int flags);
    [LibraryImport("/usr/lib/libSystem.B.dylib", EntryPoint = "poll", SetLastError = true)] private static partial int Poll(PollDescriptor* descriptors, uint count, int timeout);
    [LibraryImport("/usr/lib/libSystem.B.dylib", EntryPoint = "close")] private static partial int Close(int fd);
    [LibraryImport("/usr/lib/libSystem.B.dylib", EntryPoint = "clock_gettime_nsec_np")] private static partial ulong ContinuousNanoseconds(int clock);
    [LibraryImport("/usr/lib/libSystem.B.dylib", EntryPoint = "sysctlbyname", StringMarshalling = StringMarshalling.Utf8, SetLastError = true)]
    private static partial int SysctlByName(string name, out ulong value, ref nuint size, IntPtr newValue, nuint newSize);
}

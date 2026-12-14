using System.Runtime.InteropServices;
using System.Text.Json;

namespace MacMon.PerformanceTests;

internal sealed record PerformanceDevice(string Id, string Name)
{ public override string ToString() => Name; }
internal sealed record PerformanceEnvironment(string Model, string PowerSource, bool LowPowerMode, int ThermalState);
internal sealed record PerformanceDiskInfo(string Name, string FileSystem, long AvailableBytes, bool Supported);

internal static class PerformanceNative
{
    internal static PerformanceEnvironment? EnvironmentInfo() => ReadJson<PerformanceEnvironment>(ReadEnvironment);
    internal static PerformanceDiskInfo? DiskInfo(string path) => ReadJson<PerformanceDiskInfo>(() => ReadDiskInfo(path));
    private static T? ReadJson<T>(Func<nint> read) where T : class
    {
        try
        {
            var pointer = read(); if (pointer == 0) return null;
            try { return JsonSerializer.Deserialize<T>(Marshal.PtrToStringUTF8(pointer) ?? "null"); }
            finally { Free(pointer); }
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or JsonException) { return null; }
    }
    internal static PerformanceDevice[] Devices()
    {
        try
        {
            var pointer = ReadDevices();
            if (pointer == 0) return [];
            try { return JsonSerializer.Deserialize<PerformanceDevice[]>(Marshal.PtrToStringUTF8(pointer) ?? "[]") ?? []; }
            finally { Free(pointer); }
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException) { return []; }
    }
    internal static ulong? AvailableMemory() { var value = ReadMemory(); return value > 0 ? value : null; }
    internal static void CheckMemory()
    {
        if (Pressure() != 1 || AvailableMemory() is not { } available || available < 2UL * 1024 * 1024 * 1024)
            throw new InsufficientMemoryException("Insufficient memory headroom or memory pressure is unavailable/elevated.");
    }
    internal static IDisposable BeginActivity() { Activity(1); return new ActivityLease(); }
    private sealed class ActivityLease : IDisposable { public void Dispose() => Activity(0); }
    [DllImport("libMacMonIntegration.dylib", EntryPoint = "macmon_perf_memory")] private static extern ulong ReadMemory();
    [DllImport("libMacMonIntegration.dylib", EntryPoint = "macmon_perf_pressure")] private static extern int Pressure();
    [DllImport("libMacMonIntegration.dylib", EntryPoint = "macmon_perf_activity")] private static extern void Activity(int enabled);
    [DllImport("libMacMonIntegration.dylib", EntryPoint = "macmon_perf_thermal")] internal static extern int Thermal();
    [DllImport("libMacMonIntegration.dylib", EntryPoint = "macmon_perf_sleep_time")] internal static extern double SleepTime();
    [DllImport("libMacMonIntegration.dylib", EntryPoint = "macmon_perf_devices")] private static extern nint ReadDevices();
    [DllImport("libMacMonIntegration.dylib", EntryPoint = "macmon_perf_environment")] private static extern nint ReadEnvironment();
    [DllImport("libMacMonIntegration.dylib", EntryPoint = "macmon_perf_disk_info")] private static extern nint ReadDiskInfo([MarshalAs(UnmanagedType.LPUTF8Str)] string path);
    [DllImport("libMacMonIntegration.dylib", EntryPoint = "macmon_perf_free")] private static extern void Free(nint pointer);
    [DllImport("libMacMonIntegration.dylib", EntryPoint = "macmon_perf_gpu_start")] internal static extern int GpuStart([MarshalAs(UnmanagedType.LPUTF8Str)] string id);
    [DllImport("libMacMonIntegration.dylib", EntryPoint = "macmon_perf_gpu_batch")] internal static extern double GpuBatch(int phase);
    [DllImport("libMacMonIntegration.dylib", EntryPoint = "macmon_perf_gpu_preview")] internal static extern int GpuPreview(int phase, [Out] byte[] rgba, int capacity);
    [DllImport("libMacMonIntegration.dylib", EntryPoint = "macmon_perf_gpu_stop")] internal static extern void GpuStop();
}

using System.Diagnostics;
using MonCore.MacOS;

namespace MacMon.PerformanceTests;

internal sealed class PerformanceStoppedException(string message) : OperationCanceledException(message);

internal static class PerformanceTemperatureGuard
{
    internal static void Check(PerformanceConfiguration config, MacSensorSnapshot snapshot, bool gpuMatches, long now)
    {
        var cpuLimit = config.Mode != "GPU" ? config.CpuTemperatureLimit : null;
        var gpuLimit = config.Mode != "CPU" ? config.GpuTemperatureLimit : null;
        if (cpuLimit is null && gpuLimit is null) return;
        var age = snapshot.ObservedAt > 0 && now >= snapshot.ObservedAt ? (now - snapshot.ObservedAt) / (double)Stopwatch.Frequency : double.PositiveInfinity;
        var cpu = snapshot.IsFresh(now) && age < 4 ? snapshot.Cpu?.Celsius : null;
        var gpu = snapshot.IsFresh(now) && age < 4 && gpuMatches ? snapshot.Gpu?.Celsius : null;
        if (cpuLimit is not null && cpu is null || gpuLimit is not null && gpu is null)
            throw new PerformanceStoppedException("A required temperature sensor is unavailable or stale.");
        if (cpu >= cpuLimit || gpu >= gpuLimit)
            throw new PerformanceStoppedException("A configured temperature limit was reached.");
    }
}

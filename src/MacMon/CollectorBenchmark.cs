using System.Diagnostics;
using MonCore.MacOS;
using MonCore.Monitoring;

namespace MacMon;

internal static class CollectorBenchmark
{
    public static int Run(bool perAppTraffic = false, bool sensors = false, bool diskTemperature = false)
    {
        using var source = new MacFrameSource { PerAppTrafficEnabled = perAppTraffic, HardwareSensorsEnabled = sensors || diskTemperature };
        var options = new SamplingOptions();
        if (diskTemperature)
        {
            source.Capture(options);
            source.PrimaryDiskId = source.DiskChoices.FirstOrDefault(d => d.Name.Contains("APPLE SSD", StringComparison.OrdinalIgnoreCase))?.Id;
            if (source.PrimaryDiskId is null) { Console.WriteLine("No internal Apple SSD for disk-temperature benchmark."); return 1; }
        }
        for (var i = 0; i < 10; i++) source.Capture(options);
        using var process = Process.GetCurrentProcess();
        var cpuBefore = process.TotalProcessorTime;
        var allocationBefore = GC.GetAllocatedBytesForCurrentThread();
        var timings = new List<double>();
        var count = 0;
        var unavailableTraffic = 0;
        for (var i = 0; i < 50; i++)
        {
            var started = Stopwatch.GetTimestamp();
            var frame = source.Capture(options);
            count = frame.Full.Processes.Count;
            if (perAppTraffic && (frame.ObservedNetwork is null || frame.ObservedNetwork.Quality.HasFlag(ProcessNetworkQuality.Unavailable)))
                unavailableTraffic++;
            timings.Add(Stopwatch.GetElapsedTime(started).TotalMilliseconds);
        }
        var allocation = (GC.GetAllocatedBytesForCurrentThread() - allocationBefore) / 50;
        process.Refresh();
        var cpu = (process.TotalProcessorTime - cpuBefore).TotalMilliseconds / 50;
        timings.Sort();
        Console.WriteLine($"{count} observed processes; capture median {timings[25]:F2} ms; CPU {cpu:F2} ms/capture; allocation {allocation:N0} bytes/capture");
        if (perAppTraffic) Console.WriteLine($"Native traffic polls unavailable: {unavailableTraffic}/50");
        return unavailableTraffic == 0 ? 0 : 1;
    }
}

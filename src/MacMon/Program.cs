using Avalonia;
using MonCore.MacOS;
using MonCore.Monitoring;

namespace MacMon;

internal static class Program
{
    private static async Task<int> ProbeSmoke()
    {
        foreach (var target in new[] { "127.0.0.1", "::1" })
        {
            var result = await MacNetworkProbeSampler.ProbeAsync(target, CancellationToken.None);
            Console.WriteLine($"Latency loopback {target}: {result.Outcome}, {result.RoundTripMilliseconds} ms");
            if (result.Outcome != NetworkProbeOutcome.Reply) return 1;
        }
        return 0;
    }
    [STAThread]
    public static int Main(string[] args)
    {
        if (args.Contains("--diagnostic-profile"))
        {
            try { DiagnosticSession.Configure(args); }
            catch (ArgumentException ex) { Console.Error.WriteLine(ex.Message); return 2; }
        }
        if (args.Contains("--runtime-smoke"))
        {
            Console.WriteLine($"Bundled runtime: {System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription}");
            return Environment.Version.Major == 10 && Environment.Version >= new Version(10, 0, 14) ? 0 : 1;
        }
        if (args.Contains("--disk-sensors-smoke")) return DiskSensorSmoke.Run().GetAwaiter().GetResult();
        if (args.Contains("--sensors-smoke")) return SensorSmoke.Run().GetAwaiter().GetResult();
        if (args.Contains("--probes-smoke")) return ProbeSmoke().GetAwaiter().GetResult();
        if (args.Contains("--connections-smoke")) return ConnectionsSmoke.Run();
        if (args.Contains("--traffic-smoke")) return TrafficSmoke.Run();
        if (args.Contains("--application-smoke")) return ApplicationSmoke();
        if (args.Contains("--process-details-smoke")) return ProcessDetailsSmoke();
        if (args.Contains("--hardware-smoke")) return HardwareSmoke().GetAwaiter().GetResult();
        if (args.Contains("--launchd-smoke")) return LaunchdSmoke().GetAwaiter().GetResult();
        if (args.Contains("--history-benchmark")) return HistoryBenchmark.Run();
        if (args.Length == 3 && args[0] == "--measure-process" && int.TryParse(args[1], out var pid) &&
            int.TryParse(args[2], out var seconds) && pid > 1 && seconds is >= 1 and <= 300)
            return HistoryBenchmark.MeasureProcess(pid, seconds);
        if (args.Contains("--collector-benchmark")) return CollectorBenchmark.Run(args.Contains("--per-app-traffic"), args.Contains("--hardware-sensors"), args.Contains("--disk-temperature"));
        if (args.Contains("--presentation-benchmark")) return PresentationBenchmark.Run();
        if (args.Contains("--smoke")) return Smoke();
        using var diagnostics = LocalDiagnostics.Start(Path.Combine(MacPaths.AppSupport, "Diagnostics"));
        return AppBuilder.Configure<App>().UsePlatformDetect().StartWithClassicDesktopLifetime(args);
    }

    private static int ProcessDetailsSmoke()
    {
        using var source = new MacFrameSource();
        var self = source.Capture(new SamplingOptions()).Full.Processes.FirstOrDefault(process => process.ProcessId == Environment.ProcessId);
        if (self is null) return 1;
        var inspector = new MacProcessInspector();
        var observed = inspector.Read(self);
        var rejectsChangedLifetime = inspector.Read(self with { CreationTicks = self.CreationTicks + 1 }) is null;
        Console.WriteLine($"Native resources: footprint={observed?.PhysicalFootprintBytes}; open files={observed?.OpenFileCount}; nice={observed?.Nice}; exact lifetime={observed?.Identity == self.Identity}; changed lifetime rejected={rejectsChangedLifetime}");
        return observed?.Identity == self.Identity && observed.PhysicalFootprintBytes is > 0 && observed.OpenFileCount is > 0 && observed.Nice is >= -20 and <= 20 && rejectsChangedLifetime ? 0 : 1;
    }

    private static int ApplicationSmoke()
    {
        using var source = new MacFrameSource();
        var self = source.Capture(new SamplingOptions()).Full.Processes.FirstOrDefault(process => process.ProcessId == Environment.ProcessId);
        if (self is null) return 1;
        var inspector = new MacApplicationInspector();
        var observed = inspector.Read(self);
        var rejectsChangedLifetime = inspector.Read(self with { CreationTicks = self.CreationTicks + 1 }) is null;
        Console.WriteLine($"Application registration: {observed?.Kind.ToString() ?? "unavailable"}; exact lifetime={observed?.Identity == self.Identity}; changed lifetime rejected={rejectsChangedLifetime}");
        return observed?.Identity == self.Identity && rejectsChangedLifetime ? 0 : 1;
    }

    private static async Task<int> HardwareSmoke()
    {
        var inventory = await new MacHardwareInventoryReader().Read();
        Console.WriteLine($"Model={inventory.Model}; processor={inventory.Processor}; cores={inventory.PhysicalCores}/{inventory.LogicalCores}; " +
            $"memory={inventory.MemoryBytes}; memory devices={inventory.Memory.Count}; GPUs={inventory.Graphics.Count}; " +
            $"disks={inventory.Disks.Count}; volumes={inventory.Volumes.Count}; adapters={inventory.Networks.Count}; " +
            $"unavailable={string.Join(", ", inventory.UnavailableSections)}");
        return inventory.PhysicalCores is > 0 && inventory.LogicalCores >= inventory.PhysicalCores &&
            inventory.MemoryBytes is > 0 && inventory.Processor is { Length: > 0 } ? 0 : 1;
    }

    private static async Task<int> LaunchdSmoke()
    {
        var started = System.Diagnostics.Stopwatch.GetTimestamp();
        var snapshot = await new MacLaunchdReader().Read();
        Console.WriteLine($"{snapshot.Context?.Display ?? "Context unavailable"}; jobs={snapshot.Jobs.Count}; " +
            $"reported running={snapshot.Jobs.Count(job => job.ReportedPid is not null)}; lifetime matched={snapshot.Jobs.Count(job => job.ObservedIdentity is not null)}; " +
            $"elapsed={System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds:F1} ms; error={snapshot.Error ?? "none"}");
        return snapshot.Available ? 0 : 1;
    }

    private static int Smoke()
    {
        if (!OperatingSystem.IsMacOS())
        {
            Console.Error.WriteLine("Native smoke requires macOS.");
            return 1;
        }

        using var source = new MacFrameSource();
        var history = new MonitorHistory();
        for (var i = 0; i < 4; i++)
        {
            var frame = source.Capture(new SamplingOptions());
            history.Add(frame.Full);
            if (i == 0) source.SecondaryDiskId = (source.DiskChoices.FirstOrDefault(d => d.Name.StartsWith("disk0 ·", StringComparison.Ordinal)) ?? source.DiskChoices.FirstOrDefault())?.Id;
            Console.WriteLine($"{frame.Full.Timestamp:O} CPU={frame.Full.TotalCpuPercent?.ToString("F1") ?? "unavailable"} " +
                              $"LogicalProcessors={frame.Full.LogicalProcessorPercents?.Count} LogicalAvailable={frame.Full.LogicalProcessorPercents?.Count(value => value is not null)} GPU={frame.Full.Resources.GpuPercent} GPUName={frame.Full.Resources.GpuName} GPUPowerWatts={source.GpuPower.Watts} ClockMHz={frame.Full.Resources.CpuClockMhz} RAM={frame.Full.Resources.TotalMemoryBytes} Used={frame.Full.Resources.UsedMemoryBytes} Pressure={source.Memory.Pressure} " +
                              $"VolumeFree={source.Volume.FreeBytes} Network={frame.Full.Resources.NetworkName} Rx={frame.Full.Resources.ReceiveBytesPerSecond} Tx={frame.Full.Resources.SendBytesPerSecond} Disk={frame.Full.Resources.DiskName} DiskActivityEstimate={frame.Full.Resources.DiskActivePercent} DiskLatencySeconds={frame.Full.Resources.DiskResponseSeconds} DiskRead={frame.Full.Resources.DiskReadBytesPerSecond} DiskWrite={frame.Full.Resources.DiskWriteBytesPerSecond} Disk2={frame.Full.Resources.SecondaryDiskName} Disk2ActivityEstimate={frame.Full.Resources.SecondaryDiskActivePercent} Disk2LatencySeconds={frame.Full.Resources.SecondaryDiskResponseSeconds} Disk2Read={frame.Full.Resources.SecondaryDiskReadBytesPerSecond} " +
                              $"Processes={frame.Full.Processes.Count} Unavailable={frame.Full.UnavailableProcesses} " +
                              $"SelfCpu={frame.Full.Processes.FirstOrDefault(p => p.ProcessId == Environment.ProcessId)?.ObservedCpuPercent} " +
                              $"Error={frame.Error}");
            if (i < 3) Thread.Sleep(1000);
        }

        var last = history.Latest!;
        return last.LogicalProcessorPercents is { Count: > 0 } && last.LogicalProcessorPercents.All(value => value is >= 0 and <= 100) && last.TotalCpuPercent is >= 0 and <= 100 && last.Resources.TotalMemoryBytes is > 0
            && last.Resources.MemoryPercent is >= 0 and <= 100 && source.Volume.FreeBytes is > 0 && last.Processes.Any(process =>
                process.ProcessId == Environment.ProcessId && process.ObservedCpuPercent is >= 0 and <= 100 &&
                process.WorkingSetBytes is > 0 && process.ThreadCount is > 0) ? 0 : 1;
    }
}

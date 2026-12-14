using System.Diagnostics;
using MonCore.MacOS;

namespace MacMon.PerformanceTests;

internal static class StressBenchmark
{
    private static double _checksum;
    internal static async Task Run(PerformanceConfiguration config, IProgress<PerformanceUpdate> progress, CancellationToken token)
    {
        CheckThermal();
        var gpu = config.Mode != "CPU";
        var cpu = config.Mode != "GPU";
        using var telemetry = new MacWorkloadTelemetry();
        await using var sensors = new MacSensorReader { Enabled = config.Sensors };
        var observed = telemetry.Read(config.Device);
        if (config.CpuTemperatureLimit is not null || config.GpuTemperatureLimit is not null)
        {
            var setup = Stopwatch.GetTimestamp();
            while (sensors.Snapshot.Status == MacSensorStatus.Starting && Stopwatch.GetElapsedTime(setup).TotalSeconds < 6)
                await Task.Delay(100, token);
            PerformanceTemperatureGuard.Check(config, sensors.Snapshot, observed.GpuTemperatureMatches, Stopwatch.GetTimestamp());
        }
        if (gpu && (config.Device is null || PerformanceNative.GpuStart(config.Device) != 0))
            throw new InvalidOperationException("The selected Metal GPU is unavailable.");
        using var work = CancellationTokenSource.CreateLinkedTokenSource(token);
        using var gate = new ManualResetEventSlim();
        long cpuIterations = 0;
        var gpuBatches = new long[3];
        var gpuSeconds = new double[3];
        var clock = new Stopwatch();
        var ramp = Math.Min(5, config.Seconds / 3d);
        var tasks = new List<Task>();
        PerformancePreview? gpuPreview = null;
        if (cpu)
            for (var i = 0; i < Environment.ProcessorCount; i++)
                tasks.Add(Task.Factory.StartNew(() =>
                {
                    var value = 0.01;
                    gate.Wait();
                    while (!work.IsCancellationRequested && clock.Elapsed.TotalSeconds < config.Seconds)
                    {
                        var measured = clock.Elapsed.TotalSeconds >= ramp;
                        for (var n = 0; n < 16384; n++) value = Math.Sin(value) * .99 + Math.Cos(value * .7);
                        if (measured && clock.Elapsed.TotalSeconds <= config.Seconds) Interlocked.Add(ref cpuIterations, 16384);
                    }
                    Interlocked.Exchange(ref _checksum, value);
                }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default));
        if (gpu) tasks.Add(Task.Factory.StartNew(() =>
        {
            var nextPreview = 0d;
            gate.Wait();
            while (!work.IsCancellationRequested && clock.Elapsed.TotalSeconds < config.Seconds)
            {
                var before = clock.Elapsed.TotalSeconds;
                var phase = GpuWorkloadPlan.PhaseAt(config.GpuWorkload, before - ramp);
                var elapsed = PerformanceNative.GpuBatch(phase);
                if (elapsed < 0) throw new IOException("Metal command failed or the GPU was removed.");
                var after = clock.Elapsed.TotalSeconds;
                if (before >= ramp && after <= config.Seconds && GpuWorkloadPlan.PhaseAt(config.GpuWorkload, after - ramp) == phase)
                { Interlocked.Increment(ref gpuBatches[phase]); Interlocked.Exchange(ref gpuSeconds[phase], gpuSeconds[phase] + elapsed); }
                if (after >= nextPreview)
                {
                    var pixels = new byte[PerformancePreview.Bytes];
                    var captured = PerformanceNative.GpuPreview(phase, pixels, pixels.Length) == 0;
                    Volatile.Write(ref gpuPreview, new(GpuWorkloadPlan.Names[phase], captured ? Convert.ToBase64String(pixels) : null));
                    nextPreview = clock.Elapsed.TotalSeconds + .25;
                }
            }
        }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default));
        var wall = DateTimeOffset.UtcNow;
        clock.Start(); gate.Set();
        var lastTelemetry = 0d;
        var peakCpu = (double?)null; var peakGpu = (double?)null;
        try
        {
            using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(250));
            while (clock.Elapsed.TotalSeconds < config.Seconds && await timer.WaitForNextTickAsync(token))
            {
                if (tasks.Any(task => task.IsFaulted)) await Task.WhenAll(tasks.Where(task => task.IsFaulted));
                CheckThermal();
                if (Math.Abs((DateTimeOffset.UtcNow - wall).TotalSeconds - clock.Elapsed.TotalSeconds) > 3)
                    throw new PerformanceStoppedException("Sleep or a clock discontinuity interrupted the test. Restart to measure again.");
                var elapsed = Math.Min(clock.Elapsed.TotalSeconds, config.Seconds);
                var snapshot = sensors.Snapshot;
                PerformanceTemperatureGuard.Check(config, snapshot, observed.GpuTemperatureMatches, Stopwatch.GetTimestamp());
                var readings = new List<PerformanceReading>();
                if (elapsed - lastTelemetry >= 1)
                {
                    observed = telemetry.Read(config.Device); lastTelemetry = elapsed;
                    if (observed.CpuPercent is { } cpuPercent) readings.Add(new("CPU utilization", cpuPercent, "%"));
                    if (observed.GpuPercent is { } gpuPercent) readings.Add(new("GPU utilization", gpuPercent, "%"));
                    if (snapshot.Cpu is { } cpuTemp)
                    { peakCpu = Math.Max(peakCpu ?? cpuTemp.Celsius, cpuTemp.Celsius); readings.Add(new("CPU temperature", cpuTemp.Celsius, "°C")); }
                    if (snapshot.Gpu is { } gpuTemp && observed.GpuTemperatureMatches)
                    { peakGpu = Math.Max(peakGpu ?? gpuTemp.Celsius, gpuTemp.Celsius); readings.Add(new("GPU temperature", gpuTemp.Celsius, "°C")); }
                }
                AddThroughput(readings, Math.Max(0, elapsed - ramp));
                progress.Report(new(elapsed < ramp ? "Warmup" : gpu ? GpuWorkloadPlan.Names[GpuWorkloadPlan.PhaseAt(config.GpuWorkload, Math.Max(0, elapsed - ramp - 1e-8))] : "Workload",
                    elapsed, readings.ToArray(), Context: "Metal workloads v1; CPU math v1", ThermalState: PerformanceNative.Thermal(),
                    Preview: gpu ? (Volatile.Read(ref gpuPreview) is { } preview ? preview with { CpuCores = observed.CpuCores } : null) : new("CPU", CpuCores: observed.CpuCores)));
            }
            token.ThrowIfCancellationRequested();
        }
        finally
        {
            await work.CancelAsync(); gate.Set();
            try { await Task.WhenAll(tasks); } finally { if (gpu) PerformanceNative.GpuStop(); }
        }
        var final = new List<PerformanceReading>();
        AddThroughput(final, config.Seconds - ramp, true);
        if (gpu)
            for (var phase = 0; phase < 3; phase++)
                if (GpuWorkloadPlan.Duration(config.GpuWorkload, phase, config.Seconds - ramp) > 0)
                    final.Add(new("GPU " + GpuWorkloadPlan.Names[phase] + " execution", gpuSeconds[phase], "s"));
        if (peakCpu is { } peakC) final.Add(new("Peak CPU temperature", peakC, "°C"));
        if (peakGpu is { } peakG) final.Add(new("Peak GPU temperature", peakG, "°C"));
        progress.Report(new("Result", config.Seconds, final.ToArray(), Context:
            $"Warmup excluded: {ramp:F2} s; measured interval: {config.Seconds - ramp:F2} s; combined mode measures contention."));

        void AddThroughput(List<PerformanceReading> readings, double seconds, bool allPhases = false)
        {
            if (seconds <= 0) return;
            if (cpu) readings.Add(new("CPU iterations", Interlocked.Read(ref cpuIterations) / seconds / 1e6, "M/s"));
            if (gpu)
                for (var phase = 0; phase < 3; phase++)
                {
                    if (!allPhases && phase != GpuWorkloadPlan.PhaseAt(config.GpuWorkload, Math.Max(0, seconds - 1e-8))) continue;
                    var phaseSeconds = GpuWorkloadPlan.Duration(config.GpuWorkload, phase, seconds);
                    if (phaseSeconds <= 0) continue;
                    readings.Add(new(GpuWorkloadPlan.Metric(phase), Interlocked.Read(ref gpuBatches[phase]) * (double)GpuWorkloadPlan.ItemsPerBatch(phase) / phaseSeconds / 1e6,
                        phase == 1 ? "M vertices/s" : "M threads/s"));
                }
        }
    }
    private static void CheckThermal()
    {
        if (PerformanceNative.Thermal() >= 2)
            throw new PerformanceStoppedException("Thermal state is Serious or Critical. Let the Mac cool before restarting.");
    }
}

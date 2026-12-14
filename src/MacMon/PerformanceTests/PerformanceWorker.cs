using System.Diagnostics;
using System.Text.Json;

namespace MacMon.PerformanceTests;

internal static class PerformanceWorker
{
    internal static async Task<int> Run()
    {
        using var stop = new CancellationTokenSource();
        _ownerCancellation = stop;
        using var input = new StreamReader(Console.OpenStandardInput());
        string? interruption = null;
        try
        {
            using var ownership = AcquireOwnership();
            if (Lock(ownership.DangerousGetHandle().ToInt32(), 6) != 0) throw new InvalidOperationException("Another MacMon performance test is running.");
            Send(new("ready", State: PerformanceRunState.Preparing));
            using var setup = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            var config = JsonSerializer.Deserialize<PerformanceConfiguration>(
                await Task.Run(() => PerformanceRunCoordinator.ReadBoundedLine(input, CancellationToken.None)).WaitAsync(setup.Token) ?? "")
                ?? throw new InvalidDataException("Missing worker configuration.");
            config.Validate();
            stop.CancelAfter(TimeSpan.FromSeconds(config.DeadlineSeconds));
            var lease = ObserveLease(input, stop);
            var start = Stopwatch.GetTimestamp();
            var progress = new InlineProgress<PerformanceUpdate>(update => Send(new("update", update)));
            using var activity = PerformanceNative.BeginActivity();
            var clockGuard = PerformanceClockGuard.Observe(stop, () => interruption = "Sleep or a clock discontinuity interrupted the test. Restart to measure again.");
            try
            {
                progress.Report(new("Environment", 0, [], Context: JsonSerializer.Serialize(PerformanceNative.EnvironmentInfo())));
                if (config.Kind == PerformanceTestKind.Disk)
                    progress.Report(new("Disk target", 0, [], Context: JsonSerializer.Serialize(PerformanceNative.DiskInfo(config.Directory!))));
                if (config.Kind == PerformanceTestKind.CpuGpu && config.Mode != "CPU")
                    progress.Report(new("GPU device", 0, [], Context: PerformanceNative.Devices().FirstOrDefault(d => d.Id == config.Device)?.Name));
                switch (config.Kind)
                {
                    case PerformanceTestKind.Memory: await Task.Run(() => RunMemory(progress, start, stop.Token), stop.Token); break;
                    case PerformanceTestKind.Disk: await Task.Run(() => DiskBenchmark.Run(config, progress, stop.Token), stop.Token); break;
                    case PerformanceTestKind.Network: await RunNetwork(config, progress, start, stop.Token); break;
                    case PerformanceTestKind.CpuGpu: await StressBenchmark.Run(config, progress, stop.Token); break;
                }
                Send(new("result", Reason: "Completed.", State: PerformanceRunState.Completed));
            }
            finally { await stop.CancelAsync(); await lease; await clockGuard; }
            return 0;
        }
        catch (PerformanceCleanupException ex)
        { Send(new("result", Reason: ex.Message, State: PerformanceRunState.Failed, CleanupPath: ex.RemainingPath)); return 1; }
        catch (PerformanceStoppedException ex)
        { Send(new("result", Reason: ex.Message, State: PerformanceRunState.Stopped)); return 0; }
        catch (OperationCanceledException)
        { Send(new("result", Reason: interruption ?? "Stopped or ownership lost.", State: PerformanceRunState.Stopped)); return 0; }
        catch (Exception ex) when (ex is IOException or ArgumentException or InvalidOperationException or JsonException or
            InsufficientMemoryException or System.Net.Http.HttpRequestException or System.Net.WebSockets.WebSocketException or
            System.Runtime.InteropServices.ExternalException or DllNotFoundException or EntryPointNotFoundException)
        { Send(new("result", Reason: ex.Message, State: PerformanceRunState.Failed)); return 1; }

    }

    [System.Runtime.InteropServices.DllImport("libc", EntryPoint = "flock")]
    private static extern int Lock(int descriptor, int operation);

    [System.Runtime.InteropServices.DllImport("libc", EntryPoint = "open", SetLastError = true)]
    private static extern int Open([System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.LPUTF8Str)] string path, int flags, int mode);

    private static Microsoft.Win32.SafeHandles.SafeFileHandle AcquireOwnership()
    {
        System.IO.Directory.CreateDirectory(MacPaths.AppSupport);
        // O_RDWR | O_CREAT | O_CLOEXEC | O_NOFOLLOW. Avoid FileStream's implicit share lock:
        // ownership is exclusively managed by flock and tied to this descriptor.
        var descriptor = Open(Path.Combine(MacPaths.AppSupport, "performance-tests.lock"), 2 | 0x200 | 0x1000000 | 0x100, 384);
        if (descriptor < 0) throw new IOException("Could not acquire performance-test ownership.");
        return new Microsoft.Win32.SafeHandles.SafeFileHandle(descriptor, ownsHandle: true);
    }

    private static async Task ObserveLease(StreamReader input, CancellationTokenSource stop)
    {
        try
        {
            while (!stop.IsCancellationRequested)
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
                timeout.CancelAfter(TimeSpan.FromSeconds(5));
                // Console pipes do not reliably honor ReadAsync cancellation on macOS.
                // Bound the wait independently; EOF still releases the single pending read.
                if (await Task.Run(() => PerformanceRunCoordinator.ReadBoundedLine(input, CancellationToken.None)).WaitAsync(timeout.Token) != "lease") break;
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or IOException) { }
        finally { await stop.CancelAsync(); }
    }

    private static void RunMemory(IProgress<PerformanceUpdate> progress, long start, CancellationToken token)
    {
        PerformanceNative.CheckMemory();
        var count = 0;
        var bandwidth = new InlineProgress<MemoryBandwidth>(value => progress.Report(new("Bandwidth",
            Stopwatch.GetElapsedTime(start).TotalSeconds, [new("Read", value.Read, "GB/s"), new("Write", value.Write, "GB/s"),
                new("Copy", value.Copy, "GB/s")], ++count)));
        var results = MemoryBenchmark.Run(bandwidth, token, () => PerformanceNative.CheckMemory());
        token.ThrowIfCancellationRequested();
        progress.Report(new("Median", Stopwatch.GetElapsedTime(start).TotalSeconds,
            [new("Read", PerformanceStatistics.Median(results.Select(p => p.Bandwidth.Read)), "GB/s"),
             new("Write", PerformanceStatistics.Median(results.Select(p => p.Bandwidth.Write)), "GB/s"),
             new("Copy", PerformanceStatistics.Median(results.Select(p => p.Bandwidth.Copy)), "GB/s"),
             new("Latency", PerformanceStatistics.Median(results.Select(p => p.Latency)), "ns")], MemoryBenchmark.PassCount,
             $"Managed single-worker; 256 MiB buffers; copy counts reads + writes; vector width: {System.Numerics.Vector<int>.Count * 32} bits."));
    }

    private static async Task RunNetwork(PerformanceConfiguration config, IProgress<PerformanceUpdate> progress,
        long start, CancellationToken token)
    {
        var updates = new InlineProgress<SpeedTestUpdate>(value => progress.Report(new(value.Completed ? "Completed " + value.Phase : value.Phase.ToString(),
            Stopwatch.GetElapsedTime(start).TotalSeconds,
            value.Mbps is { } rate ? [new(value.Phase.ToString(), rate, "Mbps")] : [], Context: value.Server)));
        var result = config.Provider == "Cloudflare"
            ? await CloudflareSpeedTestClient.RunAsync(updates, token) : await Ndt7Client.RunAsync(updates, token);
        var readings = new List<PerformanceReading>();
        if (result.DownloadMbps is { } down) readings.Add(new("Download", down, "Mbps"));
        if (result.UploadMbps is { } up) readings.Add(new("Upload", up, "Mbps"));
        if (result.LatencyMs is { } latency) readings.Add(new(config.Provider == "Cloudflare" ? "HTTP latency" : "Transport RTT", latency, "ms"));
        readings.Add(new("Transferred", result.Bytes, "bytes"));
        progress.Report(new(result.Interrupted ? "Partial result" : "Result", Stopwatch.GetElapsedTime(start).TotalSeconds,
            readings.ToArray(), Context: config.Provider));
        if (result.Interrupted) throw new IOException("Network transfer ended early; result is partial.");
    }

    private static readonly object OutputLock = new();
    // This is a private JSON pipe, never HTML. Avoid expanding base64 '+' into
    // six-character escapes so preview packets stay within the 64 KiB bound.
    private static readonly JsonSerializerOptions WireOptions = new()
    { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    private static CancellationTokenSource? _ownerCancellation;
    private static void Send(WorkerMessage message)
    {
        lock (OutputLock)
        {
            if (_ownerCancellation is { } owner) Publish(Console.Out, message, owner);
        }
    }
    internal static void Publish(TextWriter output, WorkerMessage message, CancellationTokenSource owner)
    {
        try { output.WriteLine(JsonSerializer.Serialize(message, WireOptions)); output.Flush(); }
        catch (IOException) { owner.Cancel(); } // A crashed parent cannot receive a final result.
    }
}

internal sealed class InlineProgress<T>(Action<T> report) : IProgress<T>
{ public void Report(T value) => report(value); }

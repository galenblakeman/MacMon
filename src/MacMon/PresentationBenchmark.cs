using System.Diagnostics;
using MonCore.MacOS;
using MonCore.Monitoring;

namespace MacMon;

internal static class PresentationBenchmark
{
    public static int Run()
    {
        var history = Enumerable.Range(0, 120).Select(second => new MonitorSample(
            DateTimeOffset.UnixEpoch.AddSeconds(second), 35,
            Enumerable.Range(1, 850).Select(pid => new ProcessUsage(pid, pid * 100, $"process{pid}", pid % 9, (ulong)pid * 1048576)
            {
                ImagePath = $"/Applications/app{pid / 4}", LifetimeDomain = ProcessLifetimeDomain.UnixMicroseconds,
                ThreadCount = pid % 20
            }).ToArray(), 0, MonotonicTimestamp: (second + 1) * Stopwatch.Frequency)
            { IndependentProcessReadings = true }).ToArray();
        var pins = new ProcessPins(MacFrameSource.IdentityPolicy);
        Measure("Previous individual rows (ranking + filtering)", () =>
            ProcessSearch.Filter(ProcessRanking.Rank(history, includeInactive: true,
                identityPolicy: MacFrameSource.IdentityPolicy).Processes, "").Select(process => new ProcessRow(process)).ToArray());
        Measure("Individual rows with 30s trails", () => ProcessPresentation.Rows(history, history[^1], false,
            ProcessSort.Cpu, "", pins, false));
        Measure("Grouped rows with 30s trails", () => ProcessPresentation.Rows(history, history[^1], true,
            ProcessSort.Cpu, "", pins, false));
        Measure("Individual top 20 with 30s trails", () => ProcessPresentation.Rows(history, history[^1], false,
            ProcessSort.Cpu, "", pins, false, limit: 20));
        var context = new LaunchdContext(Guid.Empty, 501, "Aqua");
        var jobs = history[^1].Processes.Take(600).Select(p => new LaunchdJob(new(context, $"example.job{p.ProcessId}"),
            p.ProcessId, 0, p.Identity)).ToArray();
        var snapshot = new LaunchdSnapshot(DateTimeOffset.UnixEpoch, context, jobs);
        var recent = history.TakeLast(31).ToArray();
        Measure("600 jobs with verified process trails", () => LaunchdPresentation.Rows(snapshot, history[^1], true, "", 0, 3, history: recent).ToArray());
        Measure("Top 20 jobs with verified process trails", () => LaunchdPresentation.Rows(snapshot, history[^1], true, "", 0, 3, 20, history: recent).ToArray());
        Measure("Jobs with no search matches", () => LaunchdPresentation.Rows(snapshot, history[^1], true, "no matching job", 0, 4, history: recent).ToArray());
        var workerHistory = recent.Select(sample => sample with { Processes = sample.Processes.Select(process =>
            process with { ParentProcessId = process.ProcessId is > 200 and <= 600 ? (process.ProcessId - 201) / 2 + 1 : 0 }).ToArray() }).ToArray();
        var workerSnapshot = snapshot with { Jobs = jobs.Take(200).ToArray() };
        Measure("200 jobs / 400 observed workers with 30s trails", () => LaunchdPresentation.Rows(workerSnapshot,
            workerHistory[^1], true, "", 0, 3, history: workerHistory, includeWorkers: true, inventoryAt: _ => workerSnapshot).ToArray());
        Measure("Top 20 jobs including observed workers / 30s trails", () => LaunchdPresentation.Rows(workerSnapshot,
            workerHistory[^1], true, "", 0, 3, 20, history: workerHistory, includeWorkers: true, inventoryAt: _ => workerSnapshot).ToArray());
        var inlineRows = LaunchdPresentation.Rows(workerSnapshot, workerHistory[^1], true, "", 0, 3, 20);
        var expandedJobs = inlineRows.Select(row => row.Job.Id).ToHashSet();
        Measure("Inline workers: 20 hosts / 40 workers with 30s trails", () => LaunchdInlineWorkers.Apply(
            inlineRows, workerSnapshot, workerHistory[^1], true, expandedJobs, workerHistory, 3));
        var connectionOwners = history[^1].Processes.Take(600).ToArray();
        var endpoints = connectionOwners.SelectMany(owner => Enumerable.Range(0, 8).Select(index => new NetworkConnection(owner.ProcessId,
            owner.CreationTicks, index % 2 == 0 ? TransportProtocol.Tcp : TransportProtocol.Udp,
            new(System.Net.IPAddress.Loopback, 10000 + index)) { LifetimeDomain = owner.LifetimeDomain })).ToArray();
        var connections = new ConnectionCapture(history[^1] with { Processes = [] },
            new(endpoints, new(true), new(true)) { LifetimeDomain = ProcessLifetimeIdentity.UnixMicroseconds }, connectionOwners, null);
        Measure("Connections, 600 owners / 4800 endpoints", () => ConnectionsPresentation.Rows(ConnectionsPresentation.All(connections, []), [], "", false, false, 0, false, 0));
        Measure("Connections top 20", () => ConnectionsPresentation.Rows(ConnectionsPresentation.All(connections, []), [], "", false, false, 0, false, 20));
        Measure("Connections unmatched search", () => ConnectionsPresentation.Rows(ConnectionsPresentation.All(connections, []), [], "no match", false, false, 0, false, 20));
        var trafficSession = Guid.NewGuid();
        var trafficHistory = recent.Select((sample, index) => connections with
        {
            Sample = sample with { Processes = [] },
            Network = new(sample.MonotonicTimestamp, Stopwatch.Frequency, ProcessNetworkQuality.Incomplete,
                connectionOwners.Select(owner => new ProcessNetworkReading(owner.ProcessId, owner.CreationTicks,
                    index * 10000, index * 2000, 10000 + owner.ProcessId, 2000 + owner.ProcessId)
                { LifetimeDomain = owner.LifetimeDomain, ImagePath = owner.ImagePath }).ToArray())
            { Owners = connectionOwners, ObservationSessionId = trafficSession }
        }).ToArray();
        var trafficEnd = trafficHistory[^1];
        Measure("Connections traffic rates and top 20 trails", () => ConnectionTrafficPresentation.Trails(
            ConnectionsPresentation.Rows(ConnectionsPresentation.All(trafficEnd, [], trafficHistory), [], "", false, false, 3, false, 20),
            trafficHistory, trafficEnd, false));
        Measure("Connections 60s bytes and top 20 trails", () => ConnectionTrafficPresentation.Trails(
            ConnectionsPresentation.Rows(ConnectionsPresentation.All(trafficEnd, [], trafficHistory, 60), [], "", false, false, 3, false, 20),
            trafficHistory, trafficEnd, false));
        MeasureGauge(120);
        MeasureGauge(600);
        return 0;
    }

    private static void MeasureGauge(int seconds)
    {
        var history = new ResourceGaugeHistory { WindowSeconds = seconds };
        var sample = new MonitorSample(DateTimeOffset.UnixEpoch, 50, [], 0)
        {
            Resources = new() { TotalMemoryBytes = 16UL << 30, UsedMemoryBytes = 8UL << 30, GpuPercent = 35,
                NetworkId = "en0", ReceiveBytesPerSecond = 1_000_000, DiskName = "disk0", DiskActivePercent = 25,
                DiskReadBytesPerSecond = 2_000_000, DiskWriteBytesPerSecond = 0 }
        };
        var tick = 0;
        GaugeReading[] Observe()
        {
            tick++;
            history.Observe(sample with { Timestamp = sample.Timestamp.AddSeconds(tick), MonotonicTimestamp = tick * Stopwatch.Frequency });
            return history.Readings;
        }
        for (var i = 0; i < seconds; i++) Observe();
        Measure($"Gauge peaks, {seconds}s window", Observe);
    }

    private static void Measure<T>(string label, Func<T[]> operation)
    {
        // Twenty fast calls can finish before tiered JIT promotes a hot method,
        // making a cheaper implementation appear slower than the baseline.
        var warmup = Stopwatch.GetTimestamp();
        var iterations = 0;
        do { operation(); iterations++; }
        while (iterations < 20 || Stopwatch.GetElapsedTime(warmup).TotalSeconds < 1);
        var times = new List<double>();
        var allocations = new List<long>();
        for (var batch = 0; batch < 7; batch++)
        {
            var before = GC.GetAllocatedBytesForCurrentThread();
            var start = Stopwatch.GetTimestamp();
            for (var i = 0; i < 20; i++) operation();
            times.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds / 20);
            allocations.Add((GC.GetAllocatedBytesForCurrentThread() - before) / 20);
        }
        times.Sort(); allocations.Sort();
        Console.WriteLine($"{label}: median {times[3]:F3} ms / refresh, {allocations[3]:N0} bytes / refresh");
    }
}

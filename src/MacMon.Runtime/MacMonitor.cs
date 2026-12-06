using System.Globalization;
using System.Runtime.CompilerServices;
using MonCore.Headless;
using MonCore.MacOS;
using MonCore.Monitoring;

namespace MacMon.Runtime;

/// <summary>Read-only Mac composition. No GUI, archive writers, or external traffic probes.</summary>
public sealed partial class MacMonitor : IAsyncDisposable
{
    private readonly Lock _configuration = new();
    private bool _created;
    private MacMonitorOptions _options = new();
    private readonly ConditionalWeakTable<CapturedFrame, MacCollectorMetadata> _metadata = new();
    public MacMonitorOptions Options => Volatile.Read(ref _options);
    public HeadlessRuntime Runtime { get; }
    public MacArchives Archives { get; }
    public MacEvidence Evidence { get; }
    private readonly Func<CancellationToken, Task<MacHardwareInventory>> _hardware;
    private readonly Func<CancellationToken, Task<LaunchdSnapshot>> _jobs;
    private readonly SemaphoreSlim _hardwareSlot = new(1, 1), _jobsSlot = new(1, 1), _samplingSlots = new(4, 4);

    public MacMonitor() : this(() => new MacFrameSource(), new MacHardwareInventoryReader().Read,
        new MacLaunchdReader().Read) { }
    public MacMonitor(MacMonitorOptions options) : this() => Configure(options);

    public MacMonitor(Func<IFrameSource> source,
        Func<CancellationToken, Task<MacHardwareInventory>> hardware,
        Func<CancellationToken, Task<LaunchdSnapshot>> jobs, TimeSpan? interval = null, MacArchives? archives = null,
        TimeSpan? idleTimeout = null, MacEvidence? evidence = null)
    {
        Runtime = new(() =>
        {
            MacMonitorOptions options;
            lock (_configuration) { _created = true; options = Options; }
            return new MacConfiguredSource(source(), options, (frame, metadata) => _metadata.Add(frame, metadata), () => Options);
        }, ProcessIdentityPolicy.ExactPaths, interval: interval, idleTimeout: idleTimeout);
        Archives = archives ?? new MacArchives();
        Evidence = evidence ?? new MacEvidence();
        _hardware = hardware; _jobs = jobs;
    }

    public void Configure(MacMonitorOptions options)
    {
        var validated = options.Validated();
        lock (_configuration)
        {
            if (_created) throw new InvalidOperationException("Monitoring configuration is fixed after sampling starts.");
            Volatile.Write(ref _options, validated);
        }
    }

    /// <summary>Explicit watch action; the serial source applies subscription changes on its next capture.</summary>
    public void SetTrafficEnabled(bool enabled)
    {
        lock (_configuration) Volatile.Write(ref _options, Options with { Traffic = enabled });
    }

    public async Task<MacResult> SnapshotAsync(string sort, string filter, int limit, CancellationToken token, bool terminal = false, bool appsOnly = false)
    {
        Validate(sort, filter, limit, terminal);
        await using var lease = await Runtime.AcquireAsync(token);
        var current = await Runtime.CurrentAsync(token);
        if (current is null || !Runtime.IsFresh(current)) return new(current, null, "unavailable");
        var querySample = appsOnly ? current.Frame.Full with { Processes = current.Frame.Full.Processes.Where(IsApplication).ToArray() } : current.Frame.Full;
        var query = HeadlessQueries.ListProcesses([querySample], ParseSort(sort), filter, limit,
            ProcessIdentityPolicy.ExactPaths);
        return new(current, new MacSnapshot(MacSystem.From(current.Frame.Full) with { Selection = Options },
            query.Processes.Select(MacProcess.From).ToArray()), Count: query.Processes.Count, Truncated: query.Truncated);
    }

    public async Task<MacResult> ProcessAsync(int pid, string? startToken, string? domain, CancellationToken token)
    {
        var expected = Identity(pid, startToken, domain);
        await using var lease = await Runtime.AcquireAsync(token);
        var current = await Runtime.CurrentAsync(token);
        if (current is null || !Runtime.IsFresh(current)) return new(current, null, "unavailable");
        var query = HeadlessQueries.GetProcessDetails(current.Frame.Full, pid, expected);
        return new(current, query.Status == LifetimeQueryStatus.Ok ? MacProcess.From(query.Process!) : null,
            Status(query.Status), query.Status == LifetimeQueryStatus.Ok ? 1 : 0);
    }

    public async Task<MacResult> ConnectionsAsync(int? pid, string? startToken, string? domain,
        int limit, bool includeEndpoints, CancellationToken token, bool terminal = false, bool appsOnly = false, string filter = "", string sort = "pid")
    {
        if (!ValidLimit(limit, terminal) || filter is null || filter.Length > 256 || sort is not ("pid" or "name") || pid is null && (startToken is not null || domain is not null))
            throw new ArgumentException("Invalid connection query.");
        var expected = pid is { } id ? Identity(id, startToken, domain) : null;
        await using var lease = await Runtime.AcquireAsync(token);
        var current = await Runtime.CurrentAsync(token);
        if (current is null || !Runtime.IsFresh(current)) return new(current, null, "unavailable");
        var frame = FilterConnections(current.Frame, filter, appsOnly, includeEndpoints, sort);
        var query = HeadlessQueries.GetConnections(frame, pid, expected, limit == 0 ? Math.Max(1, frame.Connections?.Connections.Count ?? 0) : limit);
        if (query.Status != LifetimeQueryStatus.Ok) return new(current, null, Status(query.Status));
        var entries = query.Connections.Select(entry =>
        {
            var c = entry.Connection;
            return new MacConnection(c.ProcessId, c.ProcessCreationTicks is { } ticks
                ? MacIdentity.From(new(c.ProcessId, ticks, c.LifetimeDomain)) : null,
                entry.Owner is { } owner ? MacText.Safe(owner.Name) : null, c.Protocol.ToString(), c.State?.ToString(),
                includeEndpoints ? c.LocalEndpoint.Address.ToString() : null, includeEndpoints ? c.LocalEndpoint.Port : null,
                includeEndpoints ? c.RemoteEndpoint?.Address.ToString() : null, includeEndpoints ? c.RemoteEndpoint?.Port : null);
        }).ToArray();
        var coverage = current.Frame.Connections;
        return new(current, new MacConnections(query.Available, query.PartiallyAvailable || coverage?.Incomplete == true,
            coverage?.UnavailableProcesses ?? 0, coverage?.UnavailableSockets ?? 0,
            coverage?.LimitReached ?? false, includeEndpoints, entries),
            query.Available ? "ok" : "unavailable", entries.Length, query.Truncated);
    }

    public async Task<MacResult> UsageAsync(string sort, string filter, int limit, int durationSeconds,
        CancellationToken token, bool terminal = false, bool appsOnly = false)
    {
        string[] sorts = ["cpu-time", "io", "processes", "last-active"];
        var index = Array.IndexOf(sorts, sort);
        if (index < 0 || filter is null || filter.Length > 256 || !ValidLimit(limit, terminal) || durationSeconds is < 0 or > 60)
            throw new ArgumentException("Invalid usage query.");
        await using var lease = await Runtime.AcquireAsync(token);
        var current = await Runtime.CurrentAsync(token);
        if (current is null) return new(null, null, "unavailable");
        if (durationSeconds > 0) await Task.Delay(TimeSpan.FromSeconds(durationSeconds), token);
        var usage = Runtime.ReadUsage();
        if (usage is null) return new(null, null, "unavailable");
        // MonCore's sort index 2 is GPU time, which macOS does not expose.
        if (appsOnly) usage = usage with { Apps = usage.Apps.Where(app => IsApplicationPath(app.ImagePath)).ToArray() };
        var query = HeadlessQueries.GetUsage(usage, index >= 2 ? index + 1 : index, filter, limit == 0 ? Math.Max(1, usage.Apps.Count) : limit);
        return new(usage.Frame, new MacUsage(query.SinceUtc,
            "Observed by this host while sampling; idle periods and GUI totals are excluded.",
            query.Apps.Select(app => new MacUsageEntry(MacText.Safe(app.AppName.Length > 0 ? app.AppName : app.Name),
                app.CpuTicks, app.IoBytes, app.Lifetimes, app.Running)).ToArray()),
            Count: query.Apps.Count, Truncated: query.Truncated);
    }

    public async Task<MacResult> HardwareAsync(CancellationToken token)
    {
        if (!await _hardwareSlot.WaitAsync(0, token)) return new(null, null, "busy");
        try
        {
            var h = await _hardware(token);
            // Exclude volume labels, mount paths, addresses and user-assigned adapter names.
            return new(null, new MacHardware(h.ObservedAt.ToUniversalTime(), OptionalText(h.Model),
                OptionalText(h.ModelIdentifier), OptionalText(h.OsVersion), OptionalText(h.OsBuild),
                OptionalText(h.Processor), h.PhysicalCores, h.LogicalCores, h.MemoryBytes,
                h.Graphics.Select(g => new { Model = MacText.Safe(g.Model), Vendor = MacText.Safe(g.Vendor), g.Cores }).ToArray(),
                h.Disks.Select(d => new { Name = MacText.Safe(d.Name), d.Capacity }).ToArray(),
                h.UnavailableSections.Select(MacText.Safe).ToArray())
                {
                    MemoryModules = h.Memory.Select(m => new { Slot = MacText.Safe(m.Slot), Size = MacText.Safe(m.Size), Type = MacText.Safe(m.Type), Speed = MacText.Safe(m.Speed), Manufacturer = MacText.Safe(m.Manufacturer) }).ToArray(),
                    Volumes = h.Volumes.Select(v => new { FileSystem = MacText.Safe(v.FileSystem), v.Capacity, v.Available, v.Writable }).ToArray(),
                    Networks = h.Networks.Select(n => new { Type = MacText.Safe(n.Type), Status = MacText.Safe(n.Status), n.LinkSpeed }).ToArray()
                }, Count: 1, Historical: true);
        }
        finally { _hardwareSlot.Release(); }
    }

    public async Task<MacResult> JobsAsync(string filter, int limit, CancellationToken token, bool includeAll = false, bool terminal = false)
    {
        if (terminal && limit == 0) includeAll = true;
        if (filter is null || filter.Length > 256 || !ValidLimit(limit, terminal)) throw new ArgumentException("Invalid jobs query.");
        if (!await _jobsSlot.WaitAsync(0, token)) return new(null, null, "busy");
        try
        {
            var snapshot = await _jobs(token);
            var uniqueHosts = snapshot.Jobs.Where(job => job.ReportedPid is > 0).GroupBy(job => job.ReportedPid!.Value)
                .Where(group => group.Count() == 1).Select(group => group.Key).ToHashSet();
            var entries = snapshot.Jobs.Where(job => job.Id.Context == snapshot.Context && MacText.Safe(job.Id.Label).Contains(filter, StringComparison.OrdinalIgnoreCase))
                .OrderBy(job => job.Id.Label, StringComparer.Ordinal).Take(includeAll ? int.MaxValue : limit + 1).ToArray();
            return new(null, new MacJobs(snapshot.ObservedAt.ToUniversalTime(), "Caller's bootstrap context only",
                snapshot.Context?.UserId, MacText.Safe(snapshot.Context?.Manager), snapshot.Available,
                entries.Take(includeAll ? int.MaxValue : limit).Select(job => new MacJob(MacText.Safe(job.Id.Label), job.ReportedPid,
                    job.LastExitStatus, MacText.Safe(job.Id.Label) == job.Id.Label && job.ObservedIdentity is { Domain: ProcessLifetimeDomain.UnixMicroseconds, StartToken: > 0 } identity &&
                        job.ReportedPid == identity.ProcessId && uniqueHosts.Contains(identity.ProcessId)
                        ? MacIdentity.From(identity) : null)).ToArray(),
                !includeAll && entries.Length > limit) { ContextToken = snapshot.Context is { } context
                    ? new Guid(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(
                        $"{context.ContextId:N}:{context.UserId}:{context.Manager}")).AsSpan(0, 16)) : null }, snapshot.Available ? "ok" : "unavailable",
                includeAll ? entries.Length : Math.Min(entries.Length, limit), !includeAll && entries.Length > limit, Historical: true);
        }
        finally { _jobsSlot.Release(); }
    }

    public async Task<MacResult> PerformanceAsync(int duration, int interval, int? pid,
        string? startToken, string? domain, CancellationToken token)
    {
        if (duration is < 1 or > 60 || interval is < 1 or > 10 || duration % interval != 0 ||
            pid is null && (startToken is not null || domain is not null))
            throw new ArgumentException("Invalid performance query.");
        var expected = pid is { } id ? Identity(id, startToken, domain) : null;
        if (!await _samplingSlots.WaitAsync(0, token)) return new(null, null, "busy");
        try
        {
            await using var lease = await Runtime.AcquireAsync(token);
            var current = await Runtime.CurrentAsync(token);
            if (current is null || !Runtime.IsFresh(current)) return new(current, null, "unavailable");
            ProcessUsage? process = null;
            if (pid is { } processId)
            {
                var detail = HeadlessQueries.GetProcessDetails(current.Frame.Full, processId, expected);
                if (detail.Status != LifetimeQueryStatus.Ok) return new(current, null, Status(detail.Status));
                process = detail.Process;
            }
            var observation = await HeadlessPerformanceObserver.ObserveAsync(Runtime, current, process, duration, interval, token);
            FixUnits(observation.Metrics);
            foreach (var bucket in observation.Trend) FixUnits(bucket.Metrics);
            return new(observation.Latest, new MacPerformance(observation.StartedAtUtc, observation.ActualDurationSeconds,
                process is null ? null : MacIdentity.From(process.Identity),
                observation.TargetsChanged, observation.Metrics, observation.Trend, observation.CollectionErrors),
                observation.Status, observation.Trend.Length, Historical: true);
        }
        finally { _samplingSlots.Release(); }
    }

    private static void FixUnits(Dictionary<string, MetricSummary> metrics)
    {
        if (metrics.TryGetValue("gpuPercent", out var gpu)) metrics["gpuPercent"] = gpu with { Unit = "percentOfDeviceUtilization" };
        if (metrics.TryGetValue("diskActivePercent", out var disk)) metrics["diskActivePercent"] = disk with { Unit = "percentEstimatedIoActivity" };
        if (metrics.Remove("processWorkingSetBytes", out var resident)) metrics["processResidentBytes"] = resident;
        metrics.Remove("processPrivateBytes");
        metrics.Remove("processGpuPercent");
        metrics.Remove("processHandles");
    }

    public static ProcessLifetimeIdentity? Identity(int pid, string? token, string? domain)
    {
        if (pid <= 0) throw new ArgumentException("PID must be positive.");
        if (token is null && domain is null) return null;
        if (domain != "UnixMicroseconds" || !long.TryParse(token, NumberStyles.None, CultureInfo.InvariantCulture, out var start) ||
            start <= 0 || start.ToString(CultureInfo.InvariantCulture) != token)
            throw new ArgumentException("Expected identity requires a canonical positive start token and UnixMicroseconds domain.");
        return new(pid, start, ProcessLifetimeDomain.UnixMicroseconds);
    }

    private static string Status(LifetimeQueryStatus status) => status switch
    { LifetimeQueryStatus.Ok => "ok", LifetimeQueryStatus.NotObserved => "notObserved", _ => "identityMismatch" };

    private static string? OptionalText(string? text) => text is null ? null : MacText.Safe(text);

    public static ProcessSort ParseSort(string sort) => sort switch
    { "cpu" => ProcessSort.Cpu, "memory" => ProcessSort.Memory, "io" => ProcessSort.Io, "threads" => ProcessSort.Threads,
        _ => throw new ArgumentException("Sort must be cpu, memory, io or threads.") };

    internal static bool IsApplicationPath(string path) => path.Contains(".app/Contents/MacOS/", StringComparison.Ordinal);
    internal static bool IsApplication(ProcessUsage process) => IsApplicationPath(process.ImagePath);
    private static bool ValidLimit(int limit, bool terminal) => terminal ? limit is >= 0 and <= 1000 : limit is >= 1 and <= 200;

    private static void Validate(string sort, string filter, int limit, bool terminal = false)
    {
        _ = ParseSort(sort);
        if (filter is null || filter.Length > 256 || !ValidLimit(limit, terminal)) throw new ArgumentException("Invalid process query.");
    }

    public ValueTask DisposeAsync() => Runtime.DisposeAsync();
}

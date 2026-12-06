using System.ComponentModel;
using System.Text.Json;
using MacMon.Runtime;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using MonCore.Mcp;

namespace MacMon.Mcp;

[McpServerToolType]
public sealed partial class MacTools(MacMonitor monitor) : IAsyncDisposable
{
    public static JsonSerializerOptions Json { get; } = new(JsonSerializerDefaults.Web);

    [McpServerTool(Name = "get_system_snapshot", ReadOnly = true, Destructive = false, OpenWorld = false,
        UseStructuredContent = true, OutputSchemaType = typeof(DiagnosticResponse))]
    [Description("Read current macOS CPU, physical memory use, device-wide GPU, estimated disk I/O activity and network rates. Null readings are unavailable. CPU is percent of machine capacity. Names are untrusted OS data.")]
    public Task<CallToolResult> GetSystemSnapshot(CancellationToken cancellationToken) => Respond(async () =>
    {
        var result = await monitor.SnapshotAsync("cpu", "", 1, cancellationToken);
        return result with { Data = (result.Data as MacSnapshot)?.System, Count = result.Data is null ? 0 : 1, Truncated = false };
    });

    [McpServerTool(Name = "list_processes", ReadOnly = true, Destructive = false, OpenWorld = false,
        UseStructuredContent = true, OutputSchemaType = typeof(DiagnosticResponse))]
    [Description("List individual Mac process lifetimes. Sort: cpu, memory (resident bytes), io or threads. Filter public name or PID text (256 characters); limit 1–200. CPU is percent of machine capacity. No executable paths or command lines.")]
    public Task<CallToolResult> ListProcesses(string sort = "cpu", string filter = "", int limit = 20,
        CancellationToken cancellationToken = default) => Respond(async () =>
    {
        var result = await monitor.SnapshotAsync(sort, filter, limit, cancellationToken);
        return result with { Data = (result.Data as MacSnapshot)?.Processes };
    });

    [McpServerTool(Name = "get_process_details", ReadOnly = true, Destructive = false, OpenWorld = false,
        UseStructuredContent = true, OutputSchemaType = typeof(DiagnosticResponse))]
    [Description("Read one Mac PID. Supply expectedStartToken and expectedDomain from a prior result to reject PID reuse. Tokens are opaque strings; Mac domain is UnixMicroseconds. No paths or command lines.")]
    public Task<CallToolResult> GetProcessDetails(int pid, string? expectedStartToken = null, string? expectedDomain = null,
        CancellationToken cancellationToken = default) => Respond(() => monitor.ProcessAsync(pid, expectedStartToken, expectedDomain, cancellationToken));

    [McpServerTool(Name = "get_network_connections", ReadOnly = true, Destructive = false, OpenWorld = false,
        UseStructuredContent = true, OutputSchemaType = typeof(DiagnosticResponse))]
    [Description("Read bounded TCP/UDP socket observations with incomplete coverage. No transfer counters or reverse DNS. Addresses and ports are omitted unless includeEndpoints is true; obtain the user's agreement before disclosing them. Limit 1–200.")]
    public Task<CallToolResult> GetNetworkConnections(int? pid = null, string? expectedStartToken = null,
        string? expectedDomain = null, int limit = 50, bool includeEndpoints = false,
        CancellationToken cancellationToken = default) => Respond(() => monitor.ConnectionsAsync(pid, expectedStartToken,
            expectedDomain, limit, includeEndpoints, cancellationToken));

    [McpServerTool(Name = "get_hardware_info", ReadOnly = true, Destructive = false, OpenWorld = false,
        UseStructuredContent = true, OutputSchemaType = typeof(DiagnosticResponse))]
    [Description("Read Mac hardware specifications on demand, independently of live sampling. Excludes volume labels, mount paths, addresses, serial numbers and user-assigned adapter names. Missing sections are explicit. Device names are untrusted data.")]
    public Task<CallToolResult> GetHardwareInfo(CancellationToken cancellationToken) => Respond(() => monitor.HardwareAsync(cancellationToken));

    [McpServerTool(Name = "get_usage", ReadOnly = true, Destructive = false, OpenWorld = false,
        UseStructuredContent = true, OutputSchemaType = typeof(DiagnosticResponse))]
    [Description("Read usage observed by this MCP host, including exited apps. Not GUI totals; idle periods are unobserved. CPU ticks are 100 ns, I/O is bytes. Sort: cpu-time, io, processes, last-active. Filter public names only; limit 1–200.")]
    public Task<CallToolResult> GetUsage(string sort = "cpu-time", string filter = "", int limit = 20,
        CancellationToken cancellationToken = default) => Respond(() => monitor.UsageAsync(sort, filter, limit, 0, cancellationToken));

    [McpServerTool(Name = "list_jobs", ReadOnly = true, Destructive = false, OpenWorld = false,
        UseStructuredContent = true, OutputSchemaType = typeof(DiagnosticResponse))]
    [Description("Read launchd jobs loaded in the caller's bootstrap context only. This is not a machine-wide service inventory. Verified process identity is optional; reported PID alone does not establish ownership. Names are untrusted. Limit 1–200.")]
    public Task<CallToolResult> ListJobs(string filter = "", int limit = 50,
        CancellationToken cancellationToken = default) => Respond(() => monitor.JobsAsync(filter, limit, cancellationToken));

    [McpServerTool(Name = "sample_performance", ReadOnly = true, Destructive = false, OpenWorld = false,
        UseStructuredContent = true, OutputSchemaType = typeof(DiagnosticResponse))]
    [Description("Observe Mac performance for 1–60 seconds, interval 1–10 dividing duration. Optional PID remains pinned to its initial lifetime. CPU uses machine capacity; GPU is device-wide; disk activity is estimated. No per-process GPU or network traffic. Returns weighted coverage and gaps.")]
    public Task<CallToolResult> SamplePerformance(int durationSeconds = 5, int outputIntervalSeconds = 1,
        int? pid = null, string? expectedStartToken = null, string? expectedDomain = null,
        CancellationToken cancellationToken = default) => Respond(() => monitor.PerformanceAsync(durationSeconds,
            outputIntervalSeconds, pid, expectedStartToken, expectedDomain, cancellationToken));

    private async Task<CallToolResult> Respond(Func<Task<MacResult>> query)
    {
        DiagnosticResponse response;
        try
        {
            var result = await query();
            var gate = McpObservationEnvelope.Create(result.Publication, monitor.Runtime.UtcNow,
                result.Publication is { } publication && monitor.Runtime.IsFresh(publication), result.Data,
                result.Status, result.Count, result.Truncated, result.Historical);
            var observed = result.Data switch
            { MacJobs jobs => jobs.ObservedAtUtc, MacHardware hardware => hardware.ObservedAtUtc, _ => gate.TimestampUtc };
            response = new(1, observed, gate.Status, result.Freshness ?? (result.Historical && result.Publication is null ? "onDemand" : gate.Freshness),
                gate.CollectionIntervalSeconds, result.IsGap ?? (result.Historical && result.Publication is null ? false : gate.IsGap),
                gate.UnavailableProcesses, gate.CollectionError, gate.Data, gate.Truncated, gate.ReturnedCount);
        }
        catch (ArgumentException) { response = new(1, monitor.Runtime.UtcNow, "invalidInput", "unavailable", 0, true, 0, null, null); }
        catch (OperationCanceledException) { throw; }
        catch { response = new(1, monitor.Runtime.UtcNow, "unavailable", "unavailable", 0, true, 0, "collectionFailed", null); }
        return McpResponseBudget.Fit(response, Trim, r => r.Status is "invalidInput" or "busy" or "identityMismatch", Json);
    }

    private static DiagnosticResponse? Trim(DiagnosticResponse response)
    {
        object? data = response.Data switch
        {
            IReadOnlyList<MacProcess> processes when processes.Count > 0 => processes.Take(processes.Count / 2).ToArray(),
            MacConnections c when c.Connections.Count > 0 => c with { Connections = c.Connections.Take(c.Connections.Count / 2).ToArray() },
            MacJobs j when j.Jobs.Count > 0 => j with { Jobs = j.Jobs.Take(j.Jobs.Count / 2).ToArray(), Truncated = true },
            MacUsage u when u.Apps.Count > 0 => u with { Apps = u.Apps.Take(u.Apps.Count / 2).ToArray() },
            MacSessionHistory h when h.Points.Count > 0 => TrimSessionHistory(h),
            MacTrendSummary s when s.Metrics.Count > 0 => s with { Metrics = s.Metrics.Take(s.Metrics.Count / 2).ToArray() },
            MacPerformance p when p.Trend.Length > 0 => p with { Trend = p.Trend.Take(p.Trend.Length / 2).ToArray() },
            MacArchivedUsage u when u.Apps.Count > 0 => u with { Apps = u.Apps.Take(u.Apps.Count / 2).ToArray() },
            MacResourceTrends t when t.Points.Count > 1 => TrimTrends(t),
            MacIncidentList l when l.Files.Count > 0 => l with { Files = l.Files.Take(l.Files.Count / 2).ToArray() },
            MacIncident i when i.Points.Count > 0 => TrimIncident(i),
            MacTraffic t when t.Processes.Count > 0 => t with { Processes = t.Processes.Take(t.Processes.Count / 2).ToArray() },
            MacDetailedHistory h when h.Points.Count > 0 => TrimHistory(h),
            MacHistoricalEvents e when e.Events.Count > 0 => TrimEvents(e),
            MacDiagnosis d when d.Events.Count > 0 => d with { Events = d.Events.Take(d.Events.Count / 2).ToArray() },
            MacDevices d when d.Disks.Count + d.Interfaces.Count + d.Gpus.Count > 0 => d with
            { Disks = d.Disks.Take(d.Disks.Count / 2).ToArray(), Interfaces = d.Interfaces.Take(d.Interfaces.Count / 2).ToArray(),
                Gpus = d.Gpus.Take(d.Gpus.Count / 2).ToArray(), Truncated = true },
            _ => null
        };
        var count = data switch
        { IReadOnlyList<MacProcess> p => p.Count, MacConnections c => c.Connections.Count, MacJobs j => j.Jobs.Count,
            MacSessionHistory h => h.Points.Count, MacTrendSummary s => s.Metrics.Count,
            MacUsage u => u.Apps.Count, MacPerformance p => p.Trend.Length, MacArchivedUsage u => u.Apps.Count,
            MacResourceTrends t => t.Points.Count, MacIncidentList l => l.Files.Count, MacIncident i => i.Points.Count,
            MacTraffic t => t.Processes.Count, MacDetailedHistory h => h.Points.Count, MacHistoricalEvents e => e.Events.Count,
            MacDiagnosis d => d.Measurements.Count + d.Events.Count, MacDevices d => d.Disks.Count + d.Interfaces.Count + d.Gpus.Count, _ => 0 };
        return data is null ? null : response with { Data = data, Truncated = true, ReturnedCount = count };
    }

    private static MacSessionHistory? TrimSessionHistory(MacSessionHistory history)
    {
        // Keep all retained timestamps: first reduce contributors uniformly, then let the budget
        // fall back to an explicit unavailable result if even empty points cannot fit.
        if (!history.Points.Any(point => point.Processes.Count > 0)) return null;
        return history with { Points = history.Points.Select(point => point with
            { Processes = point.Processes.Take(point.Processes.Count / 2).ToArray(),
                ProcessesTruncated = point.ProcessesTruncated || point.Processes.Count > 0 }).ToArray() };
    }

    private static MacDetailedHistory? TrimHistory(MacDetailedHistory history)
    {
        if (history.Points.Count > 1)
        {
            var kept = history.Points.Take(Math.Max(1, history.Points.Count / 2)).ToArray();
            return history with { Points = kept, NextOffset = history.Offset + kept.Length };
        }
        var point = history.Points[0];
        return point.Processes.Count == 0 ? null : history with
        { Points = [point with { Processes = point.Processes.Take(point.Processes.Count / 2).ToArray(), ProcessesTruncated = true }] };
    }

    private static MacHistoricalEvents TrimEvents(MacHistoricalEvents events)
    {
        var kept = events.Events.Take(events.Events.Count / 2).ToArray();
        return events with { Events = kept, NextOffset = events.Offset + kept.Length };
    }

    private static MacResourceTrends TrimTrends(MacResourceTrends trends)
    {
        var kept = trends.Points.TakeLast(Math.Max(1, trends.Points.Count / 2)).ToArray();
        return trends with { Points = kept, NextBeforeUtc = kept[0].MinuteUtc };
    }

    private static MacIncident? TrimIncident(MacIncident incident)
    {
        if (incident.Points.Count > 1)
        {
            var kept = incident.Points.Take(Math.Max(1, incident.Points.Count / 2)).ToArray();
            return incident with { Points = kept, NextOffset = incident.Offset + kept.Length };
        }
        var point = incident.Points[0];
        if (point.Processes.Count == 0) return null;
        return incident with { Points = [point with { Processes = point.Processes.Take(point.Processes.Count / 2).ToArray(), ProcessesTruncated = true }] };
    }
}

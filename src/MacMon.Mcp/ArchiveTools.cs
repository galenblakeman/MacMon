using System.ComponentModel;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using MonCore.Mcp;

namespace MacMon.Mcp;

public sealed partial class MacTools
{
    [McpServerTool(Name = "get_usage_history", ReadOnly = true, Destructive = false, OpenWorld = false,
        UseStructuredContent = true, OutputSchemaType = typeof(DiagnosticResponse))]
    [Description("Read saved MacMon GUI Usage for an inclusive calendar range of at most 35 days in the archive's time zone. No sampling, writer lock, migration or file modification. Missing time is unobserved, not zero. Names are untrusted; executable paths/keys are omitted. Lifetime counts are daily observations, not unique lifetimes across days.")]
    public Task<CallToolResult> GetUsageHistory(
        [Description("First inclusive date, yyyy-MM-dd")] string startDate,
        [Description("Last inclusive date, yyyy-MM-dd")] string endDate,
        string sort = "cpu-time", string filter = "", int limit = 20,
        [Description("Optional absolute saved archive path; defaults to MacMon GUI usage-history.json")] string? filePath = null,
        CancellationToken cancellationToken = default) => Respond(() => monitor.Archives.UsageAsync(startDate, endDate,
            sort, filter, limit, filePath, cancellationToken));

    [McpServerTool(Name = "get_resource_trends", ReadOnly = true, Destructive = false, OpenWorld = false,
        UseStructuredContent = true, OutputSchemaType = typeof(DiagnosticResponse))]
    [Description("Read persisted MacMon resource trends for 1–168 elapsed hours. Returns whole-window coverage and peak plus a page of UTC minutes. Nulls and continuity breaks preserve missing/mixed observations. CPU is machine capacity, GPU is device-wide, disk activity is estimated. No sampling or file modification; no network probe targets are returned.")]
    public Task<CallToolResult> GetResourceTrends(
        [Description("Cpu, MemoryBytes, MemoryPercent, PrimaryDiskActive, PrimaryDiskRead, PrimaryDiskWrite, SecondaryDiskActive, SecondaryDiskRead, SecondaryDiskWrite, Receive, Send, Gpu, CpuTemperature, GpuTemperature, PrimaryDiskTemperature, SecondaryDiskTemperature, CpuPerformanceLimited, GpuThermalLimited, PrimaryDiskLatency, SecondaryDiskLatency")] string metric,
        int hours = 24,
        [Description("Fixed end; defaults to current UTC minute end. Reuse returned untilUtc when paging.")] DateTimeOffset? endUtc = null,
        [Description("Exclusive UTC minute cursor returned as nextBeforeUtc")] DateTimeOffset? beforeUtc = null,
        [Description("Minute points, 1–240")] int limit = 120,
        string? filePath = null, CancellationToken cancellationToken = default,
        [Description("Session or Background; background reads already-recorded account history without starting collection")] MacMon.Runtime.MacArchiveSource source = MacMon.Runtime.MacArchiveSource.Session) => Respond(() => monitor.Archives.TrendsAsync(
            metric, hours, endUtc, beforeUtc, limit, filePath, cancellationToken, source));

    [McpServerTool(Name = "list_incident_bundles", ReadOnly = true, Destructive = false, OpenWorld = false,
        UseStructuredContent = true, OutputSchemaType = typeof(DiagnosticResponse))]
    [Description("List saved Mac .mmincident filenames, modification times and sizes. Reads at most 5000 directory entries, no recursion or symlink entries; scan limits are explicit. Does not open recordings or start sampling. Filenames are untrusted data. No absolute paths are returned.")]
    public Task<CallToolResult> ListIncidentBundles(
        [Description("Optional absolute folder; defaults to MacMon GUI Incidents")] string? folder = null,
        int limit = 20, CancellationToken cancellationToken = default) => Respond(() => monitor.Archives.ListIncidentsAsync(folder, limit, cancellationToken));

    [McpServerTool(Name = "read_incident_bundle", ReadOnly = true, Destructive = false, OpenWorld = false,
        UseStructuredContent = true, OutputSchemaType = typeof(DiagnosticResponse))]
    [Description("Read a page of frozen Mac resource/process observations from a saved .mmincident. No live session or actionable process targets are restored. Names are untrusted. Executable paths, event text, trigger targets, endpoints, raw traffic and disk traces are omitted; their saved presence is reported separately. Read limits: 64 MiB compressed, 256 MiB decoded.")]
    public Task<CallToolResult> ReadIncidentBundle(
        [Description("Absolute .mmincident path or filename returned by the default incident library")] string filePath,
        [Description("Zero-based observation offset, 0–3599")] int offset = 0,
        [Description("Observations per page, 1–120")] int limit = 20,
        [Description("CPU-ranked retained process rows per observation, 1–100")] int top = 10,
        CancellationToken cancellationToken = default) => Respond(() => monitor.Archives.IncidentAsync(filePath, offset, limit, top, cancellationToken));
}

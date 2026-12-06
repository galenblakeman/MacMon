using System.ComponentModel;
using MacMon.Runtime;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using MonCore.Mcp;

namespace MacMon.Mcp;

public sealed partial class MacTools
{
    [McpServerTool(Name = "get_recorder_status", ReadOnly = true, Destructive = false, OpenWorld = false,
        UseStructuredContent = true, OutputSchemaType = typeof(DiagnosticResponse))]
    [Description("Read saved MacMon trend bounds, last archive write, recent observations and CPU coverage over the previous complete hour. Recent data does not prove the GUI is running. No sampling, recording or file changes; no archive path is returned.")]
    public Task<CallToolResult> GetRecorderStatus(string? filePath = null, CancellationToken cancellationToken = default) =>
        Respond(() => monitor.Archives.RecorderStatusAsync(filePath, cancellationToken));

    [McpServerTool(Name = "get_resource_trend_summary", ReadOnly = true, Destructive = false, OpenWorld = false,
        UseStructuredContent = true, OutputSchemaType = typeof(DiagnosticResponse))]
    [Description("Summarize 1–16 distinct Mac metrics accepted by get_resource_trends from one committed archive snapshot. startUtc/endUtc must be minute-aligned and span 1–168 whole hours. Returns coverage, averages, peaks and target changes without minute pages. Thermal readings remain minute peaks, missing time is unobserved. No sampling or writes.")]
    public Task<CallToolResult> GetResourceTrendSummary(string[] metrics, DateTimeOffset startUtc, DateTimeOffset endUtc,
        string? filePath = null, CancellationToken cancellationToken = default) =>
        Respond(() => monitor.Archives.TrendSummaryAsync(metrics, startUtc, endUtc, filePath, cancellationToken));

    [McpServerTool(Name = "get_performance_history", ReadOnly = true, Destructive = false, OpenWorld = false,
        UseStructuredContent = true, OutputSchemaType = typeof(DiagnosticResponse))]
    [Description("Read this MCP session's last 120 retained frames without starting or extending sampling. seconds: 1–120; top: 1–20; sort: cpu, memory (resident bytes), io, threads. Optional lifetime filtering requires pid, expectedStartToken and expectedDomain together and bypasses top ranking. Never follows PID reuse. Idle time is unobserved; this is not GUI history. CPU is machine capacity, GPU device-wide, disk activity estimated. Paths and command lines omitted.")]
    public Task<CallToolResult> GetPerformanceHistory(int seconds = 120, DateTimeOffset? endUtc = null,
        string sort = "cpu", int top = 5, int? pid = null, string? expectedStartToken = null,
        string? expectedDomain = null, CancellationToken cancellationToken = default) => Respond(() =>
        Task.FromResult(monitor.PerformanceHistory(seconds, endUtc, sort, top, pid, expectedStartToken, expectedDomain, cancellationToken)));

    [McpServerTool(Name = "record_incident", ReadOnly = false, Destructive = false, OpenWorld = false,
        UseStructuredContent = true, OutputSchemaType = typeof(DiagnosticResponse))]
    [Description("Record current Mac resource/process observations into a new explicit absolute local .mmincident file, never overwriting. Parent folder must exist. durationSeconds: 1–300 without a threshold, or 1–3600 as a threshold deadline; holdSeconds: 1–300, no greater than duration. Supports system metrics plus ProcessCpu, ApplicationCpu/Memory/Network and JobCpu/Memory/Network with target and threshold. CPU uses percent of total machine capacity; scoped memory is summed resident MiB (shared pages can be counted twice); network is max(receive,send) in decimal Mbps across all interfaces and requires server --traffic. ProcessCpu pins one lifetime; app names must resolve to one exact executable, or supply an exact executable/.app path. Jobs follow a caller-context label with a fresh unique verified direct host only, excluding workers. Gaps, unknown readings, context or host lifetime changes reset sustained holds. Expected process identity is optional but must be supplied as a pair. Threshold capture retains 30 seconds before and up to 15 seconds after trigger. No trigger means no incident file. Saved files contain private process paths and available opt-in traffic; responses omit paths. Obtain user agreement on the output file before recording. No GUI settings or capture rules change.")]
    public Task<CallToolResult> RecordIncident(string filePath, string metric = "Cpu", int durationSeconds = 30,
        double? threshold = null, int holdSeconds = 1, CancellationToken cancellationToken = default,
        [Description("Required for scoped rules: canonical PID for ProcessCpu, exact executable/app bundle path or unambiguous public name for ApplicationCpu/Memory/Network, exact launchd label for JobCpu/Memory/Network.")] string? target = null,
        [Description("Optional opaque process start token paired with expectedDomain; ProcessCpu only.")] string? expectedStartToken = null,
        [Description("UnixMicroseconds, paired with expectedStartToken; ProcessCpu only.")] string? expectedDomain = null) => Respond(async () =>
    {
        var options = IncidentOptions(filePath, metric, durationSeconds, threshold, holdSeconds, target, expectedStartToken, expectedDomain);
        if (!await _incidentSlot.WaitAsync(0, cancellationToken)) return new(null, null, "busy", Historical: true);
        try { return PublicRecording(await monitor.RecordAsync(options, cancellationToken)); }
        finally { _incidentSlot.Release(); }
    });

    [McpServerTool(Name = "compare_incident_bundles", ReadOnly = true, Destructive = false, OpenWorld = false,
        UseStructuredContent = true, OutputSchemaType = typeof(DiagnosticResponse))]
    [Description("Compare one common Mac resource metric in two explicit absolute .mmincident files. Returns observed averages, peaks, gaps and ten-second windows around each saved selection; deltas are second minus first. Supply metric when saved metrics differ. No process identity joins across recordings, paths, process names or endpoints. GPU is device-wide and disk activity estimated. No sampling or writes.")]
    public Task<CallToolResult> CompareIncidentBundles(string firstPath, string secondPath, string? metric = null,
        CancellationToken cancellationToken = default) => Respond(() =>
        monitor.Archives.CompareIncidentsAsync(firstPath, secondPath, metric, cancellationToken));

    private readonly SemaphoreSlim _incidentSlot = new(1, 1);

    private MacRecordingOptions IncidentOptions(string filePath, string metric, int duration, double? threshold, int hold,
        string? target = null, string? expectedStartToken = null, string? expectedDomain = null)
    {
        if (filePath is null || !Path.IsPathFullyQualified(filePath) || duration < 1 || duration > (threshold.HasValue ? 3600 : 300) ||
            hold < 1 || hold > 300 || hold > duration || (!threshold.HasValue && hold != 1))
            throw new ArgumentException("Invalid incident capture request.");
        var options = new MacRecordingOptions(filePath, duration, metric, threshold, hold, 30, threshold.HasValue ? 15 : 0)
            { Target = target, ExpectedStartToken = expectedStartToken, ExpectedDomain = expectedDomain }.Validated();
        if (MacIncidentMetric.IsNetwork(options.SelectedMetric()) && !monitor.Options.Traffic)
            throw new ArgumentException("Network rules require server --traffic.");
        return options;
    }

    private static MacResult PublicRecording(MacResult result) => result.Data is MacRecordingSummary saved
        ? result with { Data = new MacRecordedIncident(Path.GetFileName(saved.OutputPath), saved.Metric, saved.Observations,
            saved.FirstUtc, saved.LastUtc, saved.SelectedUtc, saved.TriggerUtc.HasValue, saved.Limited) { Unit = MacIncidentMetric.Unit(new MacRecordingOptions(saved.OutputPath, Metric: saved.Metric).SelectedMetric()) } }
        : result;
}

public sealed record MacRecordedIncident(string FileName, string Metric, int ObservationCount,
    DateTimeOffset? StartedUtc, DateTimeOffset? EndedUtc, DateTimeOffset? SelectedUtc, bool ThresholdTriggered, bool Limited)
{
    public string Unit { get; init; } = "";
}

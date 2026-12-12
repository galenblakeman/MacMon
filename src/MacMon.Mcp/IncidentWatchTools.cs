using System.ComponentModel;
using MacMon.Runtime;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using MonCore.Mcp;

namespace MacMon.Mcp;

public sealed partial class MacTools
{
    private readonly Lock _watchGate = new();
    private CancellationTokenSource? _watchCancellation;
    private Task? _watchTask;
    private bool _disposed;
    private MacIncidentWatchState _watchState = new("idle", 0, null, null);

    [McpServerTool(Name = "start_incident_watch", ReadOnly = false, Destructive = false, OpenWorld = false,
        UseStructuredContent = true, OutputSchemaType = typeof(DiagnosticResponse))]
    [Description("Start one background Mac resource or scoped threshold watch in this MCP session. Explicit existing absolute folder; obtain user agreement before recording private process paths. Never overwrites/deletes files or changes GUI rules. maximumSeconds: 1–3600 including post-trigger capture; maxCaptures: 1–20; holdSeconds: 1–300. Supports the same system/scoped metrics and native units as record_incident. Process targets remain pinned for the entire watch, app names resolve once to an exact path, and job labels stay in the initial bootstrap context; job host restarts reset the hold. Workers are excluded. Scoped network needs server --traffic. Retains 30-second lead-in and up to 15-second follow-up, subject to gaps/budgets. Ends with the server; partial captures on stop/deadline are discarded. Status omits folder paths.")]
    public Task<CallToolResult> StartIncidentWatch(string folder, string metric, double threshold,
        int holdSeconds = 10, int maximumSeconds = 3600, int maxCaptures = 20,
        CancellationToken cancellationToken = default,
        [Description("Scoped rule target, with the same matching and units as record_incident.")] string? target = null,
        string? expectedStartToken = null, string? expectedDomain = null) => Respond(() =>
    {
        cancellationToken.ThrowIfCancellationRequested();
        McpCapturePolicy.ValidateWatchRequest(folder, maxCaptures);
        var options = IncidentOptions(Path.Combine(folder, "probe.mmincident"), metric, maximumSeconds, threshold, holdSeconds, target, expectedStartToken, expectedDomain);
        if ((File.GetAttributes(folder) & FileAttributes.ReparsePoint) != 0) throw new ArgumentException("Choose a real local folder.");
        return Task.FromResult(StartWatch(folder, options, maximumSeconds, maxCaptures));
    });

    private MacResult StartWatch(string folder, MacRecordingOptions options, int maximumSeconds, int maxCaptures)
    {
        lock (_watchGate)
        {
            if (_disposed) return new(null, null, "unavailable", Historical: true);
            if (_watchTask is { IsCompleted: false }) return new(null, _watchState, "busy", Historical: true);
            _watchCancellation?.Dispose();
            _watchCancellation = new CancellationTokenSource();
            _watchState = new("running", 0, null, monitor.Runtime.UtcNow);
            var stop = _watchCancellation.Token;
            _watchTask = Task.Run(() => WatchIncidentsAsync(folder, options, maximumSeconds, maxCaptures, stop));
            return new(null, _watchState, Historical: true);
        }
    }

    [McpServerTool(Name = "get_incident_watch_status", ReadOnly = true, Destructive = false, OpenWorld = false,
        UseStructuredContent = true, OutputSchemaType = typeof(DiagnosticResponse))]
    [Description("Read this MCP session's incident watch state, saved count and last filename without sampling or changing files. Folder paths and private targets are omitted.")]
    public Task<CallToolResult> GetIncidentWatchStatus() => Respond(() =>
    {
        lock (_watchGate) return Task.FromResult(new MacResult(null, _watchState, Historical: true));
    });

    [McpServerTool(Name = "stop_incident_watch", ReadOnly = false, Destructive = false, OpenWorld = false,
        UseStructuredContent = true, OutputSchemaType = typeof(DiagnosticResponse))]
    [Description("Stop this MCP session's incident watch and wait for it to release its collector lease. Incomplete captures are discarded; completed files are preserved.")]
    public Task<CallToolResult> StopIncidentWatch() => Respond(async () =>
    {
        Task? pending;
        lock (_watchGate) { _watchCancellation?.Cancel(); pending = _watchTask; }
        if (pending is not null) await pending;
        lock (_watchGate) return new(null, _watchState, Historical: true);
    });

    public async ValueTask DisposeAsync()
    {
        Task? pending;
        lock (_watchGate) { _disposed = true; _watchCancellation?.Cancel(); pending = _watchTask; }
        if (pending is not null) await pending;
        lock (_watchGate) { _watchCancellation?.Dispose(); _watchCancellation = null; }
    }

    private async Task WatchIncidentsAsync(string folder, MacRecordingOptions options, int maximumSeconds,
        int maxCaptures, CancellationToken stop)
    {
        try
        {
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(maximumSeconds), monitor.Runtime.Clock);
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(stop, deadline.Token);
            var started = monitor.Runtime.Now;
            options = await monitor.PinRecordingTargetAsync(options, linked.Token);
            await RecordWatchCapturesAsync(folder, options, maximumSeconds, maxCaptures, started, linked.Token);
            lock (_watchGate) _watchState = _watchState with { Status = "completed" };
        }
        catch (OperationCanceledException)
        {
            lock (_watchGate) _watchState = _watchState with { Status = stop.IsCancellationRequested ? "stopped" : "completed" };
        }
        catch
        {
            lock (_watchGate) _watchState = _watchState with { Status = "unavailable" };
        }
    }

    private async Task RecordWatchCapturesAsync(string folder, MacRecordingOptions options, int maximumSeconds,
        int maxCaptures, long started, CancellationToken stop)
    {
        for (var count = 0; count < maxCaptures; count++)
        {
            stop.ThrowIfCancellationRequested();
            var remaining = (int)Math.Floor(maximumSeconds - monitor.Runtime.Seconds(started, monitor.Runtime.Now));
            if (remaining < options.HoldSeconds) break;
            var fileName = $"MacMon-Mcp-{monitor.Runtime.UtcNow:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}.mmincident";
            var result = await monitor.RecordAsync(options with
                { OutputPath = Path.Combine(folder, fileName), DurationSeconds = remaining }, stop);
            if (result.Status == "notTriggered") break;
            if (result.Status != "ok") throw new InvalidOperationException("Recording unavailable.");
            lock (_watchGate) _watchState = _watchState with { SavedCount = _watchState.SavedCount + 1, LastFileName = fileName };
        }
    }

}

public sealed record MacIncidentWatchState(string Status, int SavedCount, string? LastFileName, DateTimeOffset? StartedUtc);

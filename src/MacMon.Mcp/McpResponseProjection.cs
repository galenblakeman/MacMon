using MacMon.Runtime;
using MonCore.Mcp;

namespace MacMon.Mcp;

internal static class McpResponseProjection
{
    internal static DiagnosticResponse Create(MacResult result, DateTimeOffset now, bool fresh)
    {
        var gate = McpObservationEnvelope.Create(result.Publication, now, fresh, result.Data,
            result.Status, result.Count, result.Truncated, result.Historical);
        return new(1, ObservedAt(result.Data, gate.TimestampUtc), gate.Status, Freshness(result, gate.Freshness),
            gate.CollectionIntervalSeconds, IsGap(result, gate.IsGap), gate.UnavailableProcesses,
            gate.CollectionError, gate.Data, gate.Truncated, gate.ReturnedCount);
    }

    private static DateTimeOffset ObservedAt(object? data, DateTimeOffset fallback) => data switch
    {
        MacJobs jobs => jobs.ObservedAtUtc,
        MacHardware hardware => hardware.ObservedAtUtc,
        _ => fallback
    };

    private static bool IsOnDemand(MacResult result) => result.Historical && result.Publication is null;
    private static string Freshness(MacResult result, string fallback) =>
        result.Freshness ?? (IsOnDemand(result) ? "onDemand" : fallback);
    private static bool IsGap(MacResult result, bool fallback) =>
        result.IsGap ?? (IsOnDemand(result) ? false : fallback);
}

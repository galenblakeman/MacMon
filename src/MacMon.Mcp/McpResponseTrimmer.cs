using MacMon.Runtime;
using MonCore.Mcp;

namespace MacMon.Mcp;

internal static class McpResponseTrimmer
{
    private sealed record Trimmed(object Data, int Count);

    internal static DiagnosticResponse? Trim(DiagnosticResponse response)
    {
        var trimmed = response.Data is IReadOnlyList<MacProcess> processes
            ? TrimRows(processes, rows => rows) : TrimKnownData(response.Data);
        return trimmed is null ? null : response with
        { Data = trimmed.Data, Truncated = true, ReturnedCount = trimmed.Count };
    }

    // Each handler returns the data and its count together so the envelope cannot
    // drift from the shape being trimmed. Null means the budget must use its fallback.
    // All remaining response models are sealed. A type-keyed handler table keeps
    // each model's trimming policy independent as new tools are added.
    private static readonly IReadOnlyDictionary<Type, Func<object, Trimmed?>> Handlers =
        new Dictionary<Type, Func<object, Trimmed?>>
        {
            [typeof(MacConnections)] = For<MacConnections>(c => TrimRows(c.Connections, rows => c with { Connections = rows })),
            [typeof(MacJobs)] = For<MacJobs>(j => TrimRows(j.Jobs, rows => j with { Jobs = rows, Truncated = true })),
            [typeof(MacUsage)] = For<MacUsage>(u => TrimRows(u.Apps, rows => u with { Apps = rows })),
            [typeof(MacSessionHistory)] = For<MacSessionHistory>(TrimSessionHistory),
            [typeof(MacPerformance)] = For<MacPerformance>(p => TrimRows(p.Trend, rows => p with { Trend = rows })),
            [typeof(MacTraffic)] = For<MacTraffic>(t => TrimRows(t.Processes, rows => t with { Processes = rows })),
            [typeof(MacDevices)] = For<MacDevices>(TrimDevices),
            [typeof(MacTrendSummary)] = For<MacTrendSummary>(s => TrimRows(s.Metrics, rows => s with { Metrics = rows })),
            [typeof(MacArchivedUsage)] = For<MacArchivedUsage>(u => TrimRows(u.Apps, rows => u with { Apps = rows })),
            [typeof(MacResourceTrends)] = For<MacResourceTrends>(TrimTrends),
            [typeof(MacIncidentList)] = For<MacIncidentList>(l => TrimRows(l.Files, rows => l with { Files = rows })),
            [typeof(MacIncident)] = For<MacIncident>(TrimIncident),
            [typeof(MacDetailedHistory)] = For<MacDetailedHistory>(TrimHistory),
            [typeof(MacHistoricalEvents)] = For<MacHistoricalEvents>(e => TrimRows(e.Events,
                rows => e with { Events = rows, NextOffset = e.Offset + rows.Length })),
            [typeof(MacDiagnosis)] = For<MacDiagnosis>(TrimDiagnosis)
        };

    private static Func<object, Trimmed?> For<T>(Func<T, Trimmed?> trim) => data => trim((T)data);

    private static Trimmed? TrimKnownData(object? data)
    {
        if (data is null) return null;
        return Handlers.TryGetValue(data.GetType(), out var trim) ? trim(data) : null;
    }

    private static Trimmed? TrimRows<T>(IReadOnlyList<T> rows, Func<T[], object> replace)
    {
        if (rows.Count == 0) return null;
        var kept = rows.Take(rows.Count / 2).ToArray();
        return new(replace(kept), kept.Length);
    }

    private static Trimmed? TrimSessionHistory(MacSessionHistory history)
    {
        // Preserve timestamps and gaps while reducing contributors uniformly.
        if (!history.Points.Any(point => point.Processes.Count > 0)) return null;
        var data = history with { Points = history.Points.Select(point => point with
        { Processes = point.Processes.Take(point.Processes.Count / 2).ToArray(),
            ProcessesTruncated = point.ProcessesTruncated || point.Processes.Count > 0 }).ToArray() };
        return new(data, data.Points.Count);
    }

    private static Trimmed? TrimHistory(MacDetailedHistory history)
    {
        if (history.Points.Count == 0) return null;
        if (history.Points.Count > 1)
        {
            var kept = history.Points.Take(history.Points.Count / 2).ToArray();
            return new(history with { Points = kept, NextOffset = history.Offset + kept.Length }, kept.Length);
        }
        var point = history.Points[0];
        if (point.Processes.Count == 0) return null;
        return new(history with { Points = [point with
        { Processes = point.Processes.Take(point.Processes.Count / 2).ToArray(), ProcessesTruncated = true }] }, 1);
    }

    private static Trimmed? TrimTrends(MacResourceTrends trends)
    {
        if (trends.Points.Count <= 1) return null;
        var kept = trends.Points.TakeLast(trends.Points.Count / 2).ToArray();
        return new(trends with { Points = kept, NextBeforeUtc = kept[0].MinuteUtc }, kept.Length);
    }

    private static Trimmed? TrimIncident(MacIncident incident)
    {
        if (incident.Points.Count == 0) return null;
        if (incident.Points.Count > 1)
        {
            var kept = incident.Points.Take(incident.Points.Count / 2).ToArray();
            return new(incident with { Points = kept, NextOffset = incident.Offset + kept.Length }, kept.Length);
        }
        var point = incident.Points[0];
        if (point.Processes.Count == 0) return null;
        return new(incident with { Points = [point with
        { Processes = point.Processes.Take(point.Processes.Count / 2).ToArray(), ProcessesTruncated = true }] }, 1);
    }

    private static Trimmed? TrimDiagnosis(MacDiagnosis diagnosis)
    {
        if (diagnosis.Events.Count == 0) return null;
        var data = diagnosis with { Events = diagnosis.Events.Take(diagnosis.Events.Count / 2).ToArray() };
        return new(data, data.Measurements.Count + data.Events.Count);
    }

    private static Trimmed? TrimDevices(MacDevices devices)
    {
        if (devices.Disks.Count + devices.Interfaces.Count + devices.Gpus.Count == 0) return null;
        var data = devices with { Disks = devices.Disks.Take(devices.Disks.Count / 2).ToArray(),
            Interfaces = devices.Interfaces.Take(devices.Interfaces.Count / 2).ToArray(),
            Gpus = devices.Gpus.Take(devices.Gpus.Count / 2).ToArray(), Truncated = true };
        return new(data, data.Disks.Count + data.Interfaces.Count + data.Gpus.Count);
    }
}

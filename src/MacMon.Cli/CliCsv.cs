using System.Collections;
using System.CommandLine;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using MacMon.Runtime;

namespace MacMon.Cli;

/// <summary>Raw-unit CSV over the same public projections as JSON, without terminal formatting or private keys.</summary>
internal static class CliCsv
{
    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };
    private sealed record Rows(Type Type, IEnumerable<object> Values, object? Context = null);
    private sealed record Column(string Name, string[] Path);

    internal static Option<string> Format()
    {
        var option = new Option<string>("--format") { DefaultValueFactory = _ => "table", Description = "table, json or csv (raw units, empty unavailable fields)" };
        option.AcceptOnlyFromAmong("table", "json", "csv");
        return option;
    }

    internal static void Write(TextWriter writer, MacResult result, DateTimeOffset observed, string freshness)
    {
        var metadata = new { SchemaVersion = 1, TimestampUtc = observed.ToUniversalTime(), result.Status, Freshness = freshness,
            CollectionIntervalSeconds = result.Publication?.Frame.Full.IntervalSeconds ?? 0,
            IsGap = result.IsGap ?? result.Publication?.Frame.Full.IsGap ?? !result.Historical,
            UnavailableProcesses = result.Publication?.Frame.Full.UnavailableProcesses ?? 0, result.Truncated,
            ReturnedCount = result.Data is null ? 0 : result.Count };
        var rows = Select(result.Data);
        WriteRows(writer, rows, metadata, default);
    }

    internal static int WriteSaved(TextWriter writer, MacSavedSamples saved, string kind, CancellationToken token)
    {
        if (kind == "resources")
            return WriteRows(writer, Set(saved.Samples.Select((sample, index) => new
            { Index = index, TimestampUtc = sample.Timestamp.ToUniversalTime(), sample.IntervalSeconds, sample.IsGap,
                sample.UnavailableProcesses, sample.CompactedProcesses, System = MacSystem.From(sample) })),
                new { SchemaVersion = 1, Source = saved.Source, Kind = kind }, token);
        return WriteRows(writer, Set(saved.Samples.SelectMany((sample, index) => sample.Processes.Count == 0
            ? [new { Index = index, TimestampUtc = sample.Timestamp.ToUniversalTime(), sample.IntervalSeconds, sample.IsGap,
                sample.UnavailableProcesses, sample.CompactedProcesses, Process = (MacProcess?)null }]
            : sample.Processes.Select(process => new { Index = index, TimestampUtc = sample.Timestamp.ToUniversalTime(),
                sample.IntervalSeconds, sample.IsGap, sample.UnavailableProcesses, sample.CompactedProcesses,
                Process = (MacProcess?)MacProcess.From(process) }))),
            new { SchemaVersion = 1, Source = saved.Source, Kind = kind }, token);
    }

    private static Rows Set<T>(IEnumerable<T> rows, object? context = null) => new(typeof(T), rows.Cast<object>(), context);
    private static Rows Select(object? data) => data switch
    {
        MacSnapshot s => Set(s.Processes, new { s.System }),
        MacGroupedSnapshot s => Set(s.Processes.Groups, new { s.System, s.Processes.Scope }),
        MacGroupedProcesses g => Set(g.Groups, new { g.Scope }),
        IReadOnlyList<MacProcess> p => Set(p),
        MacUsage u => Set(u.Apps, new { u.SinceUtc, u.Scope }),
        MacJobs j => Set(j.Jobs, new { j.ObservedAtUtc, j.Scope, j.UserId, j.Manager, j.Available, j.Truncated }),
        MacConnections c => Set(c.Connections, new { c.Available, c.Incomplete, c.UnavailableProcesses,
            c.UnavailableSockets, c.ScanLimitReached, c.EndpointsIncluded }),
        MacTraffic t => Set(t.Processes, new { t.SessionId, t.Fresh, t.AgeSeconds, t.Quality, t.IncompleteReasons, t.Scope }),
        MacArchivedUsage u => Set(u.Apps, new { u.TimeZone, u.StartDate, u.EndDate, u.SinceUtc, u.UntilUtc,
            u.ObservedSeconds, u.Coverage, u.MachineBusyTicks, u.NotAttributedTicks }),
        MacResourceTrends t => Set(t.Points, new { t.Metric, t.Unit, t.Aggregation, t.SinceUtc, t.UntilUtc,
            t.Coverage, t.ObservedSeconds, t.WeightedAverage, t.TargetsChanged, t.NextBeforeUtc }),
        MacIncidentList l => Set(l.Files, new { l.ScanLimited, l.OmittedNames }),
        MacIncident i => Set(i.Points, new { i.Version, i.Metric, i.TotalObservations, i.Offset, i.NextOffset,
            i.SavedEventCount, i.EventsLimited, i.EventCoverage, i.OmittedData }),
        MacDetailedHistory h => Set(h.Points, new { h.RequestedStartUtc, h.RequestedEndUtc, h.RetainedStartUtc,
            h.RetainedEndUtc, h.MatchingObservations, h.Offset, h.NextOffset, h.InvestigationStatus, h.OmittedData }),
        MacHistoricalEvents e => Set(e.Events, new { e.SinceUtc, e.UntilUtc, e.Coverage, e.SourceLimited,
            e.Counts, e.MatchingEvents, e.Offset, e.NextOffset, e.OmittedData }),
        // Single-object results keep nested lists/dictionaries in quoted JSON cells, without losing their structure.
        null => Set(Array.Empty<object>()),
        _ => new(data.GetType(), [data])
    };

    private static int WriteRows(TextWriter writer, Rows rows, object metadata, CancellationToken token)
    {
        var common = Columns(metadata.GetType(), "query_");
        var context = rows.Context is null ? [] : Columns(rows.Context.GetType(), "context_");
        var columns = Columns(rows.Type, "");
        Row(writer, common.Concat(context).Concat(columns).Select(column => column.Name).Append("row_present"));
        var commonJson = JsonSerializer.SerializeToElement(metadata, Json);
        var contextJson = JsonSerializer.SerializeToElement(rows.Context, Json);
        var prefix = common.Select(column => Value(commonJson, column)).Concat(context.Select(column => Value(contextJson, column))).ToArray();
        var count = 0;
        foreach (var row in rows.Values)
        {
            token.ThrowIfCancellationRequested();
            var value = JsonSerializer.SerializeToElement(row, rows.Type, Json);
            Row(writer, prefix.Concat(columns.Select(column => Value(value, column))).Append("true"));
            count++;
        }
        if (count == 0) Row(writer, prefix.Concat(columns.Select(_ => "")).Append("false"));
        return count;
    }

    private static List<Column> Columns(Type type, string prefix, string[]? path = null)
    {
        path ??= [];
        type = Nullable.GetUnderlyingType(type) ?? type;
        var result = new List<Column>();
        foreach (var property in type.GetProperties(BindingFlags.Instance | BindingFlags.Public))
        {
            if (!property.CanRead || property.GetIndexParameters().Length > 0 || property.GetCustomAttribute<JsonIgnoreAttribute>() is { Condition: JsonIgnoreCondition.Always }) continue;
            var name = property.GetCustomAttribute<JsonPropertyNameAttribute>()?.Name ?? JsonNamingPolicy.SnakeCaseLower.ConvertName(property.Name);
            var next = path.Append(name).ToArray(); var child = Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType;
            if (path.Length < 6 && child != typeof(object) && !Scalar(child) && !typeof(IEnumerable).IsAssignableFrom(child))
                result.AddRange(Columns(child, prefix, next));
            else result.Add(new(prefix + string.Join('_', next), next));
        }
        return result;
    }

    private static bool Scalar(Type type) => type.IsPrimitive || type.IsEnum || type == typeof(string) || type == typeof(decimal) ||
        type == typeof(DateTimeOffset) || type == typeof(DateTime) || type == typeof(DateOnly) || type == typeof(Guid) || type == typeof(TimeSpan);

    private static string Value(JsonElement json, Column column)
    {
        foreach (var part in column.Path)
            if (json.ValueKind != JsonValueKind.Object || !json.TryGetProperty(part, out json)) return "";
        return json.ValueKind switch
        {
            JsonValueKind.Null or JsonValueKind.Undefined => "",
            JsonValueKind.String => Text(json.GetString()!),
            _ => json.GetRawText()
        };
    }

    private static string Text(string text)
    {
        // CSV quoting alone does not stop spreadsheet formula evaluation. Preserve the full public value, excluding controls.
        text = string.Concat(text.Where(c => !char.IsControl(c) && char.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.Format));
        return text.TrimStart().FirstOrDefault() is '=' or '+' or '-' or '@' ? "'" + text : text;
    }

    private static void Row(TextWriter writer, IEnumerable<string> values) =>
        writer.WriteLine(string.Join(',', values.Select(value => "\"" + value.Replace("\"", "\"\"") + "\"")));
}

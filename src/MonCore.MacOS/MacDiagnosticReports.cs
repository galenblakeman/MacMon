using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using MonCore.Monitoring;

namespace MonCore.MacOS;

/// <summary>Native diagnostic identity carried in the existing bounded incident event message.</summary>
public sealed record MacCrashSummary(string App, string Version, string Reason, string Kind, string Id)
{
    public int Schema { get; init; } = 1;
}

public static class MacDiagnosticReports
{
    public const string Provider = "macOS DiagnosticReports";
    private static readonly JsonSerializerOptions Json = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    public static string Clean(string? value, int limit) => new((value ?? "").Where(c => !char.IsControl(c)).Take(limit).ToArray());
    public static bool TryTime(string? text, out DateTimeOffset time) => DateTimeOffset.TryParse(text,
        CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out time);
    private static string Text(JsonElement root, string key) => root.ValueKind == JsonValueKind.Object && root.TryGetProperty(key, out var value)
        ? value.ValueKind == JsonValueKind.String ? value.GetString() ?? "" : value.ToString() : "";
    private static JsonElement Object(JsonElement root, string key) => root.ValueKind == JsonValueKind.Object && root.TryGetProperty(key, out var value) ? value : default;

    public static IncidentEvent? Parse(string content, string extension)
    {
        if (content.Length > 4 * 1024 * 1024) return null;
        content = content.TrimStart('\ufeff');
        if (extension.Equals(".ips", StringComparison.OrdinalIgnoreCase)) return ParseIps(content);
        return ParseText(content, extension);
    }

    private static IncidentEvent? ParseText(string content, string extension)
    {
        if (!new[] { ".crash", ".hang", ".spin" }.Contains(extension, StringComparer.OrdinalIgnoreCase)) return null;
        var fields = content.Split('\n').Take(300).Select(line => line.TrimEnd('\r')).Where(line => line.IndexOf(':') is > 0 and < 40)
            .GroupBy(line => line[..line.IndexOf(':')].Trim(), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.First()[(group.First().IndexOf(':') + 1)..].Trim(), StringComparer.OrdinalIgnoreCase);
        if (!TryTime(fields.GetValueOrDefault("Date/Time"), out var stamp)) return null;
        var app = fields.GetValueOrDefault("Process") ?? fields.GetValueOrDefault("Command") ?? "";
        if (app.LastIndexOf(" [", StringComparison.Ordinal) is var pid && pid >= 0) app = app[..pid];
        var hang = extension.Equals(".hang", StringComparison.OrdinalIgnoreCase) || fields.GetValueOrDefault("Event")?.Equals("hang", StringComparison.OrdinalIgnoreCase) == true;
        if (extension.Equals(".spin", StringComparison.OrdinalIgnoreCase) && !hang) return null;
        return Event(stamp, app, fields.GetValueOrDefault("Version") ?? "", TextReason(fields, hang),
            hang ? "Hang" : "Crash", fields.GetValueOrDefault("Incident Identifier") ?? "");
    }

    private static IncidentEvent? Event(DateTimeOffset time, string app, string version, string reason, string kind, string id)
    {
        app = Clean(app, 64); if (string.IsNullOrWhiteSpace(app)) return null;
        var summary = new MacCrashSummary(app, Clean(version, 24), Clean(reason, 80), kind,
            Guid.TryParse(id, out var guid) ? guid.ToString("D") : "");
        var message = JsonSerializer.Serialize(summary, Json);
        // The shared incident format caps messages at 300 characters, including JSON quoting.
        while (message.Length > 300 && summary.Reason.Length > 0)
        { summary = summary with { Reason = summary.Reason[..^1] }; message = JsonSerializer.Serialize(summary, Json); }
        if (message.Length > 300) return null;
        return new(time, Provider, kind == "Crash" ? 309 : kind == "Hang" ? 1 : 0,
            kind == "Diagnostic" ? IncidentEventLevel.Information : IncidentEventLevel.Error, message);
    }

    public static MacCrashSummary? Summary(IncidentEvent item)
    {
        if (item.Provider != Provider || item.Message.Length > 300) return null;
        try
        {
            var value = JsonSerializer.Deserialize<MacCrashSummary>(item.Message);
            return ValidSummary(value) ? value : null;
        }
        catch (JsonException) { return null; }
    }

    private static bool ValidSummary(MacCrashSummary? value)
    {
        return value is { Schema: 1, App.Length: > 0 and <= 64, Version.Length: <= 24, Reason.Length: <= 80, Id.Length: <= 36 } &&
            value.Kind is "Crash" or "Hang" or "Diagnostic";
    }

    private static IncidentEvent? ParseIps(string content)
    {
        var newline = content.IndexOf('\n');
        if (newline < 0) return null;
        using var header = JsonDocument.Parse(content[..newline]);
        if (Text(header.RootElement, "bug_type") != "309") return null; // Stackshots (288) do not establish a crash or hang.
        using var report = JsonDocument.Parse(content[(newline + 1)..]); var root = report.RootElement;
        if (!TryTime(Text(root, "captureTime"), out var time)) return null;
        var exception = Object(root, "exception"); var termination = Object(root, "termination");
        var reason = string.Join(" · ", new[] { Text(exception, "type"), Text(exception, "signal"), Text(termination, "namespace"), Text(termination, "code") }.Where(v => v.Length > 0));
        var kind = Text(root, "isNonFatal").Equals("true", StringComparison.OrdinalIgnoreCase) ||
                   Text(root, "isSimulated").Equals("true", StringComparison.OrdinalIgnoreCase) ? "Diagnostic" : "Crash";
        return Event(time, Text(root, "procName"), Text(Object(root, "bundleInfo"), "CFBundleShortVersionString"), reason, kind,
            Text(root, "incident"));
    }

    private static string TextReason(Dictionary<string, string> fields, bool hang) => hang ? "Not responding" :
        fields.GetValueOrDefault("Exception Type") ?? fields.GetValueOrDefault("Termination Reason") ?? "Unknown exception";
}

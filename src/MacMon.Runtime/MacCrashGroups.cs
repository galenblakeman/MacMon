using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using MonCore.MacOS;

namespace MacMon.Runtime;

public sealed record MacCrashGroup(string Application, string Kind, string Signature, string Category, IReadOnlyList<string> Versions,
    int Count, DateTimeOffset FirstUtc, DateTimeOffset LastUtc);
public sealed record MacCrashReport(DateTimeOffset SinceUtc, DateTimeOffset UntilUtc, bool Limited, IReadOnlyList<MacEvidenceCoverage> Coverage, IReadOnlyList<MacCrashGroup> Groups);

public sealed partial class MacEvidence
{
    public async Task<MacResult> CrashesAsync(int days, string filter, CancellationToken token)
    {
        if (days is < 1 or > 30 || filter is null || filter.Length > 256) throw new ArgumentException("Use 1–30 days and a public application filter.");
        if (!await _slot.WaitAsync(0, token)) return new(null, null, "busy", Historical: true);
        try
        {
            var end = DateTimeOffset.UtcNow; var start = end.AddDays(-days);
            var result = await _read(start, end, token); token.ThrowIfCancellationRequested();
            var rows = result.Events.Where(e => e.Timestamp >= start && e.Timestamp < end)
                .Select(e => (Event: e, Summary: MacDiagnosticReports.Summary(e))).Where(row => row.Summary is { Kind: "Crash" or "Hang" }).ToArray();
            var groups = rows.GroupBy(row => (App: MacText.Safe(Path.GetFileName(row.Summary!.App)), row.Summary!.Kind, row.Summary!.Reason))
                .Where(group => group.Key.App.Contains(filter, StringComparison.OrdinalIgnoreCase))
                .Select(group => new MacCrashGroup(group.Key.App, group.Key.Kind,
                    Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{group.Key.App}\0{group.Key.Kind}\0{group.Key.Reason}")))[..24],
                    Regex.Match(group.Key.Reason, @"EXC_[A-Z0-9_]+|SIG[A-Z0-9]+|Not responding|Unknown exception").Value,
                    group.Select(row => MacText.Safe(row.Summary!.Version)).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray(), group.Count(),
                    group.Min(row => row.Event.Timestamp).ToUniversalTime(), group.Max(row => row.Event.Timestamp).ToUniversalTime()))
                .OrderByDescending(group => group.Count).ThenByDescending(group => group.LastUtc).ToArray();
            var coverage = result.Coverage.Select(c => new MacEvidenceCoverage(c.Log, c.Status.ToString())).ToArray();
            var available = coverage.Any(c => c.Status == "Complete");
            return new(null, new MacCrashReport(start, end, result.LimitReached, coverage, groups), available || groups.Length > 0 ? "ok" : "unavailable", groups.Length,
                result.LimitReached, Historical: true, Freshness: "historical", IsGap: !available);
        }
        finally { _slot.Release(); }
    }
}

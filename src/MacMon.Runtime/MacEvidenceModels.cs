namespace MacMon.Runtime;

public sealed record MacHistoryPoint(int Index, DateTimeOffset TimestampUtc, double IntervalSeconds, bool IsGap,
    int UnavailableProcesses, int CompactedProcesses, MacSystem System, IReadOnlyList<MacProcess> Processes,
    int RetainedProcessCount, bool ProcessesTruncated)
{
    public bool ResourceOnly { get; init; }
}
public sealed record MacDetailedHistory(DateTimeOffset RequestedStartUtc, DateTimeOffset RequestedEndUtc,
    DateTimeOffset? RetainedStartUtc, DateTimeOffset? RetainedEndUtc, int MatchingObservations, int Offset,
    int? NextOffset, string InvestigationStatus, string OmittedData, IReadOnlyList<MacHistoryPoint> Points);
public sealed record MacEvidenceCoverage(string Source, string Status);
public sealed record MacHistoricalEvent(DateTimeOffset TimestampUtc, string Source, string Kind, string Level,
    string? Application, string? Version);
public sealed record MacEventCounts(int Crashes, int Hangs, int Diagnostics, int Faults, int Errors);
public sealed record MacHistoricalEvents(DateTimeOffset SinceUtc, DateTimeOffset UntilUtc,
    IReadOnlyList<MacEvidenceCoverage> Coverage, bool SourceLimited, MacEventCounts Counts, int MatchingEvents, int Offset, int? NextOffset,
    string OmittedData, IReadOnlyList<MacHistoricalEvent> Events);
public sealed record MacDiagnosisMeasurement(string Metric, string Unit, double? Average, double? Peak,
    double ObservedSeconds, double Coverage);
public sealed record MacDiagnosisFinding(string Code, string Summary, string NextCheck);
public sealed record MacDiagnosis(string Symptom, string Verdict, string Source, DateTimeOffset SinceUtc,
    DateTimeOffset UntilUtc, int Observations, int GapObservations, int UnavailableProcesses,
    IReadOnlyList<MacEvidenceCoverage> Coverage, IReadOnlyList<MacDiagnosisMeasurement> Measurements,
    MacEventCounts EventCounts, IReadOnlyList<MacHistoricalEvent> Events, IReadOnlyList<MacProcess> Processes,
    IReadOnlyList<MacDiagnosisFinding> Findings, string Limitations);

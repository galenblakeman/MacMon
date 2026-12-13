namespace MacMon.Runtime;

public sealed record MacArchivedApp(string Name, long CpuTicks, double IoBytes, int DailyLifetimeObservations,
    DateTimeOffset? LastActiveUtc);
public sealed record MacArchivedUsage(string TimeZone, DateOnly StartDate, DateOnly EndDate,
    DateTimeOffset SinceUtc, DateTimeOffset UntilUtc, DateOnly? RetainedStartDate, DateOnly? RetainedEndDate,
    double ObservedSeconds, double Coverage, double MachineBusyTicks, double NotAttributedTicks,
    IReadOnlyList<MacArchivedApp> Apps);

public sealed record MacTrendPoint(DateTimeOffset MinuteUtc, double? Average, double? Minimum, double? Peak,
    double ObservedSeconds, DateTimeOffset? PeakUtc, string DeviceLabel, string Continuity);
[System.Text.Json.Serialization.JsonConverter(typeof(System.Text.Json.Serialization.JsonStringEnumConverter<MacArchiveSource>))]
public enum MacArchiveSource { Session, Background }

public sealed record MacResourceTrends(string Metric, string Unit, string Aggregation,
    DateTimeOffset SinceUtc, DateTimeOffset UntilUtc, DateTimeOffset? RetainedFirstMinuteUtc,
    DateTimeOffset? RetainedLastMinuteUtc, double ObservedSeconds, double Coverage, double? WeightedAverage,
    bool TargetsChanged, MacTrendPoint? Peak, DateTimeOffset? NextBeforeUtc, IReadOnlyList<MacTrendPoint> Points)
{
    public MacArchiveSource Source { get; init; }
    public string Scope { get; init; } = "MacMon session history";
}

public sealed record MacIncidentFile(string FileName, DateTimeOffset ModifiedAtUtc, long Bytes);
public sealed record MacIncidentList(IReadOnlyList<MacIncidentFile> Files, bool ScanLimited, int OmittedNames);
public sealed record MacIncidentPoint(int Index, DateTimeOffset TimestampUtc, double IntervalSeconds, bool IsGap,
    int UnavailableProcesses, MacSystem System, IReadOnlyList<MacProcess> Processes, int RetainedProcessCount,
    bool ProcessesTruncated, bool SavedTrafficAvailable)
{
    public bool ResourceOnly { get; init; }
}
public sealed record MacSavedEventCoverage(string StoredSlot, string Status);
public sealed record MacIncident(int Version, string Metric, int SavedSelectedIndex, int TotalObservations,
    DateTimeOffset? RetainedStartUtc, DateTimeOffset? RetainedEndUtc, int Offset, int? NextOffset,
    bool SavedTriggerAvailable, bool SavedEventsAvailable, bool SavedDiskTraceAvailable,
    int SavedEventCount, bool EventsLimited, IReadOnlyList<MacSavedEventCoverage> EventCoverage,
    string OmittedData, IReadOnlyList<MacIncidentPoint> Points);

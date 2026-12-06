using MonCore.Monitoring;

namespace MacMon.Runtime;

public sealed record MacRecordingOptions(string OutputPath, int DurationSeconds = 30, string Metric = "Cpu",
    double? Threshold = null, int HoldSeconds = 3, int BeforeSeconds = 30, int AfterSeconds = 30,
    bool IncludeEvents = false, bool Overwrite = false)
{
    public string? Target { get; init; }
    public bool IncludeEndpoints { get; init; }
    public string? ExpectedStartToken { get; init; }
    public string? ExpectedDomain { get; init; }
    public Guid? ExpectedJobContext { get; init; }
    public CaptureMetric SelectedMetric()
    {
        if (string.IsNullOrEmpty(Metric)) throw new ArgumentException("Select a Mac capture metric.");
        if (Metric.Equals("ProcessCpu", StringComparison.OrdinalIgnoreCase) || Metric == "Process") return CaptureMetric.Process;
        if (Metric.Equals("ApplicationCpu", StringComparison.OrdinalIgnoreCase)) return CaptureMetric.ApplicationCpu;
        if (Metric.Equals("JobCpu", StringComparison.OrdinalIgnoreCase) || Metric == "ServiceCpu") return CaptureMetric.ServiceCpu;
        if (Metric.Equals("ApplicationMemory", StringComparison.OrdinalIgnoreCase)) return CaptureMetric.ApplicationMemory;
        if (Metric.Equals("ApplicationNetwork", StringComparison.OrdinalIgnoreCase)) return CaptureMetric.ApplicationNetwork;
        if (Metric.Equals("JobMemory", StringComparison.OrdinalIgnoreCase) || Metric == "ServiceMemory") return CaptureMetric.ServiceMemory;
        if (Metric.Equals("JobNetwork", StringComparison.OrdinalIgnoreCase) || Metric == "ServiceNetwork") return CaptureMetric.ServiceNetwork;
        string[] supported = ["Cpu", "Memory", "PrimaryDisk", "SecondaryDisk", "Network", "Gpu", "CpuTemperature",
            "GpuTemperature", "PrimaryDiskTemperature", "SecondaryDiskTemperature", "CpuPerformanceLimited",
            "GpuThermalLimited", "PrimaryDiskLatency", "SecondaryDiskLatency"];
        if (!supported.Contains(Metric, StringComparer.OrdinalIgnoreCase) || !Enum.TryParse<CaptureMetric>(Metric, true, out var selected))
            throw new ArgumentException("Select a supported Mac resource metric.");
        return selected;
    }

    public MacRecordingOptions Validated()
    {
        var metric = SelectedMetric();
        if (DurationSeconds is < 1 or > 3600 || HoldSeconds is < 1 or > 300 || BeforeSeconds is < 0 or > 120 || AfterSeconds is < 0 or > 120)
            throw new ArgumentException("Invalid recording duration or pre/post window.");
        if (MacIncidentMetric.IsTargeted(metric))
        {
            if (string.IsNullOrWhiteSpace(Target) || Target.Length > 512 || MacText.Safe(Target) != Target || Threshold is null ||
                metric == CaptureMetric.Process && (!int.TryParse(Target, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var pid) || pid <= 0 || pid.ToString(System.Globalization.CultureInfo.InvariantCulture) != Target))
                throw new ArgumentException("Targeted capture requires a target and threshold; process targets are canonical positive PIDs.");
        }
        else if (Target is not null) throw new ArgumentException("A target requires a supported scoped metric.");
        if (ExpectedStartToken is not null || ExpectedDomain is not null)
        {
            if (metric != CaptureMetric.Process || ExpectedStartToken is null || ExpectedDomain is null)
                throw new ArgumentException("Expected lifetime requires ProcessCpu and both identity fields.");
            _ = MacMonitor.Identity(int.Parse(Target!, System.Globalization.CultureInfo.InvariantCulture), ExpectedStartToken, ExpectedDomain);
        }
        if (ExpectedJobContext.HasValue && !MacIncidentMetric.IsJob(metric))
            throw new ArgumentException("A bootstrap context requires a job metric.");
        if (Threshold is { } threshold)
        {
            var maximum = MacIncidentMetric.IsMemory(metric) ? 1048576 : metric is CaptureMetric.Network || MacIncidentMetric.IsNetwork(metric) ? 100000 : CaptureRules.IsDiskLatency(metric) ? 60000 :
                ThermalMetrics.IsTemperature(metric) ? 250 : metric is CaptureMetric.CpuPerformanceLimited or CaptureMetric.GpuThermalLimited ? 1 : 100;
            if (!double.IsFinite(threshold) || threshold < (ThermalMetrics.IsTemperature(metric) ? -100 : 0) || threshold > maximum)
                throw new ArgumentException("Threshold is outside the metric's raw-unit bounds.");
        }
        return this with { OutputPath = MacRecordingFiles.OutputPath(OutputPath, ".mmincident"), Metric = MacIncidentMetric.Name(metric) };
    }
}

public sealed record MacRecordingSummary(string OutputPath, string Mode, string Metric, int Observations,
    DateTimeOffset? FirstUtc, DateTimeOffset? LastUtc, DateTimeOffset? TriggerUtc, DateTimeOffset? SelectedUtc,
    int GapObservations, long RetainedEntries, bool Limited, bool EventsRequested, string Scope);

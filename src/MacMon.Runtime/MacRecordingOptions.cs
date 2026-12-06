using MonCore.Monitoring;

namespace MacMon.Runtime;

public sealed record MacRecordingOptions(string OutputPath, int DurationSeconds = 30, string Metric = "Cpu",
    double? Threshold = null, int HoldSeconds = 3, int BeforeSeconds = 30, int AfterSeconds = 30,
    bool IncludeEvents = false, bool Overwrite = false)
{
    public CaptureMetric SelectedMetric()
    {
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
        if (Threshold is { } threshold)
        {
            var maximum = metric is CaptureMetric.Network ? 100000 : CaptureRules.IsDiskLatency(metric) ? 60000 :
                ThermalMetrics.IsTemperature(metric) ? 250 : metric is CaptureMetric.CpuPerformanceLimited or CaptureMetric.GpuThermalLimited ? 1 : 100;
            if (!double.IsFinite(threshold) || threshold < (ThermalMetrics.IsTemperature(metric) ? -100 : 0) || threshold > maximum)
                throw new ArgumentException("Threshold is outside the metric's raw-unit bounds.");
        }
        return this with { OutputPath = MacRecordingFiles.OutputPath(OutputPath, ".mmincident"), Metric = metric.ToString() };
    }
}

public sealed record MacRecordingSummary(string OutputPath, string Mode, string Metric, int Observations,
    DateTimeOffset? FirstUtc, DateTimeOffset? LastUtc, DateTimeOffset? TriggerUtc, DateTimeOffset? SelectedUtc,
    int GapObservations, long RetainedEntries, bool Limited, bool EventsRequested, string Scope);

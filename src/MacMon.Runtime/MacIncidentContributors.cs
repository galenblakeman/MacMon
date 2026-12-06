using MonCore.Monitoring;

namespace MacMon.Runtime;

public sealed partial class MacArchives
{
    private static string ContributionUnit(CaptureMetric metric) => metric == CaptureMetric.Memory ? "residentBytes" :
        MacIncidentMetric.IsMemory(metric) ? "residentMiB" : metric is CaptureMetric.PrimaryDisk or CaptureMetric.SecondaryDisk or CaptureMetric.PrimaryDiskLatency or CaptureMetric.SecondaryDiskLatency ? "observedIoBytesPerSecondAllDevices" :
        metric == CaptureMetric.Network || MacIncidentMetric.IsNetwork(metric) ? "megabitsPerSecond" : metric == CaptureMetric.Gpu || ThermalMetrics.IsThermal(metric) ? "unavailable" : "percentOfMachineCapacity";

    private static IEnumerable<(ProcessUsage Process, double? Value)> ContributionRows(MonitorSample sample, CaptureMetric metric, IncidentTrigger? trigger, ProcessNetworkFrame? network)
    {
        if (sample.IsGap || sample.CompactedProcesses > 0 || metric == CaptureMetric.Gpu || ThermalMetrics.IsThermal(metric)) yield break;
        var targeted = MacIncidentMetric.IsTargeted(metric);
        var members = sample.Processes.Where(MacIncidentMetric.ValidIdentity).GroupBy(p => p.Identity).Where(group => group.Count() == 1).Select(group => group.Single());
        if (targeted) members = members.Where(p => MacIncidentMetric.IsApplication(metric) ? trigger is not null && MacIncidentMetric.ApplicationMatch(p, trigger.Target) : p.Identity == trigger?.Process);
        foreach (var process in members)
        {
            double? value = metric == CaptureMetric.Memory ? process.WorkingSetBytes : MacIncidentMetric.IsMemory(metric) ? process.WorkingSetBytes / (double?)(1024 * 1024) :
                metric == CaptureMetric.Network || MacIncidentMetric.IsNetwork(metric) ? MacIncidentMetric.TargetValue(CaptureMetric.ApplicationNetwork, [process], network) :
                metric is CaptureMetric.PrimaryDisk or CaptureMetric.SecondaryDisk or CaptureMetric.PrimaryDiskLatency or CaptureMetric.SecondaryDiskLatency ? process.IoBytesPerSecond : process.ObservedCpuPercent;
            yield return (process, value is { } n && double.IsFinite(n) && n >= 0 ? n : null);
        }
    }
    private static MacIncidentProcessChange[] ProcessWindows(IReadOnlyList<MonitorSample> samples, MonitorSample selected, CaptureMetric metric, IncidentTrigger? trigger,
        long frequency, IReadOnlyDictionary<SampleKey, ProcessNetworkFrame> networks)
    {
        var rows = new List<(ProcessUsage Process, double? Value)>[] { [], [], [] };
        foreach (var sample in samples)
        {
            var offset = (sample.MonotonicTimestamp - selected.MonotonicTimestamp) / (double)frequency;
            if (offset is < -15 or >= 15) continue;
            rows[offset < -5 ? 0 : offset < 5 ? 1 : 2].AddRange(ContributionRows(sample, metric, trigger, networks.GetValueOrDefault(SampleKey.Of(sample))));
        }
        var windows = rows.Select(window => window.GroupBy(row => (row.Process.Identity, row.Process.ImagePath))
            .ToDictionary(group => group.Key, group => (Process: group.Last().Process, Reading: Mean(group.Select(row => row.Value))))).ToArray();
        return windows.SelectMany(window => window.Keys).Distinct().Select(key =>
        {
            var before = windows[0].GetValueOrDefault(key); var during = windows[1].GetValueOrDefault(key); var after = windows[2].GetValueOrDefault(key);
            return new MacIncidentProcessChange(MacProcess.From(after.Process ?? during.Process ?? before.Process),
                before.Reading ?? new(null, 0), during.Reading ?? new(null, 0), after.Reading ?? new(null, 0));
        }).OrderByDescending(row => row.Change.HasValue).ThenByDescending(row => Math.Abs(row.Change ?? 0)).ThenByDescending(row => row.During.Average).ThenBy(row => row.Process.Identity.Pid).Take(20).ToArray();
    }
    private static IncidentTimeline.Reading Mean(IEnumerable<double?> values)
    {
        var readable = values.OfType<double>().ToArray();
        return new(readable.Length == 0 ? null : readable.Average(), readable.Length);
    }
}

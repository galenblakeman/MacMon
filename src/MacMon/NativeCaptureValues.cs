using MonCore.MacOS;
using MonCore.Monitoring;

namespace MacMon;

/// <summary>Native scoped readings: exact executable groups or an unambiguous, freshly verified launchd host.</summary>
internal static class NativeCaptureValues
{
    internal static bool ValidTarget(CaptureRuleSetting rule) => !string.IsNullOrWhiteSpace(rule.Target) &&
        rule.Target.Length <= 512 && !rule.Target.Any(char.IsControl) &&
        (rule.IsService || Path.IsPathFullyQualified(rule.Target));

    internal static double? Read(CaptureRuleSetting rule, MonitorSample sample, ProcessNetworkFrame? network,
        LaunchdSnapshot? jobs, bool jobsFresh, int logicalProcessors)
    {
        if (!rule.IsTargeted || sample.IsGap || !ValidTarget(rule)) return null;
        var processes = rule.IsService ? ServiceProcesses(rule, sample, jobs, jobsFresh) :
            sample.Processes.Where(process => process.ImagePath == rule.Target).ToArray();
        if (processes.Length == 0 || processes.Any(process => process.LifetimeDomain != ProcessLifetimeDomain.UnixMicroseconds ||
                process.CreationTicks <= 0) || processes.Select(process => process.Identity).Distinct().Count() != processes.Length) return null;
        if (rule.IsMemory) return processes.All(process => process.WorkingSetBytes.HasValue)
            ? processes.Sum(process => (double)process.WorkingSetBytes!.Value) / (1024 * 1024) : null;
        if (!rule.IsNetwork) return Cpu(processes, logicalProcessors);
        return Traffic(processes, network);
    }

    private static double? Traffic(IReadOnlyList<ProcessUsage> processes, ProcessNetworkFrame? network)
    {
        if (network is null || network.ObservationSessionId == Guid.Empty ||
            (network.Quality & ~(ProcessNetworkQuality.Provisional | ProcessNetworkQuality.Incomplete)) != 0) return null;
        var readings = network.Processes.Where(reading => reading.IsCurrent != false)
            .ToLookup(reading => (reading.Identity, reading.ImagePath));
        double receive = 0, send = 0;
        foreach (var process in processes)
        {
            var current = readings[(process.Identity, process.ImagePath)].ToArray();
            if (current.Length == 0) return null;
            foreach (var reading in current)
            {
                if (reading.ReceiveBytesPerSecond is not { } rx || reading.SendBytesPerSecond is not { } tx ||
                    !double.IsFinite(rx) || !double.IsFinite(tx) || rx < 0 || tx < 0) return null;
                receive += rx; send += tx;
            }
        }
        var value = Math.Max(receive, send) * 8 / 1_000_000;
        return double.IsFinite(value) ? value : null;
    }

    private static ProcessUsage[] ServiceProcesses(CaptureRuleSetting rule, MonitorSample sample, LaunchdSnapshot? jobs, bool jobsFresh)
    {
        if (!jobsFresh || jobs is not { Available: true } ||
            (sample.Timestamp - jobs.ObservedAt).TotalSeconds is < 0 or >= 15) return [];
        var matches = jobs.Jobs.Where(job => job.Id.Context == jobs.Context && job.Id.Label == rule.Target).Take(2).ToArray();
        if (matches.Length != 1 || matches[0].ObservedIdentity is not { } identity ||
            matches[0].ReportedPid != identity.ProcessId ||
            jobs.Jobs.Count(job => job.ReportedPid == identity.ProcessId) != 1) return [];
        return sample.Processes.Where(process => process.Identity == identity).ToArray();
    }

    private static double? Cpu(ProcessUsage[] processes, int logicalProcessors)
    {
        if (processes.Any(process => process.ObservedCpuPercent is not { } cpu || !double.IsFinite(cpu) || cpu < 0)) return null;
        var value = processes.Sum(process => process.ObservedCpuPercent!.Value) * logicalProcessors;
        return double.IsFinite(value) ? value : null;
    }
}

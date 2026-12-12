using System.Globalization;
using MacMon.Runtime;
using MonCore.Headless;
using MonCore.Monitoring;
using MonCore.Terminal;

namespace MacMon.Cli;

public static partial class InteractiveWatch
{
    internal sealed partial class WatchView
    {
        private TerminalTable JobTable(MacResult? result, PublishedFrame? frame)
        {
            if (result?.Data is not MacJobs jobs || !jobs.Available) return CliCommand.Table(null, "Jobs unavailable in the caller's bootstrap context");
            var sample = frame?.Frame.Full;
            var fresh = JobMetricsFresh(jobs, frame);
            var ranked = fresh ? Processes(_history.Where(f => f.Sequence <= frame!.Sequence).ToArray(), frame!, "cpu", "", 0)
                .ToDictionary(p => p.Identity) : new Dictionary<MacIdentity, MacProcess>();
            return JobsTable(jobs, fresh ? sample : null, ranked, state.JobSort, state.JobStatus, state.IncludeWorkers, "", 0);
        }
        private bool JobMetricsFresh(MacJobs jobs, PublishedFrame? frame) => frame is not null &&
            (frame.Frame.Full.Timestamp - jobs.ObservedAtUtc).TotalSeconds is >= -2 and < 15 &&
            (state.Paused || state.HistoricalSequence is not null || monitor.Runtime.IsFresh(frame));

    }

    internal sealed record ProjectedJob(MacJobMetrics Metrics, TerminalRow Row);

    internal static TerminalTable JobsTable(MacJobs jobs, MonitorSample? sample, IReadOnlyDictionary<MacIdentity, MacProcess> ranked,
        string sort, int status, bool workers, string filter, int top) =>
        JobsTable(jobs, sample, workers, ProjectJobs(jobs, sample, ranked, sort, status, workers, filter, top));

    internal static TerminalTable JobsTable(MacJobs jobs, MonitorSample? sample, bool workers, IReadOnlyList<ProjectedJob> rows) =>
        new(["Label", "PID", "State", "CPU % machine", "Resident bytes", "I/O bytes/s", "Workers", "Last exit"],
            rows.Select(row => row.Row).ToArray(),
            $"Caller's bootstrap context only · {(sample is null ? "metrics unavailable" : workers ? "observed host + worker sums" : "verified direct hosts")} · {(jobs.Truncated ? "inventory truncated" : "no job controls")}");

    internal static IReadOnlyList<ProjectedJob> ProjectJobs(MacJobs jobs, MonitorSample? sample, IReadOnlyDictionary<MacIdentity, MacProcess> ranked,
        string sort, int status, bool workers, string filter, int top)
    {
        var processes = sample?.Processes.ToDictionary(p => p.Identity) ?? [];
        var children = sample?.Processes.ToLookup(p => p.ParentProcessId);
        var roots = jobs.Jobs.Where(j => j.Identity is not null).Select(j => j.Identity!).ToHashSet();
        var rows = new List<ProjectedJob>();
        foreach (var job in jobs.Jobs)
        {
            if (!MatchesJob(job, status, filter)) continue;
            var members = JobMembers(job, processes, children, roots, workers, out var truncated);
            var (cpu, resident, io) = JobTotals(members, truncated, ranked);
            var metrics = new MacJobMetrics(job.Label, job.Pid, job.Pid is null ? "Not running" : "Running",
                cpu, resident, io, Math.Max(0, members.Count - 1), job.LastExitStatus) { Identity = job.Identity };
            rows.Add(new(metrics, JobRow(job, members, truncated, cpu, resident, io)));
        }
        var ordered = sort == "name" ? rows.OrderBy(row => row.Metrics.Label, StringComparer.Ordinal) :
            rows.OrderByDescending(row => sort == "memory" ? row.Metrics.ResidentBytes : sort == "io" ? row.Metrics.IoBytesPerSecond : row.Metrics.CpuPercent)
                .ThenBy(row => row.Metrics.Label, StringComparer.Ordinal);
        return ordered.Take(top == 0 ? int.MaxValue : top).ToArray();
    }
    private static bool MatchesJob(MacJob job, int status, string filter)
    {
        if (status == 1 && job.Pid is null || status == 2 && job.Pid is not null) return false;
        if (!job.Label.Contains(filter, StringComparison.OrdinalIgnoreCase) && !(job.Pid?.ToString(CultureInfo.InvariantCulture).Contains(filter, StringComparison.Ordinal) ?? false)) return false;
        return true;
    }

    private static TerminalRow JobRow(MacJob job, IReadOnlyList<ProcessUsage> members, bool truncated, double? cpu, ulong? resident, double? io)
    {
        var description = "Caller's bootstrap context only · reported PID is separate from verified lifetime.\n" +
            "Observed host/workers (other job hosts and reparented workers excluded):\n" +
            string.Join('\n', members.Select(p => $"{MacText.Safe(p.Name)} · PID {p.ProcessId} · {p.LifetimeDomain}:{p.CreationTicks}")) +
            (truncated ? "\nTree truncated; totals unavailable." : "");
        var row = new TerminalRow(job.Label, [job.Label, job.Pid?.ToString(CultureInfo.InvariantCulture) ?? "—",
                job.Pid is null ? "Not running" : "Running", TerminalAppearance.Raw(cpu), resident?.ToString(CultureInfo.InvariantCulture) ?? "—", TerminalAppearance.Raw(io),
                Math.Max(0, members.Count - 1).ToString(CultureInfo.InvariantCulture), job.LastExitStatus.ToString(CultureInfo.InvariantCulture)], description);
        return row;
    }

    private static List<ProcessUsage> JobMembers(MacJob job, IReadOnlyDictionary<ProcessLifetimeIdentity, ProcessUsage> processes,
        ILookup<int, ProcessUsage>? children, HashSet<MacIdentity> roots, bool workers, out bool truncated)
    {
        var members = new List<ProcessUsage>(); var limited = false;
        if (job.Identity is { Domain: "UnixMicroseconds" } id && long.TryParse(id.StartToken, out var start) && processes.TryGetValue(new(id.Pid, start, ProcessLifetimeDomain.UnixMicroseconds), out var root))
        {
            var visited = new HashSet<ProcessLifetimeIdentity>();
            void Add(ProcessUsage parent, int depth)
            {
                visited.Add(parent.Identity); members.Add(parent);
                if (!workers || children is null) return;
                foreach (var child in children[parent.ProcessId])
                {
                    if (visited.Contains(child.Identity) || roots.Contains(MacIdentity.From(child.Identity)) || child.LifetimeDomain != parent.LifetimeDomain || child.CreationTicks < parent.CreationTicks) continue;
                    if (depth >= 16 || members.Count >= 512) { limited = true; continue; }
                    Add(child, depth + 1);
                }
            }
            Add(root, 0);
        }
        truncated = limited;
        return members;
    }

    private static (double? Cpu, ulong? Resident, double? Io) JobTotals(IReadOnlyList<ProcessUsage> members, bool truncated, IReadOnlyDictionary<MacIdentity, MacProcess> ranked)
    {
        double? cpu = members.Count > 0 && !truncated ? 0 : null, io = cpu;
        ulong? resident = members.Count > 0 && !truncated ? 0UL : null;
        foreach (var member in members)
        {
            var metric = ranked.GetValueOrDefault(MacIdentity.From(member.Identity));
            cpu = metric?.CpuPercent is { } c ? cpu + c : null;
            io = metric?.IoBytesPerSecond is { } i ? io + i : null;
            resident = member.WorkingSetBytes is { } bytes && resident is { } total && bytes <= ulong.MaxValue - total ? total + bytes : null;
        }
        return (cpu, resident, io);
    }

}

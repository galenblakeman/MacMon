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
            var fresh = sample is not null && (sample.Timestamp - jobs.ObservedAtUtc).TotalSeconds is >= -2 and < 15 &&
                (state.Paused || state.HistoricalSequence is not null || monitor.Runtime.IsFresh(frame!));
            var ranked = fresh ? Processes(_history.Where(f => f.Sequence <= frame!.Sequence).ToArray(), frame!, "cpu", "", 0)
                .ToDictionary(p => p.Identity) : new Dictionary<MacIdentity, MacProcess>();
            return JobsTable(jobs, fresh ? sample : null, ranked, state.JobSort, state.JobStatus, state.IncludeWorkers, "", 0);
        }
    }

    internal static TerminalTable JobsTable(MacJobs jobs, MonitorSample? sample, IReadOnlyDictionary<MacIdentity, MacProcess> ranked,
        string sort, int status, bool workers, string filter, int top)
    {
        var processes = sample?.Processes.ToDictionary(p => p.Identity) ?? [];
        var children = sample?.Processes.ToLookup(p => p.ParentProcessId);
        var roots = jobs.Jobs.Where(j => j.Identity is not null).Select(j => j.Identity!).ToHashSet();
        var rows = new List<(TerminalRow Row, double? Cpu, ulong? Resident, double? Io)>();
        foreach (var job in jobs.Jobs)
        {
            if (status == 1 && job.Pid is null || status == 2 && job.Pid is not null) continue;
            if (!job.Label.Contains(filter, StringComparison.OrdinalIgnoreCase) && !(job.Pid?.ToString(CultureInfo.InvariantCulture).Contains(filter, StringComparison.Ordinal) ?? false)) continue;
            var members = new List<ProcessUsage>(); var truncated = false;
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
                        if (depth >= 16 || members.Count >= 512) { truncated = true; continue; }
                        Add(child, depth + 1);
                    }
                }
                Add(root, 0);
            }
            double? cpu = members.Count > 0 && !truncated ? 0 : null, io = cpu;
            ulong? resident = members.Count > 0 && !truncated ? 0UL : null;
            foreach (var member in members)
            {
                var metric = ranked.GetValueOrDefault(MacIdentity.From(member.Identity));
                cpu = metric?.CpuPercent is { } c ? cpu + c : null;
                io = metric?.IoBytesPerSecond is { } i ? io + i : null;
                resident = member.WorkingSetBytes is { } bytes && resident is { } total && bytes <= ulong.MaxValue - total ? total + bytes : null;
            }
            var description = "Caller's bootstrap context only · reported PID is separate from verified lifetime.\n" +
                "Observed host/workers (other job hosts and reparented workers excluded):\n" +
                string.Join('\n', members.Select(p => $"{MacText.Safe(p.Name)} · PID {p.ProcessId} · {p.LifetimeDomain}:{p.CreationTicks}")) +
                (truncated ? "\nTree truncated; totals unavailable." : "");
            var row = new TerminalRow(job.Label, [job.Label, job.Pid?.ToString(CultureInfo.InvariantCulture) ?? "—",
                job.Pid is null ? "Not running" : "Running", TerminalAppearance.Number(cpu), resident?.ToString(CultureInfo.InvariantCulture) ?? "—", TerminalAppearance.Number(io),
                Math.Max(0, members.Count - 1).ToString(CultureInfo.InvariantCulture), job.LastExitStatus.ToString(CultureInfo.InvariantCulture)], description);
            rows.Add((row, cpu, resident, io));
        }
        var ordered = sort == "name" ? rows.OrderBy(row => row.Row.Key, StringComparer.Ordinal) :
            rows.OrderByDescending(row => sort == "memory" ? row.Resident : sort == "io" ? row.Io : row.Cpu).ThenBy(row => row.Row.Key, StringComparer.Ordinal);
        return new(["Label", "PID", "State", "CPU % machine", "Resident bytes", "I/O bytes/s", "Workers", "Last exit"],
            ordered.Take(top == 0 ? int.MaxValue : top).Select(row => row.Row).ToArray(),
            $"Caller's bootstrap context only · {(sample is null ? "metrics unavailable" : workers ? "observed host + worker sums" : "verified direct hosts")} · {(jobs.Truncated ? "inventory truncated" : "no job controls")}");
    }
}

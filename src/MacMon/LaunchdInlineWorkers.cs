using System.Diagnostics;
using System.ComponentModel;
using System.Collections.ObjectModel;
using Avalonia;
using MonCore.MacOS;
using MonCore.Monitoring;

namespace MacMon;

public sealed class InlineJobWorker(ProcessUsage process, int depth, bool isHost, ProcessTrail trail) : INotifyPropertyChanged
{
    public ProcessUsage Process { get; private set; } = process;
    public int Depth { get; private set; } = depth;
    public bool IsHost { get; private set; } = isHost;
    public ProcessTrail Trail { get; private set; } = trail;
    public event PropertyChangedEventHandler? PropertyChanged;
    internal void Refresh(InlineJobWorker current)
    {
        Process = current.Process; Trail = current.Trail; Depth = current.Depth; IsHost = current.IsHost;
        PropertyChanged?.Invoke(this, new(null));
    }
    public string Name => Process.Name;
    public string Detail => UiText.Interpolate($"{UiText.Get(IsHost ? "Host" : "Worker")} · PID {Process.ProcessId}");
    public Thickness Indent => new(24 + Depth * 10, 0, 0, 0);
    public string Cpu => Process.ObservedCpuPercent is { } value ? $"{value:F1}%" : "—";
    public string Resident => TableUnits.Memory(Process.WorkingSetBytes);
    public string Io => TableUnits.IoRate(Process.IoBytesPerSecond);
    public string Description => UiText.Interpolate($"{Process.Name} · PID {Process.ProcessId}\n{Process.ImagePath}\n{Process.LifetimeDomain} · {Process.CreationTicks}") +
        "\n" + UiText.Get("Observed worker · read only");
}

public static class LaunchdInlineWorkers
{
    public const int MaximumExpandedJobs = 32;
    public const int MaximumVisibleWorkers = 2048;

    public static LaunchdRow[] Apply(IReadOnlyList<LaunchdRow> rows, LaunchdSnapshot? snapshot,
        MonitorSample? sample, bool fresh, IReadOnlySet<LaunchdJobId> expanded,
        IReadOnlyList<MonitorSample> history, int sort)
    {
        if (snapshot is null || sample is null || !fresh || expanded.Count == 0) return rows.ToArray();
        var roots = rows.Where(row => expanded.Contains(row.Job.Id) && row.Process is not null)
            .Select(row => row.Process!.Identity).ToHashSet();
        if (roots.Count == 0) return rows.ToArray();
        var index = new LaunchdWorkers.Index(snapshot, sample, roots);
        var desired = ExpandedTrees(rows, expanded, index);
        var instants = TrailInstants(history);
        var trails = desired.Values.SelectMany(value => value.Nodes).Select(node => node.Process.Identity).Distinct()
            .ToDictionary(identity => identity, _ => new double?[instants.Count]);
        FillTrails(instants, trails, sort);
        var maximum = sort is 4 or 5 && trails.Count > 0 ? Math.Max(1, trails.Values.SelectMany(values => values).DefaultIfEmpty().Max() ?? 1) : 100;
        return rows.Select(row =>
        {
            if (!desired.TryGetValue(row.Job.Id, out var value)) return row;
            var result = row.Copy(); result.Expanded = true; result.WorkersTruncated = value.Truncated;
            result.InlineWorkers = new ObservableCollection<InlineJobWorker>(value.Nodes.Select(node =>
                new InlineJobWorker(node.Process, node.Depth, node.Depth == 0, new(trails[node.Process.Identity], maximum))));
            return result;
        }).ToArray();
    }

    private static Dictionary<LaunchdJobId, (List<(ProcessUsage Process, int Depth)> Nodes, bool Truncated)> ExpandedTrees(IReadOnlyList<LaunchdRow> rows, IReadOnlySet<LaunchdJobId> expanded, LaunchdWorkers.Index index)
    {
        var desired = new Dictionary<LaunchdJobId, (List<(ProcessUsage Process, int Depth)> Nodes, bool Truncated)>();
        var remaining = MaximumVisibleWorkers;
        foreach (var row in rows.Where(row => expanded.Contains(row.Job.Id) && row.Process is not null))
        {
            var tree = index.Build(row.Job);
            var nodes = new List<(ProcessUsage, int)>(); var limited = tree.Truncated;
            void Add(JobWorkerNode node, int depth)
            {
                if (remaining == 0) { limited = true; return; }
                remaining--; nodes.Add((node.Process, depth));
                foreach (var child in node.Children) Add(child, depth + 1);
            }
            if (tree.Root is { } root) Add(root, 0);
            desired[row.Job.Id] = (nodes, limited);
        }
        return desired;
    }

    private static List<MonitorSample?> TrailInstants(IReadOnlyList<MonitorSample> history)
    {
        var instants = new List<MonitorSample?>(); long previous = 0;
        foreach (var instant in history)
        {
            if (previous != 0 && (instant.MonotonicTimestamp - previous) / (double)Stopwatch.Frequency > 2.5) instants.Add(null);
            instants.Add(instant); previous = instant.MonotonicTimestamp;
        }
        return instants;
    }

    private static void FillTrails(List<MonitorSample?> instants, Dictionary<ProcessLifetimeIdentity, double?[]> trails, int sort)
    {
        var pids = trails.Keys.Select(identity => identity.ProcessId).ToHashSet();
        for (var i = 0; i < instants.Count; i++)
        {
            if (instants[i] is not { } instant || instant.IsGap && sort != 4) continue;
            foreach (var process in instant.Processes)
                if (pids.Contains(process.ProcessId) && trails.TryGetValue(process.Identity, out var values))
                    values[i] = sort switch { 4 => process.WorkingSetBytes, 5 => process.IoBytesPerSecond, _ => process.ObservedCpuPercent };
        }
    }
}

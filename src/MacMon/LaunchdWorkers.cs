using System.Text;
using MonCore.MacOS;
using MonCore.Monitoring;

namespace MacMon;

public sealed record JobWorkerNode(ProcessUsage Process, IReadOnlyList<JobWorkerNode> Children)
{
    public string Name => Process.Name;
    public string Pid => $"PID {Process.ProcessId}";
    public string Cpu => Process.ObservedCpuPercent is { } value ? $"{value:F1}%" : "—";
    public string Memory => TableUnits.Memory(Process.WorkingSetBytes);
    public string Io => TableUnits.IoRate(Process.IoBytesPerSecond);
    public string Identity => $"{Process.ImagePath}\n{Process.LifetimeDomain} · {Process.CreationTicks}";
}
public sealed record JobWorkerTree(JobWorkerNode? Root, bool Truncated)
{
    public string Text()
    {
        var text = new StringBuilder(UiText.Get("Observed process tree · read only\n"));
        void Append(JobWorkerNode node, int depth)
        {
            text.Append(' ', depth * 2).AppendLine(UiText.Interpolate($"{node.Name} · {node.Pid} · CPU {node.Cpu} · Memory {node.Memory} · I/O {node.Io}"));
            foreach (var child in node.Children) Append(child, depth + 1);
        }
        if (Root is not null) Append(Root, 0);
        else text.AppendLine(UiText.Get("No verified process lifetime is available."));
        text.AppendLine(UiText.Get("Only observed parent-child lifetimes are shown. Reparented workers and other loaded jobs are excluded. The Include workers choice controls table totals."));
        if (Truncated) text.AppendLine(UiText.Get("Tree truncated at the node/depth limit."));
        return text.ToString();
    }
}
public static class LaunchdWorkers
{
    public const int MaximumNodes = 512;
    public const int MaximumDepth = 16;
    public static JobWorkerTree Build(LaunchdJob job, LaunchdSnapshot snapshot, MonitorSample? sample, bool fresh) =>
        fresh && sample is not null ? new Index(snapshot, sample).Build(job) : new(null, false);

    // One index per observation, reused across jobs and metric/history presentation.
    public sealed class Index
    {
        private readonly Dictionary<ProcessLifetimeIdentity, ProcessUsage> _processes;
        private readonly Dictionary<int, List<ProcessUsage>> _children;
        private readonly HashSet<ProcessLifetimeIdentity> _jobRoots;
        private readonly Dictionary<ProcessLifetimeIdentity, JobWorkerTree> _trees = [];
        public Index(LaunchdSnapshot snapshot, MonitorSample sample, IReadOnlySet<ProcessLifetimeIdentity>? requestedRoots = null)
        {
            _jobRoots = snapshot.Jobs.Where(job => job.ObservedIdentity is not null)
                .Select(job => job.ObservedIdentity!.Value).ToHashSet();
            _processes = [];
            _children = [];
            foreach (var process in sample.Processes)
            {
                if (_jobRoots.Contains(process.Identity) && (requestedRoots is null || requestedRoots.Contains(process.Identity)))
                    _processes.TryAdd(process.Identity, process);
                if (process.ParentProcessId <= 1 || _jobRoots.Contains(process.Identity)) continue;
                if (!_children.TryGetValue(process.ParentProcessId, out var children))
                    _children.Add(process.ParentProcessId, children = []);
                children.Add(process);
            }
            foreach (var children in _children.Values) children.Sort((a, b) => a.ProcessId.CompareTo(b.ProcessId));
        }
        public JobWorkerTree Build(LaunchdJob job)
        {
            if (job.ObservedIdentity is not { } identity || !_processes.TryGetValue(identity, out var root)) return new(null, false);
            if (_trees.TryGetValue(identity, out var cached)) return cached;
            var visited = new HashSet<ProcessLifetimeIdentity>(); var count = 0; var truncated = false;
            JobWorkerNode Node(ProcessUsage parent, int depth)
            {
                visited.Add(parent.Identity); count++;
                var nodes = new List<JobWorkerNode>();
                foreach (var child in _children.GetValueOrDefault(parent.ProcessId) ?? [])
                {
                    // Other job hosts are attribution boundaries. Require ordered native lifetimes,
                    // never a PID-only or executable-name join (including reused parent PIDs).
                    if (_jobRoots.Contains(child.Identity) || visited.Contains(child.Identity) ||
                        parent.LifetimeDomain != ProcessLifetimeDomain.UnixMicroseconds ||
                        child.LifetimeDomain != parent.LifetimeDomain || parent.CreationTicks <= 0 || child.CreationTicks < parent.CreationTicks) continue;
                    if (depth >= MaximumDepth || count >= MaximumNodes) { truncated = true; continue; }
                    nodes.Add(Node(child, depth + 1));
                }
                return new(parent, nodes);
            }
            return _trees[identity] = new(Node(root, 0), truncated);
        }
    }
}

public sealed record LaunchdMetrics(double? Cpu, ulong? Resident, double? Io, int Workers, bool Truncated)
{
    public static LaunchdMetrics Sum(JobWorkerTree tree)
    {
        if (tree.Root is null) return new(null, null, null, 0, tree.Truncated);
        double? cpu = 0, io = 0; ulong? resident = 0; var count = 0;
        void Add(JobWorkerNode node)
        {
            count++;
            cpu = node.Process.ObservedCpuPercent is { } c && double.IsFinite(c) && c >= 0 ? cpu + c : null;
            io = node.Process.IoBytesPerSecond is { } i && double.IsFinite(i) && i >= 0 ? io + i : null;
            resident = node.Process.WorkingSetBytes is { } bytes && resident is { } total && bytes <= ulong.MaxValue - total ? total + bytes : null;
            foreach (var child in node.Children) Add(child);
        }
        Add(tree.Root);
        return new(tree.Truncated || cpu is { } c && !double.IsFinite(c) ? null : cpu,
            tree.Truncated ? null : resident, tree.Truncated || io is { } i && !double.IsFinite(i) ? null : io,
            Math.Max(0, count - 1), tree.Truncated);
    }
}

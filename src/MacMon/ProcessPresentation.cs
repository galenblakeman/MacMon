using System.Diagnostics;
using MonCore.MacOS;
using MonCore.Monitoring;

namespace MacMon;

public sealed record ProcessTrail(IReadOnlyList<double?> Values, double? Maximum = null);

/// <summary>Builds visible rows from one ranking and retained observations, with explicit missing trail values.</summary>
public static class ProcessPresentation
{
    private static ProcessIdentityPolicy Policy => MacFrameSource.IdentityPolicy;
    private readonly record struct Key(string? Executable, ProcessLifetimeIdentity Lifetime);
    private static Key Identity(ProcessUsage process, bool grouped) => grouped
        ? new(Policy.ExecutableKey(process), default) : new(null, process.Identity);

    public static ProcessRow[] Rows(IReadOnlyList<MonitorSample> history, MonitorSample latest,
        bool grouped, ProcessSort sort, string search, ProcessPins pins, bool pinnedOnly, bool historical = false, int limit = 0, bool appsOnly = false,
        bool ascending = false, ProcessTableOrder order = ProcessTableOrder.Metric, bool canPin = true)
    {
        if (latest.ResourceOnly) return [];
        var identities = new Dictionary<ProcessLifetimeIdentity, (string Path, Key Key)>();
        Key KeyOf(ProcessUsage process)
        {
            if (!grouped) return Identity(process, false);
            if (identities.TryGetValue(process.Identity, out var cached) && cached.Path == process.ImagePath)
                return cached.Key;
            var key = Identity(process, true);
            identities[process.Identity] = (process.ImagePath, key);
            return key;
        }
        var ranking = ProcessRanking.Rank(history, grouped: grouped, sort: sort,
            includeInactive: true, identityPolicy: Policy);
        var current = latest.Processes.Select(process => KeyOf(process)).ToHashSet();
        var live = ranking.Processes.Where(process => current.Contains(KeyOf(process)));
        // MonCore's grouped memory sort uses Windows private bytes. Mac rows explicitly show resident sums.
        if (grouped && sort == ProcessSort.Memory)
            live = live.OrderByDescending(process => process.WorkingSetBytes).ThenBy(process => process.ProcessId);
        var pinned = pins.Resolve(latest, ranking.Processes, grouped, historical);
        var matching = MatchingRows(pinned, live, pins, grouped, pinnedOnly, canPin, appsOnly, search);
        var ordered = TablePresentation.Sort(matching, sort, order, ascending).ToArray();
        var maximum = TablePresentation.NormalizeLimit(limit);
        var rows = maximum == 0 ? ordered : ordered.Where(row => row.Pinned)
            .Concat(ordered.Where(row => !row.Pinned).Take(maximum)).ToArray();
        AttachTrails(rows, history, latest, sort, KeyOf);
        return rows;
    }

    private static void AttachTrails(ProcessRow[] rows, IReadOnlyList<MonitorSample> history, MonitorSample latest, ProcessSort sort, Func<ProcessUsage, Key> keyOf)
    {
        var timeline = TrailTimeline(history, latest.MonotonicTimestamp);
        var indexes = new Dictionary<Key, int>(rows.Length);
        var trails = new double?[rows.Length][];
        for (var i = 0; i < rows.Length; i++)
        {
            indexes.Add(keyOf(rows[i].Process), i);
            trails[i] = new double?[timeline.Count];
        }
        FillTrails(timeline, indexes, trails, sort, keyOf);
        var maximumTrail = sort == ProcessSort.Cpu ? 100 : Math.Max(sort == ProcessSort.Gpu ? 100 : 1, trails.SelectMany(values => values).Max() ?? 1);
        for (var i = 0; i < rows.Length; i++) rows[i] = rows[i] with { Trail = new(trails[i], maximumTrail) };
    }

    private static List<MonitorSample?> TrailTimeline(IReadOnlyList<MonitorSample> history, long end)
    {
        var timeline = new List<MonitorSample?>();
        long previousTime = 0;
        foreach (var sample in history)
        {
            if ((end - sample.MonotonicTimestamp) / (double)Stopwatch.Frequency > 30) continue;
            if (previousTime != 0 && (sample.MonotonicTimestamp - previousTime) / (double)Stopwatch.Frequency > 2.5)
                timeline.Add(null);
            previousTime = sample.MonotonicTimestamp;
            timeline.Add(sample);
        }
        return timeline;
    }

    private static void FillTrails(List<MonitorSample?> timeline, Dictionary<Key, int> indexes, double?[][] trails, ProcessSort sort, Func<ProcessUsage, Key> keyOf)
    {
        var observed = new bool[trails.Length];
        for (var instant = 0; instant < timeline.Count; instant++)
        {
            if (timeline[instant] is not { } sample) continue;
            Array.Clear(observed);
            foreach (var process in sample.Processes)
            {
                if (!indexes.TryGetValue(keyOf(process), out var row)) continue;
                var value = TrailValue(sample, process, sort);
                if (!observed[row]) trails[row][instant] = value;
                else if (sort == ProcessSort.Gpu)
                    trails[row][instant] = trails[row][instant] is { } prior
                        ? value is { } gpu ? Math.Max(prior, gpu) : prior : value;
                else trails[row][instant] += value;
                observed[row] = true;
            }
        }
    }

    private static double? TrailValue(MonitorSample sample, ProcessUsage process, ProcessSort sort)
    {
        return sort switch
                {
                    ProcessSort.Gpu => sample.IsGap ? null : process.GpuPercent,
                    ProcessSort.Memory => process.WorkingSetBytes,
                    ProcessSort.Threads => process.ThreadCount,
                    ProcessSort.Io => sample.IsGap ? null : process.IoBytesPerSecond,
                    _ => sample.IsGap ? null : process.ObservedCpuPercent
                };
    }

    private static IEnumerable<ProcessRow> MatchingRows(IReadOnlyList<PinnedProcess> pinned, IEnumerable<ProcessUsage> live, ProcessPins pins, bool grouped, bool pinnedOnly, bool canPin, bool appsOnly, string search)
    {
        return pinned.Select(pin => new ProcessRow(pin.Usage, true, pin.State, grouped) { CanPin = canPin })
            .Concat(pinnedOnly ? [] : live.Where(process => !pins.Contains(process, grouped))
                .Select(process => new ProcessRow(process, false, PinnedProcessState.Present, grouped) { CanPin = canPin }))
            .Where(row => (!appsOnly || TablePresentation.ApplicationBundle(row.Process.ImagePath) is not null) &&
                (string.IsNullOrWhiteSpace(search) || TableInteractions.Matches(row.Process, search)));
    }
}

public sealed record ProcessRow(ProcessUsage Process, bool Pinned = false,
    PinnedProcessState State = PinnedProcessState.Present, bool Grouped = false)
{
    public string SuspensionStatus { get; init; } = "";
    public ProcessTrail Trail { get; init; } = new([]);
    public Avalonia.Media.IImage Icon => ApplicationIcons.For(Process.ImagePath);
    public bool CanPin { get; init; } = true;
    public string PinAction => Pinned ? "★" : "☆";
    public string PinActionName => UiText.Interpolate($"{UiText.Get(Pinned ? "Unpin" : "Pin")} {Process.Name}");
    public string Pin => Pinned ? "★" : "";
    public string Name => State == PinnedProcessState.Present ? (SuspensionStatus.Length > 0 ? Process.Name + " · " + SuspensionStatus : Process.Name) : $"{Process.Name} · {ProcessDetails.State(State)}";
    public string Pid => Grouped ? UiText.Format("{0} procs", Process.MemberCount.ToString("N0")) : UiText.Format("PID {0}", Process.ProcessId);
    public string Cpu => State == PinnedProcessState.Present && Process.ObservedCpuPercent is { } value ? $"{value:F1}%" : "—";
    public string Gpu => State == PinnedProcessState.Present && Process.GpuPercent is { } value ? $"{value:F1}%" : "—";
    public string Resident => State == PinnedProcessState.Present && Process.WorkingSetBytes is { } bytes ? TableUnits.Memory(bytes) : "—";
    public string Io => State == PinnedProcessState.Present && Process.IoBytesPerSecond is { } bytes ? TableUnits.IoRate(bytes) : "—";
    public string Threads => State == PinnedProcessState.Present ? Process.ThreadCount?.ToString("N0") ?? "—" : "—";
    public string Path => (Process.ImagePath.Length > 0 ? Process.ImagePath : UiText.Get("Executable path unavailable")) +
        (Grouped ? UiText.Get("\nResident sum may count shared pages more than once.") : "") +
        (State != PinnedProcessState.Present ? $"\n{ProcessDetails.State(State)}" : "");
    public override string ToString() => UiText.Interpolate($"{Name}, {Pid}, CPU {Cpu}, resident memory {Resident}, {Threads} threads, {ProcessDetails.State(State)}") + " · " + UiText.Get("GPU") + " " + Gpu;
}

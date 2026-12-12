using System.Globalization;
using System.ComponentModel;
using System.Collections.ObjectModel;
using System.Text;
using MonCore.MacOS;
using MonCore.Monitoring;

namespace MacMon;

public sealed class LaunchdRow(LaunchdJob job, string label, string state, string pid, string exitStatus, string processName) : INotifyPropertyChanged
{
    public LaunchdJob Job { get; private set; } = job;
    public string Label { get; private set; } = label;
    public string State { get; private set; } = state;
    public string Pid { get; private set; } = pid;
    public string ExitStatus { get; private set; } = exitStatus;
    public string ProcessName { get; private set; } = processName;
    public bool Expanded { get; internal set; }
    public bool WorkersTruncated { get; internal set; }
    public IReadOnlyList<InlineJobWorker> InlineWorkers { get; internal set; } = [];
    public bool CanExpand => Process is not null;
    public string ExpandGlyph => Expanded ? "▾" : "▸";
    public string ExpandName => UiText.Format(Expanded ? "Collapse workers for {0}" : "Expand workers for {0}", Name);
    public bool Pinned { get; internal set; }
    public string PinAction => Pinned ? "★" : "☆";
    public string PinActionName => UiText.Get(Pinned ? "Unpin" : "Pin");
    public ProcessUsage? Process { get; internal set; }
    public LaunchdMetrics? WorkerMetrics { get; internal set; }
    public double? CpuValue => WorkerMetrics is { } metrics ? metrics.Cpu : Process?.ObservedCpuPercent;
    public ulong? ResidentValue => WorkerMetrics is { } metrics ? metrics.Resident : Process?.WorkingSetBytes;
    public double? IoValue => WorkerMetrics is { } metrics ? metrics.Io : Process?.IoBytesPerSecond;
    private string Approximate => WorkerMetrics is null ? "" : "≈ ";
    public ProcessTrail Trail { get; internal set; } = new([]);
    public event PropertyChangedEventHandler? PropertyChanged;
    internal LaunchdRow Copy() => new(Job, Label, State, Pid, ExitStatus, ProcessName)
    {
        Expanded = Expanded, WorkersTruncated = WorkersTruncated, InlineWorkers = InlineWorkers,
        Pinned = Pinned, Process = Process, WorkerMetrics = WorkerMetrics, Trail = Trail
    };
    internal void Refresh(LaunchdRow current)
    {
        Job = current.Job; Label = current.Label; State = current.State; Pid = current.Pid;
        ExitStatus = current.ExitStatus; ProcessName = current.ProcessName;
        Expanded = current.Expanded; WorkersTruncated = current.WorkersTruncated;
        // Child churn changes only the affected worker containers and peers.
        if (InlineWorkers is ObservableCollection<InlineJobWorker> displayed)
            LiveRows.Reconcile(displayed, current.InlineWorkers, worker => worker.Process.Identity,
                (prior, next) => prior.Refresh(next));
        else InlineWorkers = current.InlineWorkers;
        Pinned = current.Pinned; Process = current.Process;
        WorkerMetrics = current.WorkerMetrics; Trail = current.Trail;
        PropertyChanged?.Invoke(this, new(null));
    }
    public string Name => Label.StartsWith("application.", StringComparison.Ordinal) && ProcessName != "—" ? ProcessName : Label;
    public string Cpu => CpuValue is { } value ? $"{Approximate}{value:F1}%" : "—";
    public string Resident => ResidentValue is { } value ? Approximate + TableUnits.Memory(value) : "—";
    public string Io => IoValue is { } value ? Approximate + TableUnits.IoRate(value) : "—";
    public string ProcessDescription => $"{(Name == Label ? ProcessName : Label)} · PID {Pid}" +
        (WorkerMetrics is { } metrics && Process is not null ? UiText.Interpolate($" · {metrics.Workers} observed workers") : "");
    public string Description => UiText.Interpolate($"{Label}\n{State} · PID {Pid} · last {ExitStatus}") + "\n" + UiText.Get(WorkerMetrics is null
        ? "Resource readings describe only the verified direct process at this observation; child workers are excluded from totals."
        : "Approximate sums include the verified host and observed descendants, excluding other job hosts. Reparented or unobserved workers are excluded. Resident sums can count shared pages more than once. Missing readings or truncated trees leave totals unavailable.");
    public override string ToString() => UiText.Interpolate($"{Label}, {State}, PID {Pid}, last {ExitStatus}, observed process {ProcessName}");
}
public sealed class LaunchdInventory(TimeProvider? clock = null)
{
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private long _receivedAt;
    public TimeSpan Age => LastSuccess is null ? TimeSpan.MaxValue : _clock.GetElapsedTime(_receivedAt);
    public bool IsStale => LastSuccess is not null && (Error is not null || Age.TotalSeconds >= 15);
    public LaunchdSnapshot? LastSuccess { get; private set; }
    public string? Error { get; private set; }
    public void Apply(LaunchdSnapshot snapshot)
    {
        Error = snapshot.Error;
        if (snapshot.Available) { LastSuccess = snapshot; _receivedAt = _clock.GetTimestamp(); }
    }
}

public static class LaunchdPresentation
{
    public static string Context(LaunchdContext context) => UiText.Interpolate($"Current bootstrap context · UID {context.UserId} · {context.Manager}");
    public static string ExitText(int status) => status < 0 ? UiText.Interpolate($"Signal {-(long)status}") : UiText.Interpolate($"Exit {status}");
    public static ProcessUsage? Match(LaunchdJob job, MonitorSample? live, bool fresh)
    {
        if (!fresh || job.ObservedIdentity is not { } identity) return null;
        return live?.Processes.FirstOrDefault(process => process.Identity == identity);
    }
    public static IReadOnlyList<LaunchdRow> Rows(LaunchdSnapshot? snapshot, MonitorSample? live, bool fresh,
        string? search, int filter, int sort, int limit = 0, IReadOnlyList<MonitorSample>? history = null, bool? ascending = null, IReadOnlyCollection<SavedLaunchdPin>? pins = null, bool pinnedOnly = false, bool includeWorkers = false, Func<long, LaunchdSnapshot?>? inventoryAt = null)
    {
        var query = search?.Trim() ?? "";
        var current = CurrentProcesses(live, fresh);
        var workers = CurrentWorkers(snapshot, live, fresh, includeWorkers);
        var rows = (snapshot?.Jobs ?? []).Where(job => MatchesFilter(job, filter))
            .Select(job => CreateRow(job, current, workers, includeWorkers, pins))
            .Where(row => MatchesSearch(row, query, pinnedOnly));
        var shown = LimitRows(SortRows(rows, sort, ascending ?? sort < 3), limit);
        AddTrails(shown, history, live, snapshot, sort, includeWorkers, inventoryAt);
        return shown;
    }

    private static Dictionary<ProcessLifetimeIdentity, ProcessUsage> CurrentProcesses(MonitorSample? live, bool fresh) =>
        fresh && live is not null ? live.Processes.ToDictionary(process => process.Identity) : [];

    private static LaunchdWorkers.Index? CurrentWorkers(LaunchdSnapshot? snapshot, MonitorSample? live, bool fresh, bool includeWorkers) =>
        includeWorkers && fresh && snapshot is not null && live is not null ? new(snapshot, live) : null;

    private static bool MatchesFilter(LaunchdJob job, int filter) => filter switch
    { 1 => job.ReportedPid is not null, 2 => job.ReportedPid is null, _ => true };

    private static LaunchdRow CreateRow(LaunchdJob job, IReadOnlyDictionary<ProcessLifetimeIdentity, ProcessUsage> current,
        LaunchdWorkers.Index? workers, bool includeWorkers, IReadOnlyCollection<SavedLaunchdPin>? pins)
    {
        var process = job.ObservedIdentity is { } identity && current.TryGetValue(identity, out var matched) ? matched : null;
        return new(job, job.Id.Label, UiText.Get(job.ReportedPid is null ? "Not running" : "Running"),
            job.ReportedPid?.ToString(CultureInfo.InvariantCulture) ?? "—", ExitText(job.LastExitStatus),
            process is null ? "—" : process.Name)
        {
            WorkerMetrics = RowWorkerMetrics(job, workers, includeWorkers),
            Pinned = pins?.Contains(SavedLaunchdPin.From(job.Id)) == true, Process = process
        };
    }

    private static LaunchdMetrics? RowWorkerMetrics(LaunchdJob job, LaunchdWorkers.Index? workers, bool includeWorkers) =>
        !includeWorkers ? null : workers is null ? new(null, null, null, 0, false) : LaunchdMetrics.Sum(workers.Build(job));

    private static bool MatchesSearch(LaunchdRow row, string query, bool pinnedOnly) =>
        (!pinnedOnly || row.Pinned) && (query.StartsWith("path:", StringComparison.OrdinalIgnoreCase)
            ? row.Process?.ImagePath == query[5..]
            : query.Length == 0 || row.Label.Contains(query, StringComparison.OrdinalIgnoreCase) ||
              row.Pid.Contains(query, StringComparison.Ordinal) || row.ProcessName.Contains(query, StringComparison.OrdinalIgnoreCase));

    private static double? SortValue(LaunchdRow row, int sort) => sort switch
    { 1 => row.Job.ReportedPid is not null ? 0 : 1, 2 => row.Job.ReportedPid, 3 => row.CpuValue,
      4 => row.ResidentValue, 5 => row.IoValue, _ => 0 };

    private static int CompareRows(LaunchdRow a, LaunchdRow b, int sort) => sort == 0
        ? StringComparer.Ordinal.Compare(a.Label, b.Label) : Nullable.Compare(SortValue(a, sort), SortValue(b, sort));

    private static IOrderedEnumerable<LaunchdRow> SortRows(IEnumerable<LaunchdRow> rows, int sort, bool ascending) =>
        rows.OrderBy(row => SortValue(row, sort) is null).ThenBy(row => row,
            Comparer<LaunchdRow>.Create((a, b) => ascending ? CompareRows(a, b, sort) : CompareRows(b, a, sort)))
            .ThenBy(row => row.Label, StringComparer.Ordinal);

    private static LaunchdRow[] LimitRows(IEnumerable<LaunchdRow> sorted, int limit)
    {
        var maximum = TablePresentation.NormalizeLimit(limit);
        var pinned = new List<LaunchdRow>();
        var unpinned = new List<LaunchdRow>();
        // Enumerate once: the source builds rows, worker metrics and the sorted ranking.
        // Keep scanning after the limit so lower-ranked pins remain visible.
        foreach (var row in sorted.ToArray())
            if (row.Pinned) pinned.Add(row);
            else if (maximum == 0 || unpinned.Count < maximum) unpinned.Add(row);
        pinned.AddRange(unpinned);
        return pinned.ToArray();
    }

    private static void AddTrails(LaunchdRow[] shown, IReadOnlyList<MonitorSample>? history, MonitorSample? live,
        LaunchdSnapshot? snapshot, int sort, bool includeWorkers, Func<long, LaunchdSnapshot?>? inventoryAt)
    {
        if (history is null || history.Count == 0 || shown.Length == 0) return;
        var instants = TrailInstants(history);
        // Only index visible, verified lifetimes. Several jobs may refer to the same process.
        var trails = new Dictionary<ProcessLifetimeIdentity, double?[]>();
        foreach (var row in shown)
            if (row.Process is { } process && !trails.ContainsKey(process.Identity))
                trails.Add(process.Identity, new double?[instants.Count]);
        PopulateTrails(trails, instants, live, snapshot, sort, includeWorkers, inventoryAt);
        var maximumTrail = sort is 4 or 5 ? Math.Max(1, trails.Values.SelectMany(values => values).Max() ?? 1) : 100;
        foreach (var row in shown)
            row.Trail = new(row.Process is { } process ? trails[process.Identity] : [], maximumTrail);
    }

    private static List<MonitorSample?> TrailInstants(IReadOnlyList<MonitorSample> history)
    {
        var instants = new List<MonitorSample?>();
        long previous = 0;
        foreach (var sample in history)
        {
            if (previous != 0 && (sample.MonotonicTimestamp - previous) / (double)System.Diagnostics.Stopwatch.Frequency > 2.5)
                instants.Add(null);
            instants.Add(sample);
            previous = sample.MonotonicTimestamp;
        }
        return instants;
    }

    private static void PopulateTrails(Dictionary<ProcessLifetimeIdentity, double?[]> trails, IReadOnlyList<MonitorSample?> instants,
        MonitorSample? live, LaunchdSnapshot? snapshot, int sort, bool includeWorkers, Func<long, LaunchdSnapshot?>? inventoryAt)
    {
        // PID is only a prefilter: association still requires the complete lifetime below.
        var visiblePids = live is not null && trails.Count < live.Processes.Count / 4
            ? trails.Keys.Select(identity => identity.ProcessId).ToHashSet() : null;
        var requestedRoots = includeWorkers ? trails.Keys.ToHashSet() : null;
        if (trails.Count == 0) return;
        for (var instant = 0; instant < instants.Count; instant++)
        {
            if (instants[instant] is not { } sample || (sample.IsGap && sort != 4)) continue;
            if (includeWorkers)
                PopulateWorkerTrail(trails, sample, snapshot, live, requestedRoots, sort, instant, inventoryAt);
            else PopulateProcessTrail(trails, sample, visiblePids, sort, instant);
        }
    }

    private static void PopulateWorkerTrail(Dictionary<ProcessLifetimeIdentity, double?[]> trails, MonitorSample sample,
        LaunchdSnapshot? snapshot, MonitorSample? live, IReadOnlySet<ProcessLifetimeIdentity>? requestedRoots,
        int sort, int instant, Func<long, LaunchdSnapshot?>? inventoryAt)
    {
        // Use inventory observed at this instant, never today's roots projected into older samples.
        var observed = inventoryAt?.Invoke(sample.MonotonicTimestamp) ??
            (sample.MonotonicTimestamp == live?.MonotonicTimestamp ? snapshot : null);
        if (observed is null || observed.Context != snapshot?.Context) return;
        var index = new LaunchdWorkers.Index(observed, sample, requestedRoots);
        foreach (var job in observed.Jobs)
            if (job.ObservedIdentity is { } identity && trails.TryGetValue(identity, out var values))
            {
                var metrics = LaunchdMetrics.Sum(index.Build(job));
                values[instant] = sort switch { 4 => metrics.Resident, 5 => metrics.Io, _ => metrics.Cpu };
            }
    }

    private static void PopulateProcessTrail(Dictionary<ProcessLifetimeIdentity, double?[]> trails, MonitorSample sample,
        IReadOnlySet<int>? visiblePids, int sort, int instant)
    {
        foreach (var process in sample.Processes)
            if ((visiblePids is null || visiblePids.Contains(process.ProcessId)) && trails.TryGetValue(process.Identity, out var values))
                values[instant] = sort switch
                { 4 => process.WorkingSetBytes, 5 => process.IoBytesPerSecond, _ => process.ObservedCpuPercent };
    }

    public static string Details(LaunchdJob job, DateTimeOffset observedAt, MonitorSample? live, bool fresh, bool stale)
    {
        var text = new StringBuilder();
        text.AppendLine(job.Id.Label).AppendLine(Context(job.Id.Context))
            .AppendLine(UiText.Interpolate($"Observed: {observedAt:yyyy-MM-dd HH:mm:ss zzz}{(stale ? UiText.Get(" · STALE inventory") : "")}"))
            .AppendLine(job.ReportedPid is null ? UiText.Get("State: Not running (no PID reported)") : UiText.Interpolate($"State: Running at observation · PID {job.ReportedPid}"))
            .AppendLine(UiText.Interpolate($"Last termination: {ExitText(job.LastExitStatus)}"))
            .AppendLine(UiText.Get("The last exit status is not current health. Not running does not mean disabled."))
            .AppendLine(UiText.Get("Loaded jobs in this context only; disabled state and other domains are not inventoried. Worker trees show observed descendants only."));
        var process = Match(job, live, fresh && !stale);
        if (process is null) text.AppendLine(UiText.Get("\nProcess details unavailable: no fresh matching lifetime. No PID-only association is used."));
        else
        {
            text.AppendLine(UiText.Get("\nMatched observed process (the job may change after observation):"))
                .AppendLine(UiText.Interpolate($"{process.Name} · PID {process.ProcessId}"))
                .AppendLine(UiText.Interpolate($"Started: {process.StartedAtUtc?.ToString("O") ?? UiText.Get("unavailable")}"))
                .AppendLine(UiText.Interpolate($"Identity: {process.LifetimeDomain} · {process.CreationTicks}"))
                .AppendLine(UiText.Interpolate($"Executable: {(process.ImagePath.Length == 0 ? UiText.Get("unavailable") : process.ImagePath)}"));
        }
        return text.ToString();
    }
}

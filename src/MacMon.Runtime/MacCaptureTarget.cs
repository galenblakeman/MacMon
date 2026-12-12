using System.Globalization;
using MonCore.Headless;
using MonCore.Monitoring;

namespace MacMon.Runtime;

/// <summary>One recording/watch target. Process lifetimes and resolved app paths never transfer to a new target.</summary>
internal sealed class MacCaptureTarget(MacRecordingOptions options)
{
    private ProcessLifetimeIdentity? _process;
    private bool _processBound;
    private Guid? _jobContext = options.ExpectedJobContext;
    private string? _application = options.Target is { } path && Path.IsPathFullyQualified(path) ? path : null;
    internal ProcessLifetimeIdentity? SelectedProcess { get; private set; }
    internal string? CapturedTarget => _application ?? options.Target;
    internal string? Status { get; private set; }
    internal bool Targeted => MacIncidentMetric.IsTargeted(options.SelectedMetric());

    internal (double? Value, string Identity) Evaluate(PublishedFrame frame, MacJobs? jobs)
    {
        var metric = options.SelectedMetric();
        if (!Targeted) return (CaptureRules.Value(metric, frame.Frame.Full), "");
        if (frame.Frame.Full.CompactedProcesses > 0)
        {
            if (metric == CaptureMetric.Process && !_processBound) { _processBound = true; Status = "notObserved"; }
            return (null, "unavailable");
        }
        ProcessUsage[] members;
        if (metric == CaptureMetric.Process)
        {
            var pid = int.Parse(options.Target!, CultureInfo.InvariantCulture);
            if (!_processBound)
            {
                _processBound = true;
                var candidates = frame.Frame.Full.Processes.Where(p => p.ProcessId == pid).ToArray();
                var actual = candidates.Length == 1 && MacIncidentMetric.ValidIdentity(candidates[0]) ? candidates[0].Identity : (ProcessLifetimeIdentity?)null;
                var expected = MacMonitor.Identity(pid, options.ExpectedStartToken, options.ExpectedDomain);
                Status = actual is null ? "notObserved" : expected.HasValue && expected != actual ? "identityMismatch" : null;
                _process = Status is null ? actual : null;
            }
            SelectedProcess = _process;
            members = frame.Frame.Full.Processes.Where(p => p.Identity == _process).ToArray();
        }
        else if (MacIncidentMetric.IsApplication(metric))
        {
            if (_application is null)
            {
                var candidates = frame.Frame.Full.Processes.Where(p => MacIncidentMetric.ApplicationMatch(p, options.Target!)).ToArray();
                var paths = candidates.Select(p => p.ImagePath).Distinct(StringComparer.Ordinal).ToArray();
                // A public name must identify one executable; never combine unrelated executables with the same name.
                if (paths.Length == 1 && Path.IsPathFullyQualified(paths[0]) && MacText.Safe(paths[0]) == paths[0]) _application = paths[0];
            }
            members = _application is null ? [] : frame.Frame.Full.Processes.Where(p => MacIncidentMetric.ApplicationMatch(p, _application)).ToArray();
            SelectedProcess = null;
        }
        else
        {
            var age = jobs is null ? double.PositiveInfinity : (frame.Frame.Full.Timestamp - jobs.ObservedAtUtc).TotalSeconds;
            if (jobs is { Available: true, Truncated: false, ContextToken: { } context } && age is >= 0 and < 15)
            {
                _jobContext ??= context;
                var matches = jobs.Jobs.Where(j => j.Label == options.Target).Take(2).ToArray();
                var job = _jobContext == context && matches.Length == 1 ? matches[0] : null;
                SelectedProcess = job?.Identity is { Domain: "UnixMicroseconds" } id && job.Pid == id.Pid &&
                    jobs.Jobs.Count(j => j.Pid == id.Pid) == 1 && long.TryParse(id.StartToken, NumberStyles.None, CultureInfo.InvariantCulture, out var start) && start > 0
                    ? new(id.Pid, start, ProcessLifetimeDomain.UnixMicroseconds) : null;
            }
            else SelectedProcess = null;
            members = frame.Frame.Full.Processes.Where(p => p.Identity == SelectedProcess).ToArray();
        }
        var identity = MacIncidentMetric.IsApplication(metric) ? _application ?? "unavailable" :
            $"{_jobContext}:{SelectedProcess?.ToString() ?? "unavailable"}";
        if (MacIncidentMetric.IsNetwork(metric)) identity += $"|{frame.Frame.ObservedNetwork?.ObservationSessionId}";
        return (MacIncidentMetric.TargetValue(metric, members, frame.Frame.ObservedNetwork), identity);
    }
}

public static class MacIncidentMetric
{
    // Desktop captures keep a general chart selection separately from the triggering measurement.
    internal static CaptureMetric SavedMetric(IncidentRecording recording) =>
        new MacRecordingOptions("saved.mmincident", Metric: (recording.Trigger?.Metric ?? recording.Metric).ToString()).SelectedMetric();

    public static bool IsApplication(CaptureMetric metric) => metric is CaptureMetric.ApplicationCpu or CaptureMetric.ApplicationMemory or CaptureMetric.ApplicationNetwork;
    public static bool IsJob(CaptureMetric metric) => metric is CaptureMetric.ServiceCpu or CaptureMetric.ServiceMemory or CaptureMetric.ServiceNetwork;
    public static bool IsTargeted(CaptureMetric metric) => metric == CaptureMetric.Process || IsApplication(metric) || IsJob(metric);
    public static bool IsMemory(CaptureMetric metric) => metric is CaptureMetric.ApplicationMemory or CaptureMetric.ServiceMemory;
    public static bool IsNetwork(CaptureMetric metric) => metric is CaptureMetric.ApplicationNetwork or CaptureMetric.ServiceNetwork;
    internal static bool ValidIdentity(ProcessUsage process) => process.ProcessId > 0 && process.CreationTicks > 0 && process.LifetimeDomain == ProcessLifetimeDomain.UnixMicroseconds;

    internal static double? TargetValue(CaptureMetric metric, ProcessUsage[] members, ProcessNetworkFrame? network)
    {
        if (members.Length == 0 || members.Any(p => !ValidIdentity(p)) || members.Select(p => p.Identity).Distinct().Count() != members.Length) return null;
        if (IsMemory(metric)) return members.All(p => p.WorkingSetBytes.HasValue) ? members.Sum(p => (double)p.WorkingSetBytes!.Value) / (1024 * 1024) : null;
        if (!IsNetwork(metric)) return members.All(p => p.ObservedCpuPercent is { } cpu && double.IsFinite(cpu) && cpu >= 0)
            ? members.Sum(p => p.ObservedCpuPercent!.Value) : null;
        if (network is null || network.ObservationSessionId == Guid.Empty ||
            (network.Quality & ~(ProcessNetworkQuality.Provisional | ProcessNetworkQuality.Incomplete)) != 0) return null;
        double receive = 0, send = 0;
        foreach (var member in members)
        {
            var readings = network.Processes.Where(p => p.Identity == member.Identity && p.ImagePath == member.ImagePath && p.IsCurrent != false).ToArray();
            if (readings.Length != 1 || readings[0].ReceiveBytesPerSecond is not { } rx || readings[0].SendBytesPerSecond is not { } tx ||
                !double.IsFinite(rx) || !double.IsFinite(tx) || rx < 0 || tx < 0) return null;
            receive += rx; send += tx;
        }
        var value = Math.Max(receive, send) * 8 / 1_000_000;
        return double.IsFinite(value) ? value : null;
    }

    public static bool ApplicationMatch(ProcessUsage process, string target) => Path.IsPathFullyQualified(target)
        ? process.ImagePath == target || target.EndsWith(".app", StringComparison.Ordinal) && process.ImagePath.StartsWith(target + "/Contents/MacOS/", StringComparison.Ordinal)
        : process.Name.Equals(target, StringComparison.Ordinal) || process.AppName.Equals(target, StringComparison.Ordinal);
    public static double? Value(CaptureMetric metric, MonitorSample sample, IncidentTrigger? trigger, ProcessNetworkFrame? network = null)
    {
        if (sample.IsGap) return null;
        if (!IsTargeted(metric)) return CaptureRules.Value(metric, sample);
        if (sample.CompactedProcesses > 0) return null;
        var members = IsApplication(metric) && trigger is not null ? sample.Processes.Where(p => ApplicationMatch(p, trigger.Target)).ToArray()
            : sample.Processes.Where(p => p.Identity == trigger?.Process).ToArray();
        return TargetValue(metric, members, network);
    }
    public static MonitorSample? Peak(IReadOnlyList<MonitorSample> samples, CaptureMetric metric, IncidentTrigger? trigger, IReadOnlyDictionary<SampleKey, ProcessNetworkFrame>? networks = null) =>
        samples.Select((sample, index) => (sample, index, value: Value(metric, sample, trigger, networks?.GetValueOrDefault(SampleKey.Of(sample))))).Where(row => row.value is { } v && double.IsFinite(v))
            .OrderByDescending(row => row.value).ThenByDescending(row => row.index).Select(row => row.sample).FirstOrDefault();
    public static (IncidentTimeline.Reading Before, IncidentTimeline.Reading During, IncidentTimeline.Reading After) Compare(
        IReadOnlyList<MonitorSample> samples, MonitorSample selected, CaptureMetric metric, IncidentTrigger? trigger, long frequency, IReadOnlyDictionary<SampleKey, ProcessNetworkFrame>? networks = null)
    {
        var windows = new List<double>[] { [], [], [] };
        foreach (var sample in samples)
        {
            var offset = (sample.MonotonicTimestamp - selected.MonotonicTimestamp) / (double)frequency;
            if (offset is < -15 or >= 15 || Value(metric, sample, trigger, networks?.GetValueOrDefault(SampleKey.Of(sample))) is not { } value || !double.IsFinite(value)) continue;
            windows[offset < -5 ? 0 : offset < 5 ? 1 : 2].Add(value);
        }
        var rows = windows.Select(window => new IncidentTimeline.Reading(window.Count == 0 ? null : window.Average(), window.Count)).ToArray();
        return (rows[0], rows[1], rows[2]);
    }
    public static string Unit(CaptureMetric metric) => metric switch
    {
        CaptureMetric.Process or CaptureMetric.ApplicationCpu or CaptureMetric.ServiceCpu or CaptureMetric.Cpu => "percentOfMachineCapacity",
        CaptureMetric.ApplicationMemory or CaptureMetric.ServiceMemory => "residentMiB",
        CaptureMetric.ApplicationNetwork or CaptureMetric.ServiceNetwork or CaptureMetric.Network => "megabitsPerSecond",
        CaptureMetric.Memory => "percentPhysicalMemoryUsed", CaptureMetric.Gpu => "percentOfDeviceUtilization",
        CaptureMetric.PrimaryDisk or CaptureMetric.SecondaryDisk => "percentEstimatedIoActivity",
        _ when CaptureRules.IsDiskLatency(metric) => "milliseconds",
        _ when ThermalMetrics.IsTemperature(metric) => "celsius", _ => "indicator"
    };
    public static CaptureMetric ResourceMetric(CaptureMetric metric) => IsMemory(metric) ? CaptureMetric.Memory : IsNetwork(metric) ? CaptureMetric.Network : IsTargeted(metric) ? CaptureMetric.Cpu : metric;
    public static string Name(CaptureMetric metric) => metric switch
    {
        CaptureMetric.Process => "ProcessCpu", CaptureMetric.ServiceCpu => "JobCpu",
        CaptureMetric.ServiceMemory => "JobMemory", CaptureMetric.ServiceNetwork => "JobNetwork", _ => metric.ToString()
    };
}

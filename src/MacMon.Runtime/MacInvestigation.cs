using MonCore.Monitoring;

namespace MacMon.Runtime;

public sealed record MacInvestigation(string Source, string Metric, int SelectedIndex, DateTimeOffset SelectedUtc,
    double? SelectedValue, DateTimeOffset? PeakUtc, double? Peak, int Observations, int Gaps,
    IncidentTimeline.Reading Before, IncidentTimeline.Reading During, IncidentTimeline.Reading After,
    IReadOnlyList<MacProcess> Processes, IReadOnlyList<MacProcess> Started, IReadOnlyList<MacProcess> Stopped)
{
    public string ResourceUnit { get; init; } = "";
    public string ContributorUnit { get; init; } = "";
    public IReadOnlyList<MacIncidentContributor> Contributors { get; init; } = [];
    public IReadOnlyList<MacIncidentProcessChange> ProcessChanges { get; init; } = [];
    public IReadOnlyList<MacMappedIncidentEvent> Events { get; init; } = [];
    public IReadOnlyList<MacEvidenceCoverage> Coverage { get; init; } = [];
    public bool EventsLimited { get; init; }
    public MacInvestigationTrigger? Trigger { get; init; }
}
public sealed record MacIncidentContributor(MacProcess Process, double Value);
public sealed record MacIncidentProcessChange(MacProcess Process, IncidentTimeline.Reading Before, IncidentTimeline.Reading During, IncidentTimeline.Reading After)
{ public double? Change => During.Average - Before.Average; }
public sealed record MacMappedIncidentEvent(MacHistoricalEvent Event, int? ObservationIndex, bool Approximate, MacIdentity? LinkedProcess);
public sealed record MacInvestigationTrigger(string Metric, double Threshold, int HoldSeconds, double Value, string Unit, MacIdentity? Process);

public sealed partial class MacArchives
{
    private static MonitorSample[] EventMappingSamples(MonitorSample[] samples, long frequency)
    {
        var first = samples[0].MonotonicTimestamp;
        return samples.Select(sample => sample with { MonotonicTimestamp = checked(System.Diagnostics.Stopwatch.Frequency + (long)((sample.MonotonicTimestamp - first) / (double)frequency * System.Diagnostics.Stopwatch.Frequency)) }).ToArray();
    }

    public Task<MacResult> InvestigateAsync(string? filePath, string source, string? metric, DateTimeOffset? atUtc,
        int? index, bool peak, CancellationToken token)
    {
        if (source is not ("history" or "incident") || atUtc.HasValue && index.HasValue || peak && (atUtc.HasValue || index.HasValue) || index < 0)
            throw new ArgumentException("Choose one timestamp, index or peak.");
        var path = source == "incident" ? IncidentPath(filePath ?? throw new ArgumentException("An incident is required.")) : HistoryPath(filePath);
        var requestedMetric = metric is null ? (CaptureMetric?)null : new MacRecordingOptions(path, Metric: metric).SelectedMetric();
        return ReadAsync(() =>
        {
            token.ThrowIfCancellationRequested();
            IReadOnlyDictionary<SampleKey, ProcessNetworkFrame> networks = new Dictionary<SampleKey, ProcessNetworkFrame>();
            IncidentEventResult events = IncidentEventResult.Unknown;
            ProcessUsage[] owners = [];
            MonitorSample[] samples; var selected = -1; IncidentTrigger? trigger = null; var frequency = System.Diagnostics.Stopwatch.Frequency; var selectedMetric = requestedMetric ?? CaptureMetric.Cpu;
            if (source == "incident")
            {
                var incident = IncidentRecording.Load(path); RequireMacRecording(incident);
                events = incident.WindowsEvents; owners = incident.Observations.SelectMany(o => o.Owners).ToArray();
                trigger = incident.Trigger; frequency = incident.Frequency; selectedMetric = requestedMetric ?? (incident.Trigger is { } scoped && MacIncidentMetric.IsTargeted(scoped.Metric) ? scoped.Metric : incident.Metric);
                samples = incident.Observations.Select(frame => frame.Sample).ToArray(); selected = incident.SelectedIndex;
                networks = incident.Observations.Where(frame => frame.Network is not null).ToDictionary(frame => SampleKey.Of(frame.Sample), frame => frame.Network!);
            }
            else { var archive = ReadHistory(path, token).Archive; frequency = archive.Frequency; samples = archive.Entries.Select(entry => entry.Sample).ToArray(); }
            if (samples.Length == 0) return Task.FromResult(Historical("notObserved", gap: true));
            if (index is { } requested) { if (requested >= samples.Length) throw new ArgumentException("Index is outside retained observations."); selected = requested; }
            else if (atUtc is { } at)
            {
                selected = Enumerable.Range(0, samples.Length).OrderBy(i => (samples[i].Timestamp - at).Duration()).First();
                if ((samples[selected].Timestamp - at).Duration() > TimeSpan.FromSeconds(2)) return Task.FromResult(Historical("notObserved", gap: true));
            }
            var maximum = MacIncidentMetric.Peak(samples, selectedMetric, trigger, networks);
            if (peak || selected < 0 || requestedMetric is not null && atUtc is null && index is null) selected = maximum is null ? -1 : Array.IndexOf(samples, maximum);
            if (selected < 0) return Task.FromResult(Historical("notObserved", gap: true));
            var sample = samples[selected]; var windows = MacIncidentMetric.Compare(samples, sample, selectedMetric, trigger, frequency, networks);
            var changes = IncidentTimeline.Changes(selected == 0 ? null : samples[selected - 1], sample);
            var processes = Rank(sample.Processes, "cpu").Take(200).Select(MacProcess.From).ToArray();
            var data = new MacInvestigation(source, MacIncidentMetric.Name(selectedMetric), selected, sample.Timestamp.ToUniversalTime(), sample.IsGap ? null : MacIncidentMetric.Value(selectedMetric, sample, trigger, networks.GetValueOrDefault(SampleKey.Of(sample))),
                maximum?.Timestamp.ToUniversalTime(), maximum is null || maximum.IsGap ? null : MacIncidentMetric.Value(selectedMetric, maximum, trigger, networks.GetValueOrDefault(SampleKey.Of(maximum))), samples.Length, samples.Count(s => s.IsGap),
                windows.Before, windows.During, windows.After, processes, changes?.Started.Select(MacProcess.From).ToArray() ?? [], changes?.Stopped.Select(MacProcess.From).ToArray() ?? [])
            {
                ResourceUnit = MacIncidentMetric.Unit(selectedMetric), ContributorUnit = ContributionUnit(selectedMetric),
                Contributors = ContributionRows(sample, selectedMetric, trigger, networks.GetValueOrDefault(SampleKey.Of(sample)))
                    .Where(row => row.Value.HasValue).OrderByDescending(row => row.Value).ThenBy(row => row.Process.ProcessId).Take(10)
                    .Select(row => new MacIncidentContributor(MacProcess.From(row.Process), row.Value!.Value)).ToArray(),
                ProcessChanges = ProcessWindows(samples, sample, selectedMetric, trigger, frequency, networks),
                Events = IncidentEventMapper.Map(events, EventMappingSamples(samples, frequency), owners).Take(500).Select(mapping =>
                    MacEvidence.Project(mapping.Event) is { } item ? new MacMappedIncidentEvent(item, mapping.ObservationIndex, mapping.Approximate,
                        mapping.LinkedProcess is { LifetimeDomain: ProcessLifetimeDomain.UnixMicroseconds } linked ? MacIdentity.From(linked.Identity) : null) : null)
                    .Where(item => item is not null).Cast<MacMappedIncidentEvent>().ToArray(),
                Coverage = events.Coverage.Select(row => new MacEvidenceCoverage(row.Log == "Application" ? "diagnosticReports" : row.Log == "System" ? "unifiedLog" : "unknown", row.Status.ToString())).ToArray(),
                EventsLimited = events.LimitReached || events.Events.Count > 500,
                Trigger = trigger is null ? null : new(MacIncidentMetric.Name(trigger.Metric), trigger.Threshold, trigger.HoldSeconds, trigger.Value,
                    MacIncidentMetric.IsTargeted(trigger.Metric) && !MacIncidentMetric.IsMemory(trigger.Metric) && !MacIncidentMetric.IsNetwork(trigger.Metric) ? "percentOfOneCore" : MacIncidentMetric.Unit(trigger.Metric),
                    trigger.Process is { Domain: ProcessLifetimeDomain.UnixMicroseconds } identity ? MacIdentity.From(identity) : null)
            };
            return Task.FromResult(Historical("ok", data, 1, sample.Processes.Count > 200, sample.IsGap));
        }, token);
    }
}

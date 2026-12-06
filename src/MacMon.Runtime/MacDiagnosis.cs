using MonCore.Monitoring;

namespace MacMon.Runtime;

public sealed partial class MacMonitor
{
    private readonly SemaphoreSlim _diagnosisSlot = new(1, 1);

    public async Task<MacResult> DiagnoseAsync(string symptom, DateTimeOffset? incidentUtc, string application,
        bool includeNames, string? historyPath, string? incidentPath, CancellationToken token)
    {
        if (symptom is not ("slow" or "freeze" or "crash") || historyPath is not null && (incidentPath is not null || incidentUtc is null))
            throw new ArgumentException("Use slow, freeze or crash; a history file requires an incident time and cannot be combined with an incident file.");
        MacEvidence.ValidateApplication(application);
        if (incidentUtc is { } stamp && (stamp < DateTimeOffset.MinValue.AddMinutes(1) || stamp > Runtime.UtcNow))
            throw new ArgumentException("Incident time must be in the past and permit an evidence window.");
        var history = historyPath is not null || incidentUtc is not null && incidentPath is null ? Archives.HistoryPath(historyPath) : null;
        var incident = incidentPath is not null ? Archives.IncidentPath(incidentPath) : null;
        token.ThrowIfCancellationRequested();
        if (!await _diagnosisSlot.WaitAsync(0, token)) return new(null, null, "busy", Historical: true);
        try
        {
            if (history is not null || incident is not null)
                return await Archives.ReadAsync(async () =>
                {
                    MonitorSample[] samples; IncidentEventResult? savedEvents = null; string source; DateTimeOffset center;
                    var coverage = new List<MacEvidenceCoverage>();
                    if (incident is not null)
                    {
                        var recording = IncidentRecording.Load(incident);
                        token.ThrowIfCancellationRequested();
                        MacArchives.RequireMacRecording(recording);
                        if (recording.SelectedIndex < 0) return new(null, null, "notObserved", Historical: true, Freshness: "historical", IsGap: true);
                        center = incidentUtc ?? recording.Observations[recording.SelectedIndex].Sample.Timestamp;
                        samples = recording.Observations.Select(frame => frame.Sample).ToArray();
                        savedEvents = recording.WindowsEvents; source = "savedIncident";
                        // An explicit saved selection disambiguates repeated wall times; only its contiguous clock segment is used.
                        samples = SelectSegment(samples, center, incidentUtc is null ? recording.SelectedIndex : null,
                            recording.Frequency, null, out var ambiguous);
                        coverage.Add(new(source, ambiguous ? "ambiguous" : samples.Length > 0 ? "observed" : "notObserved"));
                    }
                    else
                    {
                        center = incidentUtc!.Value; source = "savedHistory";
                        try
                        {
                            var saved = MacArchives.ReadHistory(history!, token);
                            samples = SelectSegment(saved.Archive.Entries.Select(entry => entry.Sample).ToArray(), center, null,
                                saved.Archive.Frequency, saved.Archive.Entries.Select(entry => entry.BootId).ToArray(), out var ambiguous);
                            coverage.Add(new(source, ambiguous ? "ambiguous" : samples.Length > 0 ? "observed" : "notObserved"));
                            coverage.Add(new("investigationSidecar", saved.InvestigationStatus));
                        }
                        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or NotSupportedException or OverflowException)
                        { samples = []; coverage.Add(new(source, "unavailable")); }
                    }
                    if (center < DateTimeOffset.MinValue.AddMinutes(1) || center > DateTimeOffset.MaxValue.AddMinutes(-1))
                        throw new ArgumentException("Invalid evidence time.");
                    var start = center.AddSeconds(-15); var end = center.AddSeconds(15);
                    MacResult events;
                    if (savedEvents is not null)
                        events = MacEvidence.Result(savedEvents, start, end, application, 0, 100, includeNames);
                    else events = await Evidence.EventsAsync(start, end, application, 0, 100, includeNames, token);
                    return DiagnosisResult(symptom, source, start, end, samples, events, coverage, application, includeNames);
                }, token);

            if (symptom == "crash" || symptom == "freeze" && application.Length > 0)
            {
                var end = Runtime.UtcNow; var start = end.AddHours(-24);
                var events = await Evidence.EventsAsync(start, end, application, 0, 100, includeNames, token);
                return DiagnosisResult(symptom, "nativeEvents", start, end, [], events,
                    [new("performance", "notRequested")], application, includeNames);
            }

            if (!await _samplingSlots.WaitAsync(0, token)) return new(null, null, "busy", Historical: true);
            try
            {
                await using var lease = await Runtime.AcquireAsync(token);
                var first = await Runtime.CurrentAsync(token);
                if (first is null || !Runtime.IsFresh(first)) return new(first, null, "unavailable");
                await Task.Delay(TimeSpan.FromSeconds(5), token);
                var latest = await Runtime.CurrentAsync(token);
                var frames = Runtime.ReadAfter(first.Sequence).Select(frame => frame.Frame.Full).ToArray();
                var end = latest?.Frame.Full.Timestamp ?? first.Frame.Full.Timestamp.AddSeconds(5);
                var events = symptom == "freeze"
                    ? await Evidence.EventsAsync(first.Frame.Full.Timestamp, end, application, 0, 100, includeNames, token)
                    : new MacResult(null, null, "notRequested", Historical: true);
                return DiagnosisResult(symptom, "liveSampling", first.Frame.Full.Timestamp, end, frames, events,
                    [new("liveSampling", frames.Length > 0 ? "observed" : "notObserved")], application, includeNames);
            }
            finally { _samplingSlots.Release(); }
        }
        finally { _diagnosisSlot.Release(); }
    }

    internal static MonitorSample[] SelectSegment(MonitorSample[] samples, DateTimeOffset center, int? selected,
        long frequency, string?[]? boots, out bool ambiguous)
    {
        var segments = new List<List<(MonitorSample Sample, int Index)>>();
        for (var i = 0; i < samples.Length; i++)
        {
            var current = samples[i];
            var split = i == 0 || boots is not null && (boots[i] is null || boots[i] != boots[i - 1]);
            if (i > 0)
            {
                var wall = (current.Timestamp - samples[i - 1].Timestamp).TotalSeconds;
                var elapsed = current.MonotonicTimestamp == 0 && samples[i - 1].MonotonicTimestamp == 0 ? wall
                    : (current.MonotonicTimestamp - samples[i - 1].MonotonicTimestamp) / (double)frequency;
                split |= wall <= 0 || elapsed <= 0 || Math.Abs(wall - elapsed) > 1;
            }
            if (split) segments.Add([]);
            segments[^1].Add((current, i));
        }
        var matching = segments.Where(segment => selected.HasValue ? segment.Any(item => item.Index == selected.Value) :
            segment[0].Sample.Timestamp <= center && segment[^1].Sample.Timestamp >= center).ToArray();
        ambiguous = matching.Length > 1;
        return matching.Length != 1 ? [] : matching[0].Select(item => item.Sample)
            .Where(sample => sample.Timestamp >= center.AddSeconds(-15) && sample.Timestamp < center.AddSeconds(15)).ToArray();
    }

    private static MacResult DiagnosisResult(string symptom, string source, DateTimeOffset start, DateTimeOffset end,
        MonitorSample[] samples, MacResult eventResult, IReadOnlyList<MacEvidenceCoverage> resourceCoverage,
        string application, bool includeNames)
    {
        var events = eventResult.Data as MacHistoricalEvents;
        var data = MacDiagnosisAnalysis.Analyze(symptom, source, start, end, samples, events, resourceCoverage,
            application, includeNames);
        var anyEvidence = data.Measurements.Any(row => row.ObservedSeconds > 0) || data.Events.Count > 0;
        return new(null, data, anyEvidence ? "ok" : "unavailable", data.Measurements.Count + data.Events.Count,
            eventResult.Truncated, Historical: true, Freshness: source == "liveSampling" ? "recentObservation" : "historical",
            IsGap: samples.Length == 0 || samples.Any(sample => sample.IsGap) || data.Measurements.Any(row => row.Coverage < 1));
    }
}

internal static class MacDiagnosisAnalysis
{
    internal static MacDiagnosis Analyze(string symptom, string source, DateTimeOffset start, DateTimeOffset end,
        MonitorSample[] samples, MacHistoricalEvents? events, IReadOnlyList<MacEvidenceCoverage> coverage,
        string application, bool includeNames)
    {
        var seconds = Math.Max(0, (end - start).TotalSeconds);
        var valid = samples.Where(sample => !sample.IsGap && sample.IntervalSeconds > 0 && sample.Timestamp >= start && sample.Timestamp <= end).ToArray();
        var metrics = new List<MacDiagnosisMeasurement>();
        Measure("cpu", "percentOfMachineCapacity", sample => sample.TotalCpuPercent);
        Measure("physicalMemoryUsed", "percent", sample => sample.Resources.TotalMemoryBytes is > 0 && sample.Resources.UsedMemoryBytes is { } used
            ? 100d * used / sample.Resources.TotalMemoryBytes.Value : null);
        Measure("gpu", "percentOfDeviceUtilization", sample => sample.Resources.GpuPercent);
        Measure("diskActivity", "percentEstimatedIoActivity", sample => sample.Resources.DiskActivePercent);
        Measure("cpuPerformanceLimited", "indicator", sample => sample.Resources.CpuPerformanceLimitPercent is { } limit ? limit < 100 ? 1 : 0 : null);
        Measure("cpuTemperature", "celsius", sample => sample.Resources.CpuTemperature?.Celsius);
        var findings = new List<MacDiagnosisFinding>();
        if (events?.Counts.Crashes > 0)
            findings.Add(new("crashReport", $"{events!.Counts.Crashes} native crash report(s) were observed in the requested interval.", "Inspect the matching report in Console's Crash Reports and compare the application version with the reproducible symptom."));
        if (events?.Counts.Hangs > 0)
            findings.Add(new("hangReport", $"{events!.Counts.Hangs} native hang report(s) were observed in the requested interval.", "Inspect the hang report in Console; for a recurring live hang, use Activity Monitor's Sample Process on the affected application."));
        if (metrics.Single(row => row.Metric == "cpu").Average is >= 90 && metrics[0].ObservedSeconds >= 2 && metrics[0].Coverage >= .5)
            findings.Add(new("cpuBusy", "Observed machine CPU averaged at least 90%; this is a triage signal, not a cause.", "Compare CPU consumers in Activity Monitor while reproducing the symptom; CPU here is normalized to total machine capacity."));
        if (metrics.Single(row => row.Metric == "cpuPerformanceLimited").Peak > 0)
            findings.Add(new("performanceLimited", "The native CPU performance-limit reading reported a limit.", "Compare the timing with thermal and power conditions; this reading alone does not establish overheating."));
        if (metrics.Single(row => row.Metric == "physicalMemoryUsed").Peak.HasValue)
            findings.Add(new("memoryContext", "Physical memory use is available; it does not establish memory pressure or swapping.", "Check Activity Monitor's Memory Pressure and Swap Used during the symptom."));
        if (metrics.Single(row => row.Metric == "diskActivity").Peak.HasValue)
            findings.Add(new("diskContext", "Disk activity is an estimate of I/O activity and does not establish storage latency.", "Compare the affected application's disk I/O during reproduction; aggregate activity cannot attribute I/O to a selected disk."));
        var hasPerformance = metrics.Any(row => row.ObservedSeconds > 0);
        var hasEvents = events?.Events.Count > 0;
        var signals = findings.Any(row => row.Code is "crashReport" or "hangReport" or "cpuBusy" or "performanceLimited");
        var verdict = signals ? "observedSignals" : hasPerformance || hasEvents ? "contextOnly" : "insufficientEvidence";
        if (!signals) findings.Add(new("nextEvidence", "The available evidence does not establish the reported symptom's cause.",
            symptom == "crash" ? "Check Console's Crash Reports for the affected time and application; report retention and access may be incomplete."
            : "Reproduce the symptom with Activity Monitor open and save a MacMon incident around the affected time."));
        var ranked = valid.SelectMany(sample => sample.Processes)
            .Where(process => application.Length == 0 || MacText.Safe(process.Name).Contains(application, StringComparison.OrdinalIgnoreCase))
            .GroupBy(process => (process.Identity, process.ImagePath)).Select(group => group.OrderByDescending(process => process.ObservedCpuPercent).First())
            .OrderByDescending(process => process.ObservedCpuPercent).Take(5).Select(MacProcess.From)
            .Select(process => includeNames ? process : process with { Name = "" }).ToArray();
        return new(symptom, verdict, source, start.ToUniversalTime(), end.ToUniversalTime(), samples.Length,
            samples.Count(sample => sample.IsGap), samples.Select(sample => sample.UnavailableProcesses).DefaultIfEmpty().Max(),
            [.. coverage, .. events?.Coverage ?? [new MacEvidenceCoverage("nativeEvents", "notAvailableOrNotRequested")],
                new("eventWindow", events is null ? "unavailableOrNotRequested" : events.SourceLimited ? "sourceLimited" :
                    events.NextOffset.HasValue ? "displayLimited" : "withinSourceCoverage")],
            metrics, events?.Counts ?? new(0, 0, 0, 0, 0), events?.Events ?? [], ranked, findings,
            "Triage only; temporal coincidence is not causation. Missing periods remain unobserved. Physical memory use is not memory pressure; estimated disk activity is not latency. No Windows event, commit/paging, ETW or per-process GPU assumptions are applied. Raw event text, paths, report identifiers and endpoints are omitted; process identities are historical evidence, not live action targets.");

        void Measure(string metric, string unit, Func<MonitorSample, double?> value)
        {
            var rows = valid.Select(sample => (Sample: sample, Value: value(sample)))
                .Where(row => row.Value.HasValue && double.IsFinite(row.Value.Value)).ToArray();
            // Clip intervals and never count overlapping wall-time intervals twice.
            double observed = 0, sum = 0; double? peak = null; DateTimeOffset cursor = start;
            foreach (var row in rows.OrderBy(row => row.Sample.Timestamp))
            {
                var left = row.Sample.Timestamp.AddSeconds(-row.Sample.IntervalSeconds);
                if (left < cursor) left = cursor;
                var weight = Math.Max(0, (row.Sample.Timestamp - left).TotalSeconds);
                if (weight <= 0) continue;
                observed += weight; sum += weight * row.Value!.Value; peak = Math.Max(peak ?? row.Value.Value, row.Value.Value); cursor = row.Sample.Timestamp;
            }
            metrics.Add(new(metric, unit, observed > 0 ? sum / observed : null,
                peak, observed,
                seconds > 0 ? Math.Clamp(observed / seconds, 0, 1) : 0));
        }
    }
}

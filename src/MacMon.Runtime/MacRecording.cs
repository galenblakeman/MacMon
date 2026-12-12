using MonCore.Monitoring;
using MonCore.Headless;

namespace MacMon.Runtime;

public sealed partial class MacMonitor
{
    public async Task<MacResult> RecordAsync(MacRecordingOptions request, CancellationToken token)
    {
        var options = request.Validated();
        if (options.Threshold.HasValue && ThermalMetrics.IsTemperature(options.SelectedMetric()) && !Options.Sensors)
            throw new ArgumentException("Temperature thresholds require --sensors and a readable selected channel.");
        if (MacIncidentMetric.IsNetwork(options.SelectedMetric()) && !Options.Traffic)
            throw new ArgumentException("Targeted network capture requires explicit host traffic opt-in.");
        if (!await _samplingSlots.WaitAsync(0, token)) return new(null, null, "busy", Historical: true);
        try
        {
            MacRecordingFiles.CheckDestination(options.OutputPath, options.Overwrite);
            MacRecordingFiles.CheckDestination(options.OutputPath + MacCliEvidence.Suffix, options.Overwrite);
            using var destination = MacRecordingFiles.Lock(options.OutputPath + ".record.lock");
            var revision = MacRecordingFiles.Revision(options.OutputPath);
            await using var lease = await Runtime.AcquireAsync(token);
            var initial = await Runtime.CurrentAsync(token);
            if (initial is null || !Runtime.IsFresh(initial)) return new(null, null, "unavailable", Historical: true);
            var buffer = new MacIncidentBuffer(options); var target = new MacCaptureTarget(options); var evidence = new MacCliEvidenceBuffer();
            MacJobs? jobs = null, previousJobs = null; var lastJobs = 0L;
            async Task Observe(PublishedFrame frame)
            {
                // A completed poll can be newer than the frame that caused it. Keep the
                // previous fresh inventory for that frame rather than introducing a gap
                // at every refresh (which would make holds longer than five seconds impossible).
                if (lastJobs == 0 || System.Diagnostics.Stopwatch.GetElapsedTime(lastJobs).TotalSeconds >= 5)
                {
                    previousJobs = jobs;
                    lastJobs = System.Diagnostics.Stopwatch.GetTimestamp();
                    try { if ((await JobsAsync("", 200, token, includeAll: true)).Data is MacJobs snapshot) { jobs = snapshot; evidence.Add(snapshot); } }
                    catch (Exception) when (!token.IsCancellationRequested) { jobs = null; }
                }
                evidence.Add(this, frame, options.IncludeEndpoints);
                var observationJobs = jobs is not null && jobs.ObservedAtUtc <= frame.Frame.Full.Timestamp ? jobs : previousJobs;
                var reading = target.Evaluate(frame, observationJobs);
                buffer.Observe(frame, reading.Value, target.Targeted ? reading.Identity : null, target.SelectedProcess, target.CapturedTarget);
            }
            await Observe(initial);
            if (target.Status is { } targetStatus) return new(null, null, targetStatus, Historical: true);
            var started = Runtime.Now;
            long? triggeredAt = buffer.Triggered ? Runtime.Now : null;
            while (true)
            {
                token.ThrowIfCancellationRequested();
                var elapsed = Runtime.Seconds(started, Runtime.Now);
                if (buffer.Triggered && options.AfterSeconds == 0) break;
                if (!options.Threshold.HasValue && elapsed >= options.DurationSeconds) break;
                if (options.Threshold.HasValue && !buffer.Triggered && elapsed >= options.DurationSeconds) break;
                if (triggeredAt is { } firedAt && Runtime.Seconds(firedAt, Runtime.Now) >= options.AfterSeconds + 3) { buffer.MarkLimited(); break; }
                using var tick = new CancellationTokenSource(TimeSpan.FromSeconds(1), Runtime.Clock);
                using var linked = CancellationTokenSource.CreateLinkedTokenSource(token, tick.Token);
                try { await Runtime.WaitForChangeAsync(buffer.Sequence, linked.Token); }
                catch (OperationCanceledException) when (!token.IsCancellationRequested) { continue; }
                var finished = false;
                foreach (var frame in Runtime.ReadAfter(buffer.Sequence))
                {
                    if (options.Threshold.HasValue && !buffer.Triggered && Runtime.Seconds(initial.ObservedAt, frame.ObservedAt) > options.DurationSeconds)
                    { finished = true; break; }
                    await Observe(frame);
                    if (buffer.Triggered) triggeredAt ??= Runtime.Now;
                    if (buffer.Triggered && buffer.LastMoment - buffer.TriggerMoment!.Value >= options.AfterSeconds)
                    { finished = true; break; }
                }
                if (finished) break;
            }
            if (options.Threshold.HasValue && !buffer.Triggered)
                return new(null, null, "notTriggered", Historical: true, Freshness: "recentObservation", IsGap: true);
            var recording = buffer.Snapshot();
            if (recording.Observations.Length == 0) return new(null, null, "notObserved", Historical: true);
            if (options.IncludeEvents)
                recording = recording with { WindowsEvents = await Evidence.CaptureForRecordingAsync(
                    recording.Observations.Min(frame => frame.Sample.Timestamp), recording.Observations.Max(frame => frame.Sample.Timestamp), token) };
            if (!options.Threshold.HasValue)
            {
                var samples = recording.Observations.Select(frame => frame.Sample).ToArray();
                var peak = IncidentTimeline.Peak(samples, options.SelectedMetric());
                if (peak is null) return new(null, null, "notObserved", Historical: true);
                recording = recording with { SelectedIndex = Array.FindIndex(samples, sample => ReferenceEquals(sample, peak)) };
            }
            MacArchives.RequireMacRecording(recording);
            await MacRecordingFiles.CommitIncidentAsync(options.OutputPath, recording, evidence, options.Overwrite, revision, token);
            return new(null, new MacRecordingSummary(options.OutputPath, options.Threshold.HasValue ? "threshold" : "duration",
                options.Metric, recording.Observations.Length, recording.Observations[0].Sample.Timestamp.ToUniversalTime(),
                recording.Observations[^1].Sample.Timestamp.ToUniversalTime(), buffer.TriggerUtc,
                recording.Observations[recording.SelectedIndex].Sample.Timestamp.ToUniversalTime(),
                recording.Observations.Count(frame => frame.Sample.IsGap), recording.Observations.Sum(MacIncidentBuffer.Entries),
                buffer.Limited, options.IncludeEvents,
                "Frozen observations from this host only. Private executable attribution is saved locally; socket endpoints and active probes are excluded. Optional event text may contain private data. Coverage and missing readings remain explicit."),
                Count: recording.Observations.Length, Truncated: buffer.Limited, Historical: true, Freshness: "historical",
                IsGap: recording.Observations.Any(frame => frame.Sample.IsGap));
        }
        finally { _samplingSlots.Release(); }
    }
}

using MonCore.Monitoring;

namespace MacMon.Runtime;

public sealed partial class MacMonitor
{
    public async Task<MacResult> RecordAsync(MacRecordingOptions request, CancellationToken token)
    {
        var options = request.Validated();
        if (options.Threshold.HasValue && ThermalMetrics.IsTemperature(options.SelectedMetric()) && !Options.Sensors)
            throw new ArgumentException("Temperature thresholds require --sensors and a readable selected channel.");
        if (!await _samplingSlots.WaitAsync(0, token)) return new(null, null, "busy", Historical: true);
        try
        {
            MacRecordingFiles.CheckDestination(options.OutputPath, options.Overwrite);
            using var destination = MacRecordingFiles.Lock(options.OutputPath + ".record.lock");
            var revision = MacRecordingFiles.Revision(options.OutputPath);
            await using var lease = await Runtime.AcquireAsync(token);
            var initial = await Runtime.CurrentAsync(token);
            if (initial is null || !Runtime.IsFresh(initial)) return new(null, null, "unavailable", Historical: true);
            var buffer = new MacIncidentBuffer(options); buffer.Observe(initial);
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
                    buffer.Observe(frame);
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
            MacArchives.RequireMacRecording(recording);
            await MacRecordingFiles.CommitAsync(options.OutputPath, options.Overwrite,
                path => Task.Run(() => recording.Save(path, overwrite: false), token), token, revision, checkRevision: true);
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

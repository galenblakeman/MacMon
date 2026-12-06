using MonCore.Monitoring;

namespace MacMon.Runtime;

/// <summary>Original bounded observations for a local export. This raw model is never returned by a protocol tool.</summary>
public sealed record MacSavedSamples(string Source, IReadOnlyList<MonitorSample> Samples);

public sealed partial class MacArchives
{
    public Task<MacResult> SavedSamplesAsync(string? filePath, string source, DateTimeOffset? startUtc,
        DateTimeOffset? endUtc, CancellationToken token)
    {
        if (source is not ("history" or "incident") || startUtc.HasValue != endUtc.HasValue)
            throw new ArgumentException("Use history or incident, and supply both interval endpoints or neither.");
        if (startUtc is { } start) ValidateWindow(start, endUtc!.Value, TimeSpan.FromHours(24));
        var path = source == "history" ? HistoryPath(filePath) : IncidentPath(filePath ?? throw new ArgumentException("An incident file is required."));
        return ReadAsync(() =>
        {
            token.ThrowIfCancellationRequested();
            IReadOnlyList<MonitorSample> samples;
            if (source == "history")
            {
                using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
                samples = MacHistoryStore.ReadArchive(file, token).Entries.Select(entry => entry.Sample).ToArray();
            }
            else
            {
                var recording = IncidentRecording.Load(path); RequireMacRecording(recording);
                samples = recording.Observations.Select(frame => frame.Sample).ToArray();
            }
            token.ThrowIfCancellationRequested();
            if (startUtc is { } first) samples = samples.Where(sample => sample.Timestamp >= first && sample.Timestamp < endUtc!.Value).ToArray();
            return Task.FromResult(Historical(samples.Count > 0 ? "ok" : "notObserved", new MacSavedSamples(source, samples), samples.Count,
                gap: samples.Count == 0 || samples.Any(sample => sample.IsGap)));
        }, token);
    }
}

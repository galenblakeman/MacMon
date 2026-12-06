using MonCore.Monitoring;
using MonCore.Headless;
using System.Security.Cryptography;

namespace MacMon.Runtime;

/// <summary>Original bounded observations for a local export. This raw model is never returned by a protocol tool.</summary>
public sealed record MacSavedSamples(string Source, IReadOnlyList<MonitorSample> Samples)
{
    public IReadOnlyList<MacSavedConnection> Connections { get; init; } = [];
    public IReadOnlyList<MacSavedTraffic> Traffic { get; init; } = [];
    public IReadOnlyList<MacSavedJobs> Jobs { get; init; } = [];
    public bool ConnectionsRecorded { get; init; }
    public bool TrafficRecorded { get; init; }
    public bool JobsRecorded { get; init; }
    public string EvidenceStatus { get; init; } = "notRecorded";
}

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
            var connections = new List<MacSavedConnection>(); var traffic = new List<MacSavedTraffic>(); var jobs = new List<MacSavedJobs>();
            var connectionsRecorded = false; var trafficRecorded = false; var jobsRecorded = false;
            string digest; var evidenceStatus = "notRecorded";
            if (source == "history")
            {
                using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
                samples = MacHistoryStore.ReadArchive(file, token).Entries.Select(entry => entry.Sample).ToArray();
                file.Position = 0; digest = Convert.ToHexString(SHA256.HashData(file));
                var sidecar = path + ".investigation.gz";
                if (File.Exists(sidecar))
                {
                    InvestigationHistory? investigation;
                    try { investigation = InvestigationHistory.LoadArchive(sidecar, digest); }
                    catch (Exception ex) when (ex is IOException or InvalidDataException or System.Text.Json.JsonException or ArgumentException) { investigation = null; evidenceStatus = "invalidInvestigation"; }
                    if (investigation is not null)
                    {
                        var session = new MonitorSession(() => throw new InvalidOperationException("Saved reads never create sources"), () => new(), action => action(), identityPolicy: ProcessIdentityPolicy.ExactPaths);
                        session.History.Resize(3600); foreach (var sample in samples) session.History.Add(sample);
                        session.RestoreInvestigation(investigation);
                        using var projection = new SavedProjection();
                        foreach (var capture in session.Connections.Captures)
                        {
                            RequireMacRecording(new(IncidentRecording.CurrentVersion, System.Diagnostics.Stopwatch.Frequency, [new(capture.Sample, capture.Network, capture.Owners, null, null)], CaptureMetric.Cpu, 0));
                            projection.Add(new(0, new CapturedFrame(capture.Sample) { Connections = capture.Connections, ObservedNetwork = capture.Network }, capture.Sample.MonotonicTimestamp));
                        }
                        var evidence = projection.Buffer.Snapshot(digest, samples);
                        connections.AddRange(evidence.Connections); traffic.AddRange(evidence.Traffic); connectionsRecorded = evidence.ConnectionsObserved; trafficRecorded = evidence.TrafficObserved; evidenceStatus = "matched";
                    }
                    else evidenceStatus = "correlationMismatch";
                }
            }
            else
            {
                var beforeRead = MacRecordingFiles.Revision(path);
                var recording = IncidentRecording.Load(path); RequireMacRecording(recording);
                samples = recording.Observations.Select(frame => frame.Sample).ToArray();
                digest = MacRecordingFiles.Revision(path)!; if (digest != beforeRead) throw new IOException("Incident changed during reading.");
                using var projection = new SavedProjection();
                foreach (var observation in recording.Observations)
                    projection.Add(new(0, new CapturedFrame(observation.Sample) { ObservedNetwork = observation.Network }, observation.Sample.MonotonicTimestamp));
                traffic.AddRange(projection.Buffer.Snapshot(digest, samples).Traffic); trafficRecorded = recording.Observations.Any(frame => frame.Network is not null); if (trafficRecorded) evidenceStatus = "incidentTraffic";
            }
            MacCliEvidence? cliEvidence;
            try { cliEvidence = MacCliEvidence.Read(path + MacCliEvidence.Suffix, digest, token); }
            catch (Exception ex) when (ex is IOException or InvalidDataException or System.Text.Json.JsonException or ArgumentException)
            { cliEvidence = null; evidenceStatus = "invalidCliEvidence"; }
            if (cliEvidence is not null)
            { connections = cliEvidence.Connections.ToList(); traffic = cliEvidence.Traffic.ToList(); jobs = cliEvidence.Jobs.ToList(); connectionsRecorded = cliEvidence.ConnectionsObserved; trafficRecorded = cliEvidence.TrafficObserved; jobsRecorded = cliEvidence.JobsObserved; evidenceStatus = "matched"; }
            token.ThrowIfCancellationRequested();
            if (startUtc is { } first) samples = samples.Where(sample => sample.Timestamp >= first && sample.Timestamp < endUtc!.Value).ToArray();
            return Task.FromResult(Historical(samples.Count > 0 ? "ok" : "notObserved", new MacSavedSamples(source, samples)
            { Connections = connections.Where(row => startUtc is null || row.TimestampUtc >= startUtc && row.TimestampUtc < endUtc).ToArray(),
                Traffic = traffic.Where(row => startUtc is null || row.TimestampUtc >= startUtc && row.TimestampUtc < endUtc).ToArray(),
                Jobs = jobs.Where(row => startUtc is null || row.TimestampUtc >= startUtc && row.TimestampUtc < endUtc).ToArray(), EvidenceStatus = evidenceStatus, ConnectionsRecorded = connectionsRecorded, TrafficRecorded = trafficRecorded, JobsRecorded = jobsRecorded }, samples.Count,
                gap: samples.Count == 0 || samples.Any(sample => sample.IsGap)));
        }, token);
    }
    private sealed class SavedProjection : IDisposable
    {
        internal readonly MacCliEvidenceBuffer Buffer = new();
        private readonly MacMonitor _monitor = new();
        internal void Add(PublishedFrame frame) => Buffer.Add(_monitor, frame, endpoints: true);
        public void Dispose() => _monitor.DisposeAsync().AsTask().GetAwaiter().GetResult();
    }

}

using System.IO.Compression;
using System.Text.Json;
using MonCore.Headless;
using MonCore.Monitoring;

namespace MacMon.Runtime;

public sealed record MacSavedConnection(DateTimeOffset TimestampUtc, bool Incomplete, MacConnection Connection);
public sealed record MacSavedTraffic(DateTimeOffset TimestampUtc, Guid SessionId, string Quality, MacTrafficEntry Traffic);
public sealed record MacSavedJobs(DateTimeOffset TimestampUtc, MacJobs Inventory);
public sealed record MacCliEvidence(int Version, string CorrelationId, IReadOnlyList<MacSavedConnection> Connections,
    IReadOnlyList<MacSavedTraffic> Traffic, IReadOnlyList<MacSavedJobs> Jobs)
{
    public bool ConnectionsObserved { get; init; }
    public bool TrafficObserved { get; init; }
    public bool JobsObserved { get; init; }
    public const string Suffix = ".cli-evidence.json.gz";
    internal static async Task WriteAsync(string path, MacCliEvidence evidence, CancellationToken token)
    {
        await using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        await using var gzip = new GZipStream(file, CompressionLevel.Fastest);
        await JsonSerializer.SerializeAsync(gzip, evidence, cancellationToken: token);
    }
    internal static MacCliEvidence? Read(string path, string digest, CancellationToken token)
    {
        if (!File.Exists(path)) return null;
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        if (file.Length > 64L << 20) throw new InvalidDataException("Evidence exceeds its compressed budget.");
        using var gzip = new GZipStream(file, CompressionMode.Decompress);
        using var bytes = new MemoryStream(); var buffer = new byte[65536]; int read;
        while ((read = gzip.Read(buffer)) > 0) { token.ThrowIfCancellationRequested(); if (bytes.Length + read > 192L << 20) throw new InvalidDataException("Evidence exceeds its decoded budget."); bytes.Write(buffer, 0, read); }
        var value = JsonSerializer.Deserialize<MacCliEvidence>(bytes.ToArray());
        if (value is null || value.Version != 1 || value.CorrelationId != digest) return null;
        if (value.Connections is null || value.Traffic is null || value.Jobs is null ||
            value.Connections.Any(row => row is null || row.Connection is null) || value.Traffic.Any(row => row is null || row.Traffic is null || row.Traffic.Identity is null) ||
            value.Jobs.Any(row => row is null || row.Inventory is null || row.Inventory.Jobs is null || row.Inventory.Jobs.Any(j => j is null)) ||
            value.Connections.Count + value.Traffic.Count + value.Jobs.Sum(j => (long)j.Inventory.Jobs.Count) > 500_000 ||
            value.Connections.Any(row => row.Connection.Identity is { Domain: not "UnixMicroseconds" }) ||
            value.Traffic.Any(row => row.Traffic.Identity.Domain != "UnixMicroseconds") ||
            value.Jobs.Any(row => row.Inventory.Jobs.Any(j => j.Identity is { Domain: not "UnixMicroseconds" })))
            throw new InvalidDataException("Invalid Mac evidence.");
        return value;
    }
}

/// <summary>Bounded CLI recording evidence; never supplies a sampler, process control or GUI archive writer.</summary>
internal sealed class MacCliEvidenceBuffer
{
    private bool _connectionsObserved, _trafficObserved, _jobsObserved;
    private readonly List<MacSavedConnection> _connections = [];
    private readonly List<MacSavedTraffic> _traffic = [];
    private readonly List<MacSavedJobs> _jobs = [];
    internal void Add(MacMonitor monitor, PublishedFrame frame, bool endpoints)
    {
        _connectionsObserved |= frame.Frame.Connections?.Available == true;
        _trafficObserved |= frame.Frame.ObservedNetwork is not null || frame.Network is not null;
        var owners = frame.Frame.Full.Processes.ToLookup(p => p.Identity);
        foreach (var c in frame.Frame.Connections?.Connections ?? [])
        {
            var owner = c.ProcessCreationTicks is { } start ? owners[new(c.ProcessId, start, c.LifetimeDomain)].FirstOrDefault() : null;
            _connections.Add(new(frame.Frame.Full.Timestamp, frame.Frame.Connections!.Incomplete,
                new(c.ProcessId, c.ProcessCreationTicks is { } ticks ? MacIdentity.From(new(c.ProcessId, ticks, c.LifetimeDomain)) : null, MacText.Safe(owner?.Name), c.Protocol.ToString(), c.State?.ToString(),
                    endpoints ? c.LocalEndpoint.Address.ToString() : null, endpoints ? c.LocalEndpoint.Port : null, endpoints ? c.RemoteEndpoint?.Address.ToString() : null, endpoints ? c.RemoteEndpoint?.Port : null)));
        }
        if (monitor.ProjectTraffic(frame, "received", "", 200, includeAll: true, historical: true).Data is MacTraffic traffic)
            _traffic.AddRange(traffic.Processes.Select(row => new MacSavedTraffic(frame.Frame.Full.Timestamp, traffic.SessionId, traffic.Quality, row)));
        Trim(frame.Frame.Full.Timestamp.AddMinutes(-60));
    }
    internal void Restore(MacCliEvidence evidence) { _connectionsObserved |= evidence.ConnectionsObserved; _trafficObserved |= evidence.TrafficObserved; _jobsObserved |= evidence.JobsObserved; _connections.AddRange(evidence.Connections); _traffic.AddRange(evidence.Traffic); _jobs.AddRange(evidence.Jobs); }
    internal void Add(MacJobs jobs) { _jobsObserved |= jobs.Available; _jobs.Add(new(jobs.ObservedAtUtc, jobs)); Trim(jobs.ObservedAtUtc.AddMinutes(-60)); }
    private void Trim(DateTimeOffset start)
    {
        _connections.RemoveAll(row => row.TimestampUtc < start); _traffic.RemoveAll(row => row.TimestampUtc < start); _jobs.RemoveAll(row => row.TimestampUtc < start);
        while (_connections.Count + _traffic.Count + _jobs.Sum(j => (long)j.Inventory.Jobs.Count) > 500_000)
        {
            var oldest = new[] { _connections.FirstOrDefault()?.TimestampUtc ?? DateTimeOffset.MaxValue, _traffic.FirstOrDefault()?.TimestampUtc ?? DateTimeOffset.MaxValue, _jobs.FirstOrDefault()?.TimestampUtc ?? DateTimeOffset.MaxValue }.Min();
            _connections.RemoveAll(row => row.TimestampUtc == oldest); _traffic.RemoveAll(row => row.TimestampUtc == oldest); _jobs.RemoveAll(row => row.TimestampUtc == oldest);
        }
    }
    internal MacCliEvidence Snapshot(string digest, IReadOnlyList<MonitorSample> samples)
    {
        if (samples.Count == 0) return new(1, digest, [], [], []);
        var timestamps = samples.Select(s => s.Timestamp).ToHashSet();
        var first = samples.Min(s => s.Timestamp); var last = samples.Max(s => s.Timestamp);
        return new(1, digest, _connections.Where(row => timestamps.Contains(row.TimestampUtc)).ToArray(), _traffic.Where(row => timestamps.Contains(row.TimestampUtc)).ToArray(), _jobs.Where(row => row.TimestampUtc >= first.AddSeconds(-15) && row.TimestampUtc <= last.AddSeconds(2)).ToArray()) { ConnectionsObserved = _connectionsObserved, TrafficObserved = _trafficObserved, JobsObserved = _jobsObserved };
    }
}

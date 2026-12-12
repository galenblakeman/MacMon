using System.Threading.Channels;
using MacMon.Runtime;
using MonCore.Monitoring;

namespace MacMon;

/// <summary>Bounded pre/post-trigger observations and a single ordered background incident writer.</summary>
internal sealed class AutomaticIncidentRecorder
{
    internal const int MaximumPending = 8;
    private readonly List<Pending> _pending = [];
    private readonly Channel<(Guid Id, string Path, IncidentRecording Recording)> _writes =
        Channel.CreateBounded<(Guid, string, IncidentRecording)>(new BoundedChannelOptions(MaximumPending)
        { SingleReader = true, SingleWriter = true, FullMode = BoundedChannelFullMode.Wait });
    private readonly Task _worker;
    private readonly Action<Guid, string?, Exception?> _finished;
    private readonly int _beforeSeconds, _afterSeconds;
    private bool _closed;
    internal int PendingCount => _pending.Count;

    internal AutomaticIncidentRecorder(Action<Guid, string?, Exception?> finished, int beforeSeconds = 30, int afterSeconds = 30)
    {
        _finished = finished; _beforeSeconds = Math.Clamp(beforeSeconds, 0, 120); _afterSeconds = Math.Clamp(afterSeconds, 0, 120);
        _worker = WriteAll();
    }

    internal static string PathFor(MacCaptureRecord record) => Path.Combine(
        Path.GetDirectoryName(record.ReportPath)!, "Incidents", $"MacMon-{record.Id:N}.mmincident");

    internal bool Arm(MacCaptureRecord record, CaptureFired fired, IReadOnlyList<MonitorSample> history,
        IReadOnlyList<ConnectionCapture> traffic)
    {
        if (_closed || _pending.Count >= MaximumPending) return false;
        var first = ProcessRanking.Moment(fired.Peak) - _beforeSeconds;
        var last = ProcessRanking.Moment(fired.Fired);
        var samples = history.Where(sample => ProcessRanking.Moment(sample) >= first && ProcessRanking.Moment(sample) <= last)
            .ToDictionary(SampleKey.Of);
        // The exact uncompacted peak remains evidence even if live retention has already evicted it.
        samples[SampleKey.Of(fired.Peak)] = fired.Peak;
        samples[SampleKey.Of(fired.Fired)] = fired.Fired;
        var ordered = samples.Values.OrderBy(ProcessRanking.Moment).TakeLast(3600 - _afterSeconds).ToList();
        var keys = ordered.Select(SampleKey.Of).ToHashSet();
        var pending = new Pending(record, fired, ordered,
            traffic.Where(capture => keys.Contains(SampleKey.Of(capture.Sample))).ToDictionary(capture => SampleKey.Of(capture.Sample)));
        _pending.Add(pending);
        if (_afterSeconds == 0) { _pending.Remove(pending); Queue(pending); }
        return true;
    }

    internal void Observe(MonitorSample sample, ConnectionCapture? traffic)
    {
        if (_closed) return;
        var moment = ProcessRanking.Moment(sample);
        for (var index = _pending.Count - 1; index >= 0; index--)
        {
            var pending = _pending[index];
            if (moment > ProcessRanking.Moment(pending.Samples[^1])) pending.Samples.Add(sample);
            if (traffic is not null && SampleKey.Of(sample).Matches(traffic.Sample)) pending.Traffic[SampleKey.Of(sample)] = traffic;
            if (moment - ProcessRanking.Moment(pending.Fired.Fired) < _afterSeconds) continue;
            _pending.RemoveAt(index); Queue(pending);
        }
    }

    private void Queue(Pending pending)
    {
        var metric = TimelineMetric(pending.Fired.Rule.Metric);
        var workspace = IncidentWorkspace.Capture(pending.Samples, pending.Traffic.Values.ToArray(), pending.Fired.Peak, metric);
        var recording = workspace.Snapshot() with
        {
            Trigger = new(pending.Fired.Rule.Metric, pending.Fired.Rule.Threshold, pending.Fired.Rule.Seconds,
                pending.Fired.PeakValue, pending.Fired.Rule.Target, pending.Fired.Process?.Identity, pending.Fired.Process?.Name)
        };
        if (!_writes.Writer.TryWrite((pending.Record.Id, PathFor(pending.Record), recording)))
            _finished(pending.Record.Id, null, new IOException("Incident write queue is full."));
    }

    internal static CaptureMetric TimelineMetric(CaptureMetric metric) => metric switch
    {
        CaptureMetric.CpuTemperature => CaptureMetric.Cpu,
        CaptureMetric.GpuTemperature => CaptureMetric.Gpu,
        CaptureMetric.PrimaryDiskTemperature or CaptureMetric.PrimaryDiskLatency => CaptureMetric.PrimaryDisk,
        CaptureMetric.SecondaryDiskTemperature or CaptureMetric.SecondaryDiskLatency => CaptureMetric.SecondaryDisk,
        CaptureMetric.ApplicationMemory or CaptureMetric.ServiceMemory => CaptureMetric.Memory,
        CaptureMetric.ApplicationNetwork or CaptureMetric.ServiceNetwork => CaptureMetric.Network,
        CaptureMetric.ApplicationCpu or CaptureMetric.ServiceCpu or CaptureMetric.Process => CaptureMetric.Cpu,
        _ => metric
    };

    private async Task WriteAll()
    {
        await foreach (var item in _writes.Reader.ReadAllAsync())
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(item.Path)!);
                MacEvidenceFiles.SaveIncident(item.Path, item.Recording, overwrite: false);
                PruneOwnedIncidents(Path.GetDirectoryName(item.Path)!);
                _finished(item.Id, item.Path, null);
            }
            catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or System.Text.Json.JsonException or OverflowException)
            { _finished(item.Id, null, error); }
        }
    }

    private static void PruneOwnedIncidents(string folder)
    {
        bool OwnedName(string path)
        {
            var name = Path.GetFileNameWithoutExtension(path);
            return name.StartsWith("MacMon-", StringComparison.Ordinal) && Guid.TryParseExact(name[7..], "N", out _);
        }
        foreach (var file in Directory.EnumerateFiles(folder, "MacMon-*.mmincident")
            .Where(OwnedName).OrderByDescending(File.GetLastWriteTimeUtc).Skip(200))
        {
            // Manual library filenames include a timestamp and are never candidates.
            // Preserve corrupted or unrelated files even if their names resemble automatic output.
            try { if (IncidentRecording.Load(file).Trigger is not null) File.Delete(file); }
            catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or System.Text.Json.JsonException or ArgumentException or OverflowException) { }
        }
    }

    internal async Task Complete()
    {
        if (!_closed)
        {
            _closed = true;
            foreach (var pending in _pending) Queue(pending);
            _pending.Clear(); _writes.Writer.TryComplete();
        }
        await _worker;
    }

    private sealed record Pending(MacCaptureRecord Record, CaptureFired Fired, List<MonitorSample> Samples,
        Dictionary<SampleKey, ConnectionCapture> Traffic);
}

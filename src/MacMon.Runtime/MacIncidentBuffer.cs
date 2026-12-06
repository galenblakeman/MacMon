using System.Diagnostics;
using MonCore.Headless;
using MonCore.Monitoring;

namespace MacMon.Runtime;

/// <summary>A bounded recording owner. It never owns a sampler or changes a native traffic baseline.</summary>
internal sealed class MacIncidentBuffer(MacRecordingOptions options)
{
    internal const int MaximumObservations = 3600;
    internal const long MaximumEntries = 500000;
    private readonly List<IncidentObservation> _frames = [];
    private readonly CaptureMetric _metric = options.SelectedMetric();
    private IncidentObservation? _runPeak, _peak;
    private double _runPeakValue, _hold;
    private double? _previousMoment;
    private string? _identity;
    private long _sequence;
    private long _entries;
    internal bool Limited { get; private set; }
    internal bool Triggered => TriggerUtc.HasValue;
    internal DateTimeOffset? TriggerUtc { get; private set; }
    internal double? TriggerMoment { get; private set; }
    private ProcessLifetimeIdentity? _targetProcess;
    private string? _capturedTarget;
    internal double PeakValue { get; private set; }
    internal int Count => _frames.Count;
    internal long Sequence => _sequence;
    internal double LastMoment => _frames.Count == 0 ? 0 : ProcessRanking.Moment(_frames[^1].Sample);
    internal void MarkLimited() => Limited = true;

    internal bool Observe(PublishedFrame publication, double? targetValue = null, string? targetIdentity = null, ProcessLifetimeIdentity? targetProcess = null, string? capturedTarget = null)
    {
        if (publication.Sequence <= _sequence) return false;
        var missed = _sequence > 0 && publication.Sequence != _sequence + 1;
        var sample = publication.Frame.Full;
        if (sample.MonotonicTimestamp <= 0) sample = sample with { MonotonicTimestamp = publication.ObservedAt, IsGap = true };
        if (missed) { sample = sample with { IsGap = true }; Limited = true; }
        if (_frames.Count > 0 && sample.MonotonicTimestamp <= _frames[^1].Sample.MonotonicTimestamp)
            throw new InvalidDataException("Recording observations must retain an increasing monotonic clock.");
        _sequence = publication.Sequence;
        var network = publication.Frame.ObservedNetwork;
        var frame = new IncidentObservation(sample, network is null ? null : network with { Flows = [], CurrentFlows = null, FlowTrafficSupported = false, FlowQuality = ProcessNetworkQuality.Unavailable },
            network?.Owners ?? [], null, null);
        var entries = Entries(frame);
        if (entries > MaximumEntries) throw new InvalidDataException("One observation exceeds the recording budget.");
        _frames.Add(frame); _entries += entries;
        var moment = ProcessRanking.Moment(sample);
        if (options.Threshold is { } threshold && !Triggered)
        {
            var identity = targetIdentity ?? ResourceIdentity(sample);
            var delta = _previousMoment is { } previous ? moment - previous : sample.IntervalSeconds;
            var value = sample.IsGap || publication.Frame.Error is not null ? null : options.Target is null ? CaptureRules.Value(_metric, sample) : targetValue;
            if (delta is <= 0 or > 2.5 || _identity != identity || value is not { } measured || !double.IsFinite(measured) || measured < threshold)
            { _hold = 0; _runPeak = null; }
            _previousMoment = moment; _identity = identity;
            if (value is { } current && double.IsFinite(current) && current >= threshold && !sample.IsGap && publication.Frame.Error is null)
            {
                if (_runPeak is null || current > _runPeakValue) { _runPeak = frame; _runPeakValue = current; }
                _hold += Math.Min(Math.Max(0, Math.Min(delta, sample.IntervalSeconds)), 2.5);
                if (_hold >= options.HoldSeconds)
                { _peak = _runPeak; PeakValue = _runPeakValue; _targetProcess = targetProcess; _capturedTarget = capturedTarget; TriggerUtc = sample.Timestamp.ToUniversalTime(); TriggerMoment = moment; }
            }
            // Keep requested pre-trigger context; the exact sustained-run peak is retained separately.
            while (_frames.Count > 1 && ProcessRanking.Moment(_frames[0].Sample) < moment - options.BeforeSeconds) RemoveFirst(false);
        }
        while (_frames.Count > MaximumObservations || _entries > MaximumEntries) RemoveFirst(true);
        return true;
    }

    internal IncidentRecording Snapshot()
    {
        var frames = _frames.ToList();
        if (_peak is not null && frames.All(frame => !SampleKey.Of(frame.Sample).Equals(SampleKey.Of(_peak.Sample)))) frames.Add(_peak);
        frames = frames.OrderBy(frame => frame.Sample.MonotonicTimestamp).ToList();
        while (frames.Count > MaximumObservations || frames.Sum(Entries) > MaximumEntries)
        {
            var index = frames.FindIndex(frame => !ReferenceEquals(frame, _peak));
            if (index < 0) throw new InvalidDataException("Trigger peak exceeds recording limits.");
            frames.RemoveAt(index); Limited = true;
        }
        var selected = _peak is null ? frames.Count - 1 : frames.FindIndex(frame => ReferenceEquals(frame, _peak));
        // The existing incident codec/desktop labels scoped CPU triggers in one-core units.
        // Live rule evaluation and public headless readings stay in machine-capacity units.
        var triggerScale = MacIncidentMetric.IsTargeted(_metric) && !MacIncidentMetric.IsMemory(_metric) && !MacIncidentMetric.IsNetwork(_metric)
            ? Math.Max(1, Environment.ProcessorCount) : 1;
        return new IncidentRecording(IncidentRecording.CurrentVersion, Stopwatch.Frequency, frames.ToArray(), MacIncidentMetric.ResourceMetric(_metric), selected)
        { Trigger = Triggered ? new(_metric, options.Threshold!.Value * triggerScale, options.HoldSeconds, PeakValue * triggerScale, _capturedTarget ?? options.Target ?? "", _targetProcess, null) : null };
    }

    private void RemoveFirst(bool limited) { _entries -= Entries(_frames[0]); _frames.RemoveAt(0); Limited |= limited; }
    internal static long Entries(IncidentObservation frame) => frame.Sample.Processes.Count + frame.Owners.Count +
        (frame.Network?.Processes.Count ?? 0) + (frame.Network?.Owners.Count ?? 0);
    private string ResourceIdentity(MonitorSample sample) => _metric switch
    {
        CaptureMetric.PrimaryDisk => sample.Resources.DiskName, CaptureMetric.SecondaryDisk => sample.Resources.SecondaryDiskName,
        CaptureMetric.Gpu => sample.Resources.GpuId, CaptureMetric.Network => sample.Resources.NetworkId,
        _ when ThermalMetrics.IsThermal(_metric) => ThermalMetrics.Identity(_metric, sample.Resources),
        _ => ""
    };
}

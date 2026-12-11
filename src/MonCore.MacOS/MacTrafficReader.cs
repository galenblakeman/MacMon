using System.Diagnostics;
using MonCore.Monitoring;

namespace MonCore.MacOS;

internal sealed record MacTrafficOwner(ProcessLifetimeIdentity Identity, string Name, string ImagePath,
    DateTimeOffset? StartedAtUtc, Guid ExecutableUuid);
internal sealed record MacTrafficReading(MacTrafficOwner Owner, long ReceivedBytes, long SentBytes,
    double? ReceiveBytesPerSecond, double? SendBytesPerSecond, bool IsCurrent = true,
    long? IntervalReceivedBytes = null, long? IntervalSentBytes = null);
internal sealed record MacTrafficSnapshot(long Timestamp, long Frequency, ProcessNetworkQuality Quality,
    ProcessNetworkIncompleteReason IncompleteReasons, IReadOnlyList<MacTrafficReading> Processes,
    string? Error = null);
internal interface IMacTrafficReader : IDisposable
{
    MacTrafficSnapshot Read(MacProcessBatch batch);
    void MarkGap();
}

/// <summary>Bounded native transport counters. Totals are observed deltas, separated by lifetime and executable.</summary>
internal sealed class MacTrafficReader : IMacTrafficReader
{
    internal const int MaximumSources = 32768, MaximumOwners = 8192;
    private readonly Func<IMacTrafficTransport> _create;
    private readonly IMacTrafficOwnership _ownership;
    private readonly TimeProvider _clock;
    private readonly int _maximumSources, _maximumOwners;
    private readonly byte[] _buffer = new byte[DarwinTrafficProtocol.MaximumDatagram];
    private readonly Dictionary<ulong, Source> _sources = [];
    private readonly Dictionary<OwnerKey, Total> _totals = [];
    private readonly Dictionary<int, (MacProcessObservation Process, MacTrafficProcessIdentity? Native, bool Attempted)> _owners = [];
    private readonly HashSet<OwnerKey> _current = [];
    private IMacTrafficTransport? _transport;
    private ulong _started, _previousContinuous, _query = 10;
    private long _previousAt, _retryAt;
    private DateTimeOffset _previousWall;
    private bool _hasPrevious, _lastValid, _retry, _disposed, _capacityExceeded, _interrupted;
    private ProcessNetworkIncompleteReason _reasons;

    internal MacTrafficReader() : this(() => new DarwinTrafficTransport(), new DarwinTrafficOwnership()) { }
    internal MacTrafficReader(Func<IMacTrafficTransport> create, IMacTrafficOwnership ownership, TimeProvider? clock = null,
        int maximumSources = MaximumSources, int maximumOwners = MaximumOwners)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maximumSources, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(maximumSources, MaximumSources);
        ArgumentOutOfRangeException.ThrowIfLessThan(maximumOwners, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(maximumOwners, MaximumOwners);
        _create = create; _ownership = ownership; _clock = clock ?? TimeProvider.System;
        _maximumSources = maximumSources; _maximumOwners = maximumOwners;
    }

    public MacTrafficSnapshot Read(MacProcessBatch batch)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _owners.Clear(); _current.Clear();
        _interrupted = false;
        foreach (var total in _totals.Values) { total.ReceivedDelta = 0; total.SentDelta = 0; total.RateUnknown = false; }
        var valid = false;
        string? error = null;
        try
        {
            if (!batch.EnumerationAvailable) throw new IOException("Process enumeration unavailable for traffic ownership.");
            if (batch.Processes.Count > _maximumOwners) Capacity();
            foreach (var process in batch.Processes.Take(_maximumOwners))
                if (!_owners.ContainsKey(process.Identity.ProcessId))
                    _owners.Add(process.Identity.ProcessId, (process, null, false));
            if (_transport is null)
            {
                if (_retry && _clock.GetElapsedTime(_retryAt).TotalSeconds < 5)
                    return Snapshot(false, "Native traffic collection is waiting to retry.");
                _transport = _create(); _started = _transport.ContinuousTimestamp;
                var pending = new HashSet<ulong>();
                foreach (var provider in DarwinTrafficProtocol.Providers)
                { _transport.Send(DarwinTrafficProtocol.Subscribe(provider)); pending.Add(provider); }
                var rejected = Pump(pending, null);
                if (rejected.Contains(2) || rejected.Contains(4)) throw new IOException("Native TCP/UDP statistics providers unavailable.");
                if (rejected.Count > 0) Loss();
                _retry = false;
            }
            var request = DarwinTrafficProtocol.Query(++_query);
            _transport.Send(request);
            if (Pump([_query], request).Count > 0) throw new IOException("Native traffic poll was rejected.");
            valid = true;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or PlatformNotSupportedException or
            DllNotFoundException or EntryPointNotFoundException or System.ComponentModel.Win32Exception)
        {
            error = ex.Message;
            Loss();
            _transport?.Dispose(); _transport = null; _sources.Clear();
            _retry = true; _retryAt = _clock.GetTimestamp();
        }
        return Snapshot(valid, error);
    }

    private HashSet<ulong> Pump(HashSet<ulong> pending, byte[]? query)
    {
        var rejected = new HashSet<ulong>();
        var began = Stopwatch.GetTimestamp();
        var messages = 0;
        while (pending.Count > 0)
        {
            if (Stopwatch.GetElapsedTime(began).TotalMilliseconds >= 150 || messages > 65536)
                throw new IOException("Native traffic poll exceeded its bounded scan budget.");
            var length = _transport!.Receive(_buffer, 5);
            if (length == 0) continue;
            foreach (var message in DarwinTrafficProtocol.Parse(_buffer.AsSpan(0, length)))
            {
                messages++;
                ProcessMessage(message, pending, rejected, query);
            }
        }
        return rejected;
    }

    private void Apply(MacTrafficUpdate update)
    {
        if (update.Lost) Loss();
        if (update.Source == 0 || update.Started == 0 || update.Started > update.Observed ||
            update.Observed > _transport!.ContinuousTimestamp)
            throw new InvalidDataException("Invalid native traffic source timestamps.");
        _sources.TryGetValue(update.Source, out var previous);
        if (previous is null && _sources.Count >= _maximumSources)
        { Capacity(); return; }
        var key = ResolveOwner(update, previous, out var metadata);
        if (key is null) _reasons |= ProcessNetworkIncompleteReason.OwnershipUnavailable;
        if (FindTotal(ref key, metadata) is { } total) ApplyCounters(total, previous, update, key);
        _sources[update.Source] = new(update, key, update.Closing);
    }

    private OwnerKey? ResolveOwner(MacTrafficUpdate update, Source? previous, out MacTrafficOwner? metadata)
    {
        OwnerKey? key = null; metadata = null;
        if (_owners.TryGetValue(update.ProcessId, out var owner))
        {
            if (!owner.Attempted)
            {
                owner.Native = _ownership.Verify(owner.Process);
                owner.Attempted = true;
                _owners[update.ProcessId] = owner;
            }
            if (owner.Native is { } native && native.UniqueId == update.UniqueId && native.ExecutableUuid == update.ExecutableUuid)
            {
                key = new(owner.Process.Identity, owner.Process.ImagePath, update.ExecutableUuid);
                metadata = new(owner.Process.Identity, owner.Process.Name, owner.Process.ImagePath,
                    owner.Process.StartedAtUtc, update.ExecutableUuid);
                _current.Add(key.Value);
            }
        }
        // A final update can outlive its process. Only a previously verified source can keep that attribution.
        else if (previous is not null && SameOwner(previous.Update, update)) key = previous.Owner;
        return key;
    }

    private Total? FindTotal(ref OwnerKey? key, MacTrafficOwner? metadata)
    {
        if (key is not { } ownerKey) return null;
        if (!_totals.TryGetValue(ownerKey, out var total))
        {
            if (_totals.Count >= _maximumOwners) { Capacity(); key = null; }
            else if (metadata is not null) _totals.Add(ownerKey, total = new(metadata));
        }
        return total;
    }

    private void ApplyCounters(Total total, Source? previous, MacTrafficUpdate update, OwnerKey? key)
    {
        var sameOwner = previous is not null && previous.Owner == key && SameOwner(previous.Update, update);
        var (received, sent) = CounterDelta(previous, update, sameOwner);
        if (previous is null ? update.Started < _previousContinuous : !sameOwner) total.RateUnknown = true;
        // Ownership changes always start a baseline, even for a flow created in this session.
        Add(total, received, sent, sameOwner || previous is null && update.Started >= _previousContinuous);
    }

    private (ulong Received, ulong Sent) CounterDelta(Source? previous, MacTrafficUpdate update, bool sameOwner)
    {
        if (sameOwner)
        {
            if (update.Received >= previous!.Update.Received && update.Sent >= previous.Update.Sent)
                return (update.Received - previous.Update.Received, update.Sent - previous.Update.Sent);
            _reasons |= ProcessNetworkIncompleteReason.InvalidEvent; _interrupted = true;
        }
        else if (previous is null && update.Started >= _started) return (update.Received, update.Sent);
        return (0, 0);
    }

    private static bool SameOwner(MacTrafficUpdate a, MacTrafficUpdate b) => a.Provider == b.Provider &&
        a.ProcessId == b.ProcessId && a.UniqueId == b.UniqueId && a.ExecutableUuid == b.ExecutableUuid && a.Started == b.Started;
    private void Capacity() { _capacityExceeded = true; _reasons |= ProcessNetworkIncompleteReason.CapacityExceeded; }
    private void Loss() { _reasons |= ProcessNetworkIncompleteReason.NativeLoss; _interrupted = true; }
    private void Add(Total total, ulong received, ulong sent, bool timed)
    {
        long Sum(long before, ulong delta)
        {
            if (delta > (ulong)(long.MaxValue - before)) { Capacity(); return long.MaxValue; }
            return before + (long)delta;
        }
        total.Received = Sum(total.Received, received); total.Sent = Sum(total.Sent, sent);
        if (timed)
        { total.ReceivedDelta = Sum(total.ReceivedDelta, received); total.SentDelta = Sum(total.SentDelta, sent); }
    }
    private MacTrafficSnapshot Snapshot(bool valid, string? error)
    {
        var now = _clock.GetTimestamp(); var wall = _clock.GetUtcNow();
        var elapsed = _hasPrevious ? _clock.GetElapsedTime(_previousAt, now).TotalSeconds : 0;
        var wallElapsed = _hasPrevious ? (wall - _previousWall).TotalSeconds : 0;
        var interval = _hasPrevious && elapsed is > 0 and <= 2.5 && wallElapsed is > 0 and <= 2.5;
        if (_hasPrevious && !interval) _reasons |= ProcessNetworkIncompleteReason.ClockDiscontinuity;
        var quality = SnapshotQuality(valid);
        var rates = valid && _lastValid && interval && !_interrupted;
        if (rates) AccumulateIntervals();
        if (valid) VerifyCurrentOwners();
        var readings = _totals.Select(pair => SnapshotReading(pair.Key, pair.Value, rates, elapsed)).ToArray();
        _previousContinuous = _transport?.ContinuousTimestamp ?? 0;
        _previousAt = now; _previousWall = wall; _hasPrevious = true; _lastValid = valid && !_interrupted;
        return new(now, _clock.TimestampFrequency, quality, _reasons, readings, error);
    }
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true; _transport?.Dispose(); _transport = null;
        _sources.Clear(); _totals.Clear(); _owners.Clear(); _current.Clear();
    }
    public void MarkGap()
    {
        _lastValid = false;
        _reasons |= ProcessNetworkIncompleteReason.ClockDiscontinuity;
    }
    private readonly record struct OwnerKey(ProcessLifetimeIdentity Identity, string Path, Guid Uuid);
    private sealed record Source(MacTrafficUpdate Update, OwnerKey? Owner, bool Closing);
    private sealed class Total(MacTrafficOwner owner)
    {
        internal readonly MacTrafficOwner Owner = owner;
        internal long Received, Sent, ReceivedDelta, SentDelta, IntervalReceived, IntervalSent;
        internal bool RateUnknown;
    }

    private ProcessNetworkQuality SnapshotQuality(bool valid)
    {
        var quality = ProcessNetworkQuality.Provisional | ProcessNetworkQuality.Incomplete;
        if (!valid) quality |= ProcessNetworkQuality.Unavailable;
        if (!_hasPrevious) quality |= ProcessNetworkQuality.WarmingUp;
        if (_capacityExceeded) quality |= ProcessNetworkQuality.CapacityExceeded;
        return quality;
    }

    private void AccumulateIntervals()
    {
        foreach (var total in _totals.Values)
        {
            long Sum(long before, long delta)
            { if (delta > long.MaxValue - before) { Capacity(); return long.MaxValue; } return before + delta; }
            total.IntervalReceived = Sum(total.IntervalReceived, total.ReceivedDelta);
            total.IntervalSent = Sum(total.IntervalSent, total.SentDelta);
        }
    }

    private void VerifyCurrentOwners()
    {
        // Previously observed, still-verified executables with no active flow have measured zero deltas.
        foreach (var pair in _totals)
            if (_owners.TryGetValue(pair.Key.Identity.ProcessId, out var owner) &&
                owner.Process.Identity == pair.Key.Identity && owner.Process.ImagePath == pair.Key.Path)
            {
                if (!owner.Attempted)
                {
                    owner.Native = _ownership.Verify(owner.Process); owner.Attempted = true;
                    _owners[pair.Key.Identity.ProcessId] = owner;
                }
                if (owner.Native?.ExecutableUuid == pair.Key.Uuid) _current.Add(pair.Key);
            }
    }

    private MacTrafficReading SnapshotReading(OwnerKey key, Total total, bool rates, double elapsed)
    {
        var current = _current.Contains(key);
        var measured = rates && current && !total.RateUnknown;
        return new(total.Owner, total.Received, total.Sent,
            measured ? total.ReceivedDelta / elapsed : null, measured ? total.SentDelta / elapsed : null,
            current, total.IntervalReceived, total.IntervalSent);
    }
    private void ProcessMessage(MacTrafficMessage message, HashSet<ulong> pending, HashSet<ulong> rejected, byte[]? query)
    {
        if ((message.Flags & 8) != 0) Loss();
        if (message.Update is { } update) Apply(update);
        else if (message.Type == 10002)
        {
            if (_sources.Remove(message.Source, out var removed) && !removed.Closing)
                Loss();
        }
        else if (pending.Contains(message.Context))
        {
            if (message.Type == 1) { rejected.Add(message.Context); pending.Remove(message.Context); }
            else if (message.Type == 0 && (message.Flags & 2) != 0)
            {
                if (query is null) throw new InvalidDataException("Unexpected subscription continuation.");
                _transport!.Send(query);
            }
            else if (message.Type == 0) pending.Remove(message.Context);
        }
        else if (message.Type == 1) Loss();
    }
}

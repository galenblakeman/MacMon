using System.Diagnostics;
using MonCore.Monitoring;

namespace MonCore.MacOS;

/// <summary>macOS system and process collector. Unavailable measurements remain explicitly unavailable.</summary>
public sealed class MacFrameSource : IFrameSource
{
    private readonly IMacSystemReader _reader;
    private readonly IMacSensorReader _sensors;
    private readonly IMacDiskSensorReader _diskSensors;
    public MacDiskSensorSnapshot DiskSensors => _diskSensors.Snapshot;
    private void ConfigureDiskSensors() => _diskSensors.Configure(HardwareSensorsEnabled,
        MacDiskSensorTarget.Resolve(Volatile.Read(ref _activity), PrimaryDiskId),
        MacDiskSensorTarget.Resolve(Volatile.Read(ref _activity), SecondaryDiskId));
    public bool HardwareSensorsEnabled
    {
        get => _sensors.Enabled;
        set { _sensors.Enabled = value; ConfigureDiskSensors(); }
    }
    public MacSensorSnapshot Sensors => _sensors.Snapshot;
    public void RetrySensors() { _sensors.Retry(); _diskSensors.Retry(); }
    private readonly IMacProcessReader? _processReader;
    private readonly IMacConnectionsReader? _connections;
    private readonly Func<IMacTrafficReader> _createTraffic;
    private IMacTrafficReader? _traffic;
    private Guid _trafficSession;
    private bool _trafficEnabled;
    private int _trafficRevision, _observedTrafficRevision;
    public bool PerAppTrafficEnabled
    {
        get => Volatile.Read(ref _trafficEnabled);
        set
        {
            if (Volatile.Read(ref _trafficEnabled) == value) return;
            Volatile.Write(ref _trafficEnabled, value);
            Interlocked.Increment(ref _trafficRevision);
        }
    }
    private string[] _probeTargets = [];
    private int _probeRevision, _observedProbeRevision;
    private readonly MacNetworkProbeSampler _probes = new(TimeProvider.System, MacNetworkProbeSampler.ProbeAsync);
    public IReadOnlyList<string> NetworkProbeTargets
    {
        get => Array.AsReadOnly(Volatile.Read(ref _probeTargets));
        set
        {
            var targets = value.ToArray();
            if (targets.Length > NetworkProbeReading.MaximumTargets || targets.Any(t => !NetworkProbeReading.IsValidTarget(t)) ||
                targets.Distinct(StringComparer.OrdinalIgnoreCase).Count() != targets.Length)
                throw new ArgumentException("Invalid network probe targets.", nameof(value));
            Volatile.Write(ref _probeTargets, targets); Interlocked.Increment(ref _probeRevision);
        }
    }
    private NetworkProbeReading? CaptureProbe()
    {
        var revision = Volatile.Read(ref _probeRevision);
        if (revision != _observedProbeRevision) { _probes.Invalidate(); _observedProbeRevision = revision; }
        return _probes.Capture(Volatile.Read(ref _probeTargets));
    }
    private Dictionary<ProcessLifetimeIdentity, MacProcessObservation> _previousProcesses = [];
    private SystemObservation? _previous;
    private readonly MacNetworkSession _networkSession = new();
    private bool _disposed;
    private readonly double _maximumInterval;

    public MacFrameSource() : this(new DarwinSystemReader(), new MacProcessReader(), new MacConnectionsReader()) { }

    internal MacFrameSource(IMacSystemReader reader, IMacProcessReader? processReader = null, IMacConnectionsReader? connections = null,
        Func<IMacTrafficReader>? createTraffic = null, IMacSensorReader? sensors = null, IMacDiskSensorReader? diskSensors = null, double maximumInterval = 2.5)
    {
        _maximumInterval = maximumInterval;
        _reader = reader;
        _sensors = sensors ?? new MacSensorReader();
        _diskSensors = diskSensors ?? new MacDiskSensorReader();
        _processReader = processReader;
        _connections = connections;
        _createTraffic = createTraffic ?? (() => new MacTrafficReader());
    }

    private string? _gpuId;
    private IReadOnlyList<MacGpuChoice> _gpuChoices = [];
    public string? GpuId { get => Volatile.Read(ref _gpuId); set => Volatile.Write(ref _gpuId, value); }
    public IReadOnlyList<MacGpuChoice> GpuChoices => Volatile.Read(ref _gpuChoices);
    private string? _primaryDiskId, _secondaryDiskId;
    private MacDiskCounters? _priorPrimaryDisk, _priorSecondaryDisk;
    public string? PrimaryDiskId { get => Volatile.Read(ref _primaryDiskId); set { Volatile.Write(ref _primaryDiskId, value); ConfigureDiskSensors(); } }
    public string? SecondaryDiskId { get => Volatile.Read(ref _secondaryDiskId); set { Volatile.Write(ref _secondaryDiskId, value); ConfigureDiskSensors(); } }
    public IReadOnlyList<MacDiskChoice> DiskChoices => Volatile.Read(ref _activity).Disks
        .GroupBy(d => d.Id).Where(g => g.Count() == 1).Select(g => new MacDiskChoice(g.Key, g.First().Name)).ToArray();
    private MacVolumeSnapshot _volume = new("/System/Volumes/Data", null, null);
    public MacVolumeSnapshot Volume => Volatile.Read(ref _volume);
    private MacGpuPowerSnapshot _gpuPower = new(0, "", null);
    public MacGpuPowerSnapshot GpuPower => Volatile.Read(ref _gpuPower);
    private string? _networkId;
    public string? NetworkInterfaceId { get => Volatile.Read(ref _networkId); set => Volatile.Write(ref _networkId, value); }
    private MacActivitySnapshot _activity = MacActivitySnapshot.Empty;
    public IReadOnlyList<MacNetworkChoice> NetworkInterfaces => Volatile.Read(ref _activity).Interfaces;

    public MacMemorySnapshot Memory => Volatile.Read(ref _memory);
    private MacMemorySnapshot _memory = new(null, null, null, "Unavailable");

    public static ProcessIdentityPolicy IdentityPolicy => ProcessIdentityPolicy.ExactPaths;

    public CollectorCapabilities Capabilities { get; } = new(
        SystemMetricCapabilities.Cpu | SystemMetricCapabilities.Memory | SystemMetricCapabilities.Disk | SystemMetricCapabilities.Network | SystemMetricCapabilities.Gpu,
        ProcessMetricCapabilities.Cpu | ProcessMetricCapabilities.ResidentMemory |
        ProcessMetricCapabilities.Threads | ProcessMetricCapabilities.ExecutablePath | ProcessMetricCapabilities.Io | ProcessMetricCapabilities.Gpu, ProcessActionCapabilities.Terminate);

    public CapturedFrame Capture(SamplingOptions options)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_reader is IMacGpuSelection selection) selection.SelectedGpuId = GpuId;
        var current = _reader.Read(options.PrimaryDrive ?? "/System/Volumes/Data", NetworkInterfaceId);
        Volatile.Write(ref _memory, current.Memory);
        Volatile.Write(ref _activity, current.Activity);
        Volatile.Write(ref _volume, new(current.VolumePath, current.VolumeFreeBytes, current.VolumeTotalBytes));
        var networkSession = _networkSession.Observe(current.Activity);
        var primarySelection = PrimaryDiskId; var secondarySelection = SecondaryDiskId;
        var primaryDisk = MacDiskSelection.Resolve(current.Activity, primarySelection, true);
        var secondaryDisk = MacDiskSelection.Resolve(current.Activity, secondarySelection, false);
        Volatile.Write(ref _gpuChoices, current.GpuChoices);
        var batch = _processReader?.Read() ?? new MacProcessBatch([], 0);
        var before = _previous;
        _previous = current;
        var (seconds, intervalValid) = SampleInterval(before, current);
        var (cpu, kernel) = CpuPercents(before, current, intervalValid);
        var processes = ReadProcesses(batch, current.LogicalProcessors, intervalValid);

        // Replacing the map drops exited, denied and reused lifetimes; failures require a fresh baseline.
        _previousProcesses = batch.Processes.ToDictionary(process => process.Identity);
        var sample = new MonitorSample(current.Timestamp, cpu, processes,
            batch.UnavailableProcesses + processes.Count(process => !process.CpuAvailable),
            IsGap: !intervalValid, MonotonicTimestamp: current.MonotonicTimestamp)
        {
            LogicalProcessorPercents = ProcessorPercents(before?.ProcessorCounters, current.ProcessorCounters, intervalValid),
            IndependentProcessReadings = true,
            IntervalSeconds = intervalValid ? seconds : 0,
            IntervalCpuTicks = !intervalValid ? 0 : checked((long)Math.Round(
                seconds * TimeSpan.TicksPerSecond * current.LogicalProcessors)),
            Resources = CreateResources(before, current, kernel, batch, processes.Count, primaryDisk, secondaryDisk, networkSession, seconds, intervalValid)
        };
        sample = ApplySensors(sample, before, current, intervalValid, primarySelection, secondarySelection);
        Volatile.Write(ref _gpuPower, new(current.MonotonicTimestamp, current.Gpu.Id,
            DarwinGpuPower.Calculate(before?.GpuEnergy, current.GpuEnergy, current.Gpu.Id, intervalValid)));
        _priorPrimaryDisk = primaryDisk; _priorSecondaryDisk = secondaryDisk;
        // Baseline and wake gaps are expected. A failed native CPU read is reported separately.
        return new CapturedFrame(sample, Error: current.Cpu is null ? SamplingError.CpuUnavailable :
            !batch.EnumerationAvailable ? SamplingError.ProcessesUnavailable : null)
        { Connections = ReadConnections(batch), ObservedNetwork = ReadTraffic(batch) };
    }

    private (double Seconds, bool Valid) SampleInterval(SystemObservation? before, SystemObservation current)
    {
        var seconds = before is null ? 0 :
            (current.MonotonicTimestamp - before.MonotonicTimestamp) / (double)Stopwatch.Frequency;
        // Some macOS monotonic clocks stop during sleep. Wall time is only a discontinuity check,
        // never the rate denominator; a clock change simply starts another baseline.
        var wallSeconds = before is null ? 0 : (current.Timestamp - before.Timestamp).TotalSeconds;
        return (seconds, before is not null && seconds > 0 && seconds <= _maximumInterval && wallSeconds > 0 && wallSeconds <= _maximumInterval);
    }

    private static (double? Cpu, double? Kernel) CpuPercents(SystemObservation? before, SystemObservation current, bool intervalValid)
    {
        double? cpu = null;
        double? kernel = null;
        if (intervalValid && before!.Cpu is { } prior && current.Cpu is { } after)
        {
            // Darwin exposes 32-bit cumulative counters. Unsigned subtraction handles one rollover.
            var user = unchecked(after.User - prior.User);
            var system = unchecked(after.System - prior.System);
            var idle = unchecked(after.Idle - prior.Idle);
            var nice = unchecked(after.Nice - prior.Nice);
            var total = (ulong)user + system + idle + nice;
            if (total > 0)
            {
                cpu = 100d * ((ulong)user + system + nice) / total;
                kernel = 100d * system / total;
            }
        }

        return (cpu, kernel);
    }

    private List<ProcessUsage> ReadProcesses(MacProcessBatch batch, int logicalProcessors, bool intervalValid)
    {
        var processes = new List<ProcessUsage>(batch.Processes.Count);
        foreach (var process in batch.Processes)
        {
            var processCpu = ProcessCpu(process, logicalProcessors, intervalValid);
            var io = ProcessIo(process, intervalValid);
            processes.Add(new ProcessUsage(process.Identity.ProcessId, process.Identity.StartToken,
                process.Name, processCpu ?? 0, process.ResidentBytes)
            {
                LifetimeDomain = process.Identity.Domain,
                StartedAtUtc = process.StartedAtUtc,
                CpuAvailable = processCpu is not null,
                ImagePath = process.ImagePath,
                ParentProcessId = process.ParentProcessId,
                ThreadCount = process.ThreadCount,
                GpuPercent = intervalValid && _previousProcesses.TryGetValue(process.Identity, out var prior)
                    ? DarwinProcessGpuReader.Percent(prior.Gpu, process.Gpu) : null,
                IoBytesPerSecond = io
            });
        }

        return processes;
    }

    private double? ProcessCpu(MacProcessObservation process, int logicalProcessors, bool intervalValid)
    {
        if (intervalValid && process.CpuNanoseconds is { } total &&
            _previousProcesses.TryGetValue(process.Identity, out var previous) &&
            previous.CpuNanoseconds is { } priorCpu && total >= priorCpu)
        {
            var elapsed = (process.MonotonicTimestamp - previous.MonotonicTimestamp) / (double)Stopwatch.Frequency;
            if (elapsed is > 0 and <= 2.5)
                return Math.Clamp((total - priorCpu) / (elapsed * 1_000_000_000d * logicalProcessors) * 100, 0, 100);
        }
        return null;
    }

    private double? ProcessIo(MacProcessObservation process, bool intervalValid)
    {
        if (intervalValid && _previousProcesses.TryGetValue(process.Identity, out var previous))
        {
            var elapsed = (process.MonotonicTimestamp - previous.MonotonicTimestamp) / (double)Stopwatch.Frequency;
            if (elapsed is > 0 and <= 2.5)
                return ResourceRates.PerSecond(previous.DiskReadBytes, process.DiskReadBytes, elapsed) +
                    ResourceRates.PerSecond(previous.DiskWriteBytes, process.DiskWriteBytes, elapsed);
        }
        return null;
    }

    private ResourceSample CreateResources(SystemObservation? before, SystemObservation current, double? kernel, MacProcessBatch batch,
        int processCount, MacDiskCounters primaryDisk, MacDiskCounters secondaryDisk, (ulong? Received, ulong? Sent) networkSession,
        double seconds, bool intervalValid) => new()
    {
        NetworkProbe = CaptureProbe(),
        GpuPercent = current.Gpu.Percent, GpuId = current.Gpu.Id, GpuName = current.Gpu.Name,
        GpuEngine = "Device", GpuSharedMemoryUsedBytes = current.Gpu.UsedBytes,
        CpuKernelPercent = kernel,
        CpuClockMhz = intervalValid ? current.CpuClockMhz : null,
        TotalMemoryBytes = current.TotalMemoryBytes,
        UsedMemoryBytes = current.Memory.UsedBytes,
        AvailableMemoryBytes = current.Memory.UsedBytes is { } used && current.TotalMemoryBytes is { } totalMemory
            ? totalMemory - used : null,
        CachedBytes = current.Memory.CachedBytes,
        ProcessCount = batch.EnumerationAvailable ? checked((uint)(processCount + batch.UnavailableProcesses)) : null,
        DiskName = primaryDisk.Name,
        DiskTotalBytes = primaryDisk.Size,
        DiskResponseSeconds = MacDiskSelection.ResponseSeconds(_priorPrimaryDisk, primaryDisk, intervalValid),
        DiskActivePercent = MacDiskSelection.ActivityPercent(_priorPrimaryDisk, primaryDisk, seconds, intervalValid),
        DiskReadBytesPerSecond = MacDiskSelection.Rate(_priorPrimaryDisk, primaryDisk, seconds, intervalValid, true),
        DiskWriteBytesPerSecond = MacDiskSelection.Rate(_priorPrimaryDisk, primaryDisk, seconds, intervalValid, false),
        NetworkId = current.Activity.NetworkId,
        NetworkName = current.Activity.NetworkName,
        LinkBitsPerSecond = current.Activity.LinkBitsPerSecond,
        ReceivedBytesSinceStart = networkSession.Received,
        SentBytesSinceStart = networkSession.Sent,
        ReceiveBytesPerSecond = NetworkRate(before, current, seconds, intervalValid, true),
        SendBytesPerSecond = NetworkRate(before, current, seconds, intervalValid, false),
        SecondaryDiskName = secondaryDisk.Name,
        SecondaryDiskTotalBytes = secondaryDisk.Size,
        SecondaryDiskResponseSeconds = MacDiskSelection.ResponseSeconds(_priorSecondaryDisk, secondaryDisk, intervalValid),
        SecondaryDiskActivePercent = MacDiskSelection.ActivityPercent(_priorSecondaryDisk, secondaryDisk, seconds, intervalValid),
        SecondaryDiskReadBytesPerSecond = MacDiskSelection.Rate(_priorSecondaryDisk, secondaryDisk, seconds, intervalValid, true),
        SecondaryDiskWriteBytesPerSecond = MacDiskSelection.Rate(_priorSecondaryDisk, secondaryDisk, seconds, intervalValid, false)
    };

    private MonitorSample ApplySensors(MonitorSample sample, SystemObservation? before, SystemObservation current, bool intervalValid,
        string? primarySelection, string? secondarySelection)
    {
        if (HardwareSensorsEnabled) sample = sample with { Resources = Sensors.Apply(sample.Resources, current.Gpu.CanUseSensorTemperature) };
        ConfigureDiskSensors();
        if (before is not null && !intervalValid) _diskSensors.Retry();
        if (HardwareSensorsEnabled)
            sample = sample with { Resources = DiskSensors.Apply(sample.Resources,
                MacDiskSensorTarget.Resolve(current.Activity, primarySelection), MacDiskSensorTarget.Resolve(current.Activity, secondarySelection),
                Stopwatch.GetTimestamp(), DateTimeOffset.UtcNow) };
        return sample;
    }

    private ProcessNetworkFrame? ReadTraffic(MacProcessBatch batch)
    {
        var revision = Volatile.Read(ref _trafficRevision);
        if (_observedTrafficRevision != revision)
        {
            _traffic?.Dispose(); _traffic = null; _trafficSession = Guid.Empty;
            _observedTrafficRevision = revision;
        }
        if (!PerAppTrafficEnabled)
        {
            _traffic?.Dispose(); _traffic = null; _trafficSession = Guid.Empty;
            return null;
        }
        MacTrafficSnapshot snapshot;
        try
        {
            if (_traffic is null) { _trafficSession = Guid.NewGuid(); _traffic = _createTraffic(); }
            snapshot = _traffic.Read(batch);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or
            PlatformNotSupportedException or DllNotFoundException or EntryPointNotFoundException)
        {
            snapshot = new(Stopwatch.GetTimestamp(), Stopwatch.Frequency,
                ProcessNetworkQuality.Unavailable | ProcessNetworkQuality.Incomplete,
                ProcessNetworkIncompleteReason.NativeLoss, [], ex.Message);
        }
        var readings = snapshot.Processes.Select(reading => new ProcessNetworkReading(reading.Owner.Identity.ProcessId,
            reading.Owner.Identity.StartToken, reading.ReceivedBytes, reading.SentBytes,
            reading.ReceiveBytesPerSecond, reading.SendBytesPerSecond)
        { LifetimeDomain = reading.Owner.Identity.Domain, ImagePath = reading.Owner.ImagePath,
            ExecutableUuid = reading.Owner.ExecutableUuid, IsCurrent = reading.IsCurrent,
            IntervalReceivedBytes = reading.IntervalReceivedBytes, IntervalSentBytes = reading.IntervalSentBytes }).ToArray();
        var owners = snapshot.Processes.Select(reading => new ProcessUsage(reading.Owner.Identity.ProcessId,
            reading.Owner.Identity.StartToken, reading.Owner.Name, 0)
        { LifetimeDomain = reading.Owner.Identity.Domain, ImagePath = reading.Owner.ImagePath,
            StartedAtUtc = reading.Owner.StartedAtUtc, CpuAvailable = false }).ToArray();
        return new(snapshot.Timestamp, snapshot.Frequency, snapshot.Quality, readings)
        { Owners = owners, ObservationSessionId = _trafficSession, IncompleteReasons = snapshot.IncompleteReasons,
            CurrentLifetimes = readings.Where(reading => reading.IsCurrent == true).Select(reading => reading.Identity).ToHashSet() };
    }

    private NetworkConnectionsFrame? ReadConnections(MacProcessBatch batch)
    {
        try { return _connections?.Read(batch); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or DllNotFoundException or EntryPointNotFoundException)
        {
            // Optional endpoint discovery must not discard CPU, memory or process observations.
            return new([], new(false), new(false)) { LifetimeDomain = ProcessLifetimeIdentity.UnixMicroseconds,
                Incomplete = true, ObservedMonotonicTimestamp = Stopwatch.GetTimestamp() };
        }
    }

    internal static IReadOnlyList<double?>? ProcessorPercents(IReadOnlyList<CpuCounters>? before,
        IReadOnlyList<CpuCounters>? current, bool intervalValid)
    {
        if (current is null || current.Count is 0 or > 256) return null;
        var result = new double?[current.Count];
        if (!intervalValid || before?.Count != current.Count) return result;
        for (var i = 0; i < result.Length; i++)
        {
            var user = unchecked(current[i].User - before[i].User);
            var system = unchecked(current[i].System - before[i].System);
            var idle = unchecked(current[i].Idle - before[i].Idle);
            var nice = unchecked(current[i].Nice - before[i].Nice);
            var total = (ulong)user + system + idle + nice;
            if (total > 0) result[i] = 100d * ((ulong)user + system + nice) / total;
        }
        return result;
    }

    private static double? NetworkRate(SystemObservation? before, SystemObservation current, double seconds, bool valid, bool receive) =>
        valid && before is not null && current.Activity.NetworkId.Length > 0 && before.Activity.NetworkId == current.Activity.NetworkId
            ? ResourceRates.PerSecond(receive ? before.Activity.Received : before.Activity.Sent,
                receive ? current.Activity.Received : current.Activity.Sent, seconds) : null;

    public void Reset()
    {
        _previous = null;
        Volatile.Write(ref _gpuPower, new(0, "", null));
        _priorPrimaryDisk = _priorSecondaryDisk = null;
        _previousProcesses.Clear();
        _diskSensors.Retry();
        // A failed resource capture drops interval baselines, not the user's observed traffic session.
        _traffic?.MarkGap();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _probes.Dispose();
        _sensors.Dispose();
        _diskSensors.Dispose();
        _reader.Dispose();
        _processReader?.Dispose();
        _traffic?.Dispose(); _traffic = null;
    }
}

internal readonly record struct CpuCounters(uint User, uint System, uint Idle, uint Nice);

internal sealed record SystemObservation(
    DateTimeOffset Timestamp, long MonotonicTimestamp, CpuCounters? Cpu, int LogicalProcessors,
    ulong? TotalMemoryBytes, string VolumePath, ulong? VolumeFreeBytes, ulong? VolumeTotalBytes)
{
    public IReadOnlyList<CpuCounters>? ProcessorCounters { get; init; }
    public MacGpuEnergySnapshot? GpuEnergy { get; init; }
    public IReadOnlyList<MacGpuChoice> GpuChoices { get; init; } = [];
    public MacGpuSnapshot Gpu { get; init; } = MacGpuSnapshot.Empty;
    public double? CpuClockMhz { get; init; }
    public MacActivitySnapshot Activity { get; init; } = MacActivitySnapshot.Empty;
    public MacMemorySnapshot Memory { get; init; } = new(null, null, null, "Unavailable");
}

internal interface IMacSystemReader : IDisposable
{
    SystemObservation Read(string volumePath, string? networkId = null);
}

public sealed record MacVolumeSnapshot(string Path, ulong? FreeBytes, ulong? TotalBytes);

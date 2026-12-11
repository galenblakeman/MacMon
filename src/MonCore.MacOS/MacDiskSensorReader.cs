using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using MonCore.Monitoring;

namespace MonCore.MacOS;

public enum MacDiskSensorStatus { Off, NotSelected, Starting, Monitoring, Unsupported, AccessDenied, Unavailable }
public sealed record MacDiskSensorTarget(string DeviceId, ulong DriverRegistryId, ulong MediaRegistryId)
{
    internal static MacDiskSensorTarget? Resolve(MacActivitySnapshot activity, string? selection)
    {
        if (selection is null) return null; // Aggregate is intentionally not a temperature source.
        var matches = activity.Disks.Where(d => d.Id == selection).Take(2).ToArray();
        return matches is [{ DriverRegistryId: > 0, MediaRegistryId: > 0 } disk]
            ? new(disk.Id, disk.DriverRegistryId, disk.MediaRegistryId) : null;
    }
}
public sealed record MacDiskSensorObservation(MacDiskSensorTarget? Target, Guid Generation, MacDiskSensorStatus Status,
    double? Celsius, long ObservedAt, DateTimeOffset ObservedUtc)
{
    public bool IsFresh(long now, DateTimeOffset utcNow) => Status == MacDiskSensorStatus.Monitoring &&
        ThermalHistory.IsTemperature(Celsius) && ObservedAt > 0 && now >= ObservedAt &&
        (now - ObservedAt) / (double)Stopwatch.Frequency < 30 && (utcNow - ObservedUtc).TotalSeconds is >= 0 and < 30;
    internal MacDiskSensorObservation At(long now, DateTimeOffset utcNow) => Status != MacDiskSensorStatus.Monitoring || IsFresh(now, utcNow)
        ? this : this with { Status = MacDiskSensorStatus.Unavailable, Celsius = null };
    internal DiskTemperatureReading? Reading(MacDiskSensorTarget? expected, long now, DateTimeOffset utcNow) =>
        expected is not null && Target == expected && IsFresh(now, utcNow) && Generation != Guid.Empty
            ? new(Generation, expected.DeviceId, $"nvme/{expected.DriverRegistryId}/{expected.MediaRegistryId}/composite", "NVMe SMART", Celsius!.Value) : null;
    internal static MacDiskSensorObservation Empty(MacDiskSensorStatus status, MacDiskSensorTarget? target = null) =>
        new(target, Guid.Empty, status, null, 0, default);
}
public sealed record MacDiskSensorSnapshot(MacDiskSensorObservation Primary, MacDiskSensorObservation Secondary)
{
    public static MacDiskSensorSnapshot Off { get; } = new(MacDiskSensorObservation.Empty(MacDiskSensorStatus.Off), MacDiskSensorObservation.Empty(MacDiskSensorStatus.Off));
    internal ResourceSample Apply(ResourceSample resource, MacDiskSensorTarget? primary, MacDiskSensorTarget? secondary, long now, DateTimeOffset utcNow)
    {
        var first = Primary.Reading(primary, now, utcNow);
        var second = Secondary.Reading(secondary, now, utcNow);
        return resource with { DiskTemperature = first, SecondaryDiskTemperature = second,
            DiskTemperatureCelsius = first?.Celsius, SecondaryDiskTemperatureCelsius = second?.Celsius };
    }
}
public interface IMacDiskSensorReader : IDisposable
{
    void Configure(bool enabled, MacDiskSensorTarget? primary, MacDiskSensorTarget? secondary);
    MacDiskSensorSnapshot Snapshot { get; }
    void Retry();
}

/// <summary>At most two isolated, read-only SMART queries every ten seconds. Capture never waits for disk I/O.</summary>
public sealed class MacDiskSensorReader : IMacDiskSensorReader
{
    private readonly object _gate = new();
    private readonly string _helper;
    private CancellationTokenSource? _cancel;
    private Task _worker = Task.CompletedTask;
    private MacDiskSensorSnapshot _snapshot = MacDiskSensorSnapshot.Off;
    private MacDiskSensorTarget? _primary, _secondary;
    private bool _enabled, _disposed;
    public MacDiskSensorReader() : this(Path.Combine(AppContext.BaseDirectory, "MacMonDiskSensorHelper")) { }
    internal MacDiskSensorReader(string helper) => _helper = helper;
    internal Task Completion { get { lock (_gate) return _worker; } }
    public MacDiskSensorSnapshot Snapshot
    {
        get
        {
            var snapshot = Volatile.Read(ref _snapshot);
            var now = Stopwatch.GetTimestamp(); var utc = DateTimeOffset.UtcNow;
            var first = snapshot.Primary.At(now, utc); var second = snapshot.Secondary.At(now, utc);
            return ReferenceEquals(first, snapshot.Primary) && ReferenceEquals(second, snapshot.Secondary) ? snapshot : new(first, second);
        }
    }
    public void Configure(bool enabled, MacDiskSensorTarget? primary, MacDiskSensorTarget? secondary)
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_enabled == enabled && _primary == primary && _secondary == secondary) return;
            _enabled = enabled; _primary = primary; _secondary = secondary; Restart();
        }
    }
    public void Retry() { lock (_gate) if (!_disposed && _enabled) Restart(); }
    private void Restart()
    {
        var previousCancel = _cancel; previousCancel?.Cancel();
        var previous = _worker;
        var primary = _primary; var secondary = _secondary;
        var cancel = _enabled && (primary is not null || secondary is not null) ? new CancellationTokenSource() : null;
        _cancel = cancel;
        MacDiskSensorObservation Initial(MacDiskSensorTarget? target) => MacDiskSensorObservation.Empty(
            !_enabled ? MacDiskSensorStatus.Off : target is null ? MacDiskSensorStatus.NotSelected : MacDiskSensorStatus.Starting, target);
        Volatile.Write(ref _snapshot, new(Initial(primary), Initial(secondary)));
        _worker = Task.Run(async () =>
        {
            await previous.ConfigureAwait(false); previousCancel?.Dispose();
            if (cancel is not null) await Run(primary, secondary, cancel).ConfigureAwait(false);
        });
    }
    private void Publish(MacDiskSensorObservation observation, CancellationTokenSource owner)
    {
        lock (_gate)
        {
            if (_disposed || !_enabled || !ReferenceEquals(_cancel, owner) || owner.IsCancellationRequested) return;
            var current = _snapshot;
            Volatile.Write(ref _snapshot, current with
            {
                Primary = current.Primary.Target == observation.Target ? observation : current.Primary,
                Secondary = current.Secondary.Target == observation.Target ? observation : current.Secondary
            });
        }
    }
    private async Task Run(MacDiskSensorTarget? primary, MacDiskSensorTarget? secondary, CancellationTokenSource owner)
    {
        var targets = new[] { primary, secondary }.OfType<MacDiskSensorTarget>().Distinct().ToArray();
        var token = owner.Token; var generation = Guid.NewGuid(); var lastPass = DateTimeOffset.UtcNow;
        while (!token.IsCancellationRequested)
        {
            if ((DateTimeOffset.UtcNow - lastPass).TotalSeconds is < 0 or >= 30) generation = Guid.NewGuid();
            await Task.WhenAll(targets.Select(async target => Publish(await Query(target, generation, token).ConfigureAwait(false), owner))).ConfigureAwait(false);
            lastPass = DateTimeOffset.UtcNow;
            try { await Task.Delay(TimeSpan.FromSeconds(10), token).ConfigureAwait(false); }
            catch (OperationCanceledException) { return; }
        }
    }
    private async Task<MacDiskSensorObservation> Query(MacDiskSensorTarget target, Guid generation, CancellationToken token)
    {
        var utc = DateTimeOffset.UtcNow;
        try
        {
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
            deadline.CancelAfter(TimeSpan.FromSeconds(5));
            using var process = new Process { StartInfo = new(_helper)
                { UseShellExecute = false, RedirectStandardOutput = true, CreateNoWindow = true } };
            process.StartInfo.ArgumentList.Add(target.DriverRegistryId.ToString(CultureInfo.InvariantCulture));
            process.StartInfo.ArgumentList.Add(target.MediaRegistryId.ToString(CultureInfo.InvariantCulture));
            if (!process.Start()) throw new IOException("Disk sensor helper did not start.");
            try
            {
                var read = ReadLine(process.StandardOutput, deadline.Token);
                // Also bound the caller if the platform's pipe read cannot be cancelled.
                _ = read.ContinueWith(t => { _ = t.Exception; }, TaskContinuationOptions.OnlyOnFaulted);
                var json = await read.WaitAsync(deadline.Token).ConfigureAwait(false);
                await process.WaitForExitAsync(deadline.Token).ConfigureAwait(false);
                if (process.ExitCode != 0 || (DateTimeOffset.UtcNow - utc).TotalSeconds is < 0 or >= 5)
                    throw new InvalidDataException("Incomplete or expired disk temperature acquisition.");
                return Parse(json, target, generation, Stopwatch.GetTimestamp(), DateTimeOffset.UtcNow);
            }
            finally
            {
                if (!process.HasExited) process.Kill(entireProcessTree: true);
                await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
            }
        }
        catch (Exception error) when (error is IOException or InvalidDataException or JsonException or
            OperationCanceledException or System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return new(target, generation, MacDiskSensorStatus.Unavailable, null, Stopwatch.GetTimestamp(), DateTimeOffset.UtcNow);
        }
    }
    private static async Task<string> ReadLine(StreamReader reader, CancellationToken token)
    {
        var text = new StringBuilder(); var buffer = new char[1];
        while (text.Length < 4096)
        {
            if (await reader.ReadAsync(buffer.AsMemory(), token).ConfigureAwait(false) == 0) throw new IOException("Disk helper disconnected.");
            if (buffer[0] == '\n') return text.ToString();
            text.Append(buffer[0]);
        }
        throw new InvalidDataException("Disk sensor response exceeds limit.");
    }
    internal static MacDiskSensorObservation Parse(string json, MacDiskSensorTarget target, Guid generation, long now, DateTimeOffset utc)
    {
        ValidateEnvelope(json, target, generation, now);
        var wire = JsonSerializer.Deserialize<DiskWire>(json) ?? throw new InvalidDataException("Empty disk sensor response.");
        if (target.DriverRegistryId == 0 || target.MediaRegistryId == 0 || wire.DriverId != target.DriverRegistryId || wire.MediaId != target.MediaRegistryId ||
            wire.Status is not ("Monitoring" or "Unsupported" or "AccessDenied" or "Unavailable") ||
            (wire.Status == "Monitoring" ? !ThermalHistory.IsTemperature(wire.Celsius) : wire.Celsius is not null))
            throw new InvalidDataException("Invalid disk temperature or device identity.");
        return new(target, generation, Enum.Parse<MacDiskSensorStatus>(wire.Status), wire.Celsius, now, utc);
    }
    private static void ValidateEnvelope(string json, MacDiskSensorTarget target, Guid generation, long now)
    {
        if (json.Length > 4096 || generation == Guid.Empty || now <= 0 || target.DeviceId is not { Length: > 0 and <= 256 } || target.DeviceId.Any(char.IsControl))
            throw new InvalidDataException("Invalid disk sensor envelope.");
    }
    private sealed record DiskWire(ulong DriverId, ulong MediaId, string Status, double? Celsius);
    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true; _enabled = false;
            var cancel = _cancel; _cancel = null; cancel?.Cancel();
            if (cancel is not null) _ = _worker.ContinueWith(_ => cancel.Dispose(), TaskScheduler.Default);
            Volatile.Write(ref _snapshot, MacDiskSensorSnapshot.Off);
        }
    }
}

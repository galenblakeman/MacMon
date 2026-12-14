using System.Diagnostics;
using System.Text;
using System.Text.Json;
using MonCore.Monitoring;

namespace MonCore.MacOS;

public enum MacSensorStatus { Off, Starting, Monitoring, Partial, Unsupported, AccessDenied, Unavailable }
public sealed record MacSensorTemperature(string Id, string Name, double Celsius);
public sealed record MacSensorFan(string Id, string Name, double Rpm);
public sealed record MacSensorSnapshot(MacSensorStatus Status, Guid Generation, long ObservedAt,
    MacSensorTemperature? Cpu, MacSensorTemperature? Gpu, int? FanCount, IReadOnlyList<MacSensorFan> Fans)
{
    public DateTimeOffset ObservedUtc { get; init; } = DateTimeOffset.UtcNow;
    public static MacSensorSnapshot Off { get; } = new(MacSensorStatus.Off, Guid.Empty, 0, null, null, null, []);
    public bool IsFresh(long now) => (DateTimeOffset.UtcNow - ObservedUtc).TotalSeconds is >= 0 and < 5 && ObservedAt > 0 && now >= ObservedAt &&
        (now - ObservedAt) / (double)Stopwatch.Frequency < 5;
    public MacSensorSnapshot At(long now) => Status is MacSensorStatus.Off or MacSensorStatus.Starting || IsFresh(now)
        ? this : this with { Status = MacSensorStatus.Unavailable, Cpu = null, Gpu = null, Fans = [], FanCount = null };
    public ResourceSample Apply(ResourceSample resource, bool gpuMatches = true)
    {
        var gpu = gpuMatches && Gpu is { } temperature && resource.GpuId.Length > 0
            ? new[] { new GpuThermalReading(resource.GpuId, temperature.Name, temperature.Celsius, null, null, null, null) { SensorGeneration = Generation, SensorId = temperature.Id, Source = "AppleSMC" } }
            : [];
        return resource with
        {
            CpuTemperature = Cpu is { } cpu ? new(Generation, "AppleSMC/CPU", "CPU", cpu.Id, cpu.Name, cpu.Celsius, "AppleSMC") : null,
            GpuThermals = gpu,
            HardwareFans = Fans.Select(f => new HardwareFanReading(f.Name, f.Rpm, false) { SensorId = f.Id }).ToArray()
        };
    }
}

public interface IMacSensorReader : IDisposable
{
    bool Enabled { get; set; }
    MacSensorSnapshot Snapshot { get; }
    void Retry();
}

/// <summary>One owning worker, bounded helper protocol and monotonic freshness. Capture never waits on native I/O.</summary>
public sealed class MacSensorReader : IMacSensorReader, IAsyncDisposable
{
    private readonly object _gate = new();
    private readonly string _helper;
    private CancellationTokenSource? _cancel;
    private Task _worker = Task.CompletedTask;
    private MacSensorSnapshot _snapshot = MacSensorSnapshot.Off;
    private bool _enabled, _disposed;
    public MacSensorReader() : this(Path.Combine(AppContext.BaseDirectory, "MacMonSensorHelper")) { }
    internal MacSensorReader(string helper) => _helper = helper;
    public bool Enabled
    {
        get { lock (_gate) return _enabled; }
        set
        {
            lock (_gate)
            {
                ObjectDisposedException.ThrowIf(_disposed, this);
                if (_enabled == value) return;
                _enabled = value; Restart();
            }
        }
    }
    internal Task Completion { get { lock (_gate) return _worker; } }
    public MacSensorSnapshot Snapshot => Volatile.Read(ref _snapshot).At(Stopwatch.GetTimestamp());
    public void Retry() { lock (_gate) { if (!_disposed && _enabled) Restart(); } }
    private void Restart()
    {
        var previousCancel = _cancel;
        previousCancel?.Cancel();
        var previous = _worker;
        var cancel = _enabled ? new CancellationTokenSource() : null;
        _cancel = cancel;
        Volatile.Write(ref _snapshot, MacSensorSnapshot.Off with { Status = _enabled ? MacSensorStatus.Starting : MacSensorStatus.Off });
        // Await the previous process's exit before opening a replacement connection.
        _worker = Task.Run(async () =>
        {
            await previous.ConfigureAwait(false);
            previousCancel?.Dispose();
            if (cancel is not null) await Run(cancel).ConfigureAwait(false);
        });
    }
    private void Publish(MacSensorSnapshot value, CancellationTokenSource owner)
    {
        lock (_gate) if (!_disposed && _enabled && ReferenceEquals(_cancel, owner) && !owner.IsCancellationRequested)
            Volatile.Write(ref _snapshot, value);
    }
    private async Task Run(CancellationTokenSource owner)
    {
        var token = owner.Token;
        while (!token.IsCancellationRequested)
        {
            var generation = Guid.NewGuid();
            var resume = false;
            try
            {
                using var process = new Process { StartInfo = new(_helper)
                {
                    UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true,
                    CreateNoWindow = true
                } };
                if (!process.Start()) throw new IOException("Sensor helper did not start.");
                try
                {
                    var lastRead = DateTimeOffset.UtcNow;
                    while (!token.IsCancellationRequested)
                    {
                        // Wall-clock discontinuities invalidate acquisition across sleep,
                        // including machines whose monotonic clock pauses while asleep.
                        if ((DateTimeOffset.UtcNow - lastRead).TotalSeconds is < 0 or > 5) { resume = true; break; }
                        var requestedAt = DateTimeOffset.UtcNow;
                        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
                        deadline.CancelAfter(TimeSpan.FromSeconds(5));
                        await process.StandardInput.WriteLineAsync("read".AsMemory(), deadline.Token).ConfigureAwait(false);
                        await process.StandardInput.FlushAsync(deadline.Token).ConfigureAwait(false);
                        var line = await ReadLine(process.StandardOutput, deadline.Token).ConfigureAwait(false);
                        if ((DateTimeOffset.UtcNow - requestedAt).TotalSeconds is < 0 or >= 5)
                            throw new InvalidDataException("Sensor request crossed an acquisition gap.");
                        Publish(Parse(line, generation, Stopwatch.GetTimestamp()), owner);
                        lastRead = DateTimeOffset.UtcNow;
                        await Task.Delay(TimeSpan.FromSeconds(2), token).ConfigureAwait(false);
                    }
                }
                finally
                {
                    if (!process.HasExited) process.Kill(entireProcessTree: true);
                    await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
                }
            }
            catch (Exception ex) when (ex is IOException or System.ComponentModel.Win32Exception or InvalidOperationException or
                JsonException or InvalidDataException or OperationCanceledException)
            {
                Publish(new(MacSensorStatus.Unavailable, generation, Stopwatch.GetTimestamp(), null, null, null, []), owner);
            }
            if (resume) continue;
            try { await Task.Delay(TimeSpan.FromSeconds(30), token).ConfigureAwait(false); }
            catch (OperationCanceledException) { return; }
        }
    }
    private static async Task<string> ReadLine(StreamReader reader, CancellationToken token)
    {
        var text = new StringBuilder();
        var buffer = new char[1];
        while (text.Length < 8192)
        {
            if (await reader.ReadAsync(buffer.AsMemory(), token).ConfigureAwait(false) == 0) throw new IOException("Sensor helper disconnected.");
            if (buffer[0] == '\n') return text.ToString();
            text.Append(buffer[0]);
        }
        throw new InvalidDataException("Sensor snapshot exceeds limit.");
    }
    internal static MacSensorSnapshot Parse(string json, Guid generation, long observedAt)
    {
        if (json.Length > 8192 || generation == Guid.Empty || observedAt <= 0) throw new InvalidDataException("Invalid sensor envelope.");
        var wire = JsonSerializer.Deserialize<SensorWire>(json) ?? throw new InvalidDataException("Empty sensor snapshot.");
        ValidateReadings(wire);
        var status = SensorStatus(wire);
        return new(status, generation, observedAt, wire.Cpu, wire.Gpu, wire.FanCount, wire.Fans);
    }

    private static void ValidateReadings(SensorWire wire)
    {
        if (wire.Status is not ("Monitoring" or "Unsupported" or "AccessDenied") || wire.Fans is null)
            throw new InvalidDataException("Invalid sensor readings.");
        ValidateFanCount(wire);
        if (!Valid(wire.Cpu) || !Valid(wire.Gpu) || wire.Fans.Any(fan => !ValidFan(fan)) ||
            wire.Fans.Select(fan => fan.Id).Distinct(StringComparer.Ordinal).Count() != wire.Fans.Length)
            throw new InvalidDataException("Invalid sensor readings.");
    }

    private static void ValidateFanCount(SensorWire wire)
    {
        if (wire.Fans.Length > 16 || wire.FanCount is < 0 or > 16 ||
            wire.FanCount is null && wire.Fans.Length > 0 || wire.Fans.Length > wire.FanCount)
            throw new InvalidDataException("Invalid sensor readings.");
    }

    private static bool ValidFan(MacSensorFan? fan) => fan is not null && Name(fan.Id) && Name(fan.Name) &&
        double.IsFinite(fan.Rpm) && fan.Rpm is >= 0 and <= 100000;

    private static MacSensorStatus SensorStatus(SensorWire wire)
    {
        var status = wire.Status switch { "AccessDenied" => MacSensorStatus.AccessDenied, "Unsupported" => MacSensorStatus.Unsupported, _ => MacSensorStatus.Monitoring };
        if (status != MacSensorStatus.Monitoring && (wire.Cpu is not null || wire.Gpu is not null || wire.Fans.Length > 0))
            throw new InvalidDataException("Unexpected readings for unavailable provider.");
        if (status == MacSensorStatus.Monitoring && (wire.Cpu is null || wire.Gpu is null || wire.FanCount is null || wire.FanCount != wire.Fans.Length))
            status = MacSensorStatus.Partial;
        return status;
    }
    private static bool Name(string? name) => name is { Length: > 0 and <= 256 } && !name.Any(char.IsControl);
    private static bool Valid(MacSensorTemperature? value) => value is null || Name(value.Id) && Name(value.Name) && ThermalHistory.IsTemperature(value.Celsius);
    private sealed record SensorWire(string Status, MacSensorTemperature? Cpu, MacSensorTemperature? Gpu, int? FanCount, MacSensorFan[] Fans);
    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true; _enabled = false;
            var cancel = _cancel; cancel?.Cancel(); _cancel = null;
            if (cancel is not null) _ = _worker.ContinueWith(_ => cancel.Dispose(), TaskScheduler.Default);
            Volatile.Write(ref _snapshot, MacSensorSnapshot.Off);
        }
    }
    public async ValueTask DisposeAsync()
    {
        Dispose();
        await Completion.ConfigureAwait(false);
    }

}

using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using MonCore.Headless;
using MonCore.MacOS;
using MonCore.Monitoring;

namespace MacMon.Runtime;

public sealed partial class MacMonitor
{
    private readonly byte[] _segmentKey = RandomNumberGenerator.GetBytes(32);

    public async Task<MacResult> DevicesAsync(CancellationToken token)
    {
        await using var lease = await Runtime.AcquireAsync(token);
        var current = await Runtime.CurrentAsync(token);
        if (current is null || !Runtime.IsFresh(current) || !_metadata.TryGetValue(current.Frame, out var metadata))
            return new(current, null, "unavailable");
        var devices = ProjectDevices(metadata, current.Frame.Full.Resources);
        return new(current, devices, Count: devices.Disks.Count + devices.Interfaces.Count + devices.Gpus.Count, Truncated: devices.Truncated);
    }

    private MacDevices ProjectDevices(MacCollectorMetadata metadata, ResourceSample resources)
    {
        var disks = metadata.Disks.Where(device => device.Id.Length > 0 && MacText.Safe(device.Id) == device.Id)
            .GroupBy(device => device.Id, StringComparer.Ordinal).Where(group => group.Count() == 1)
            .Select(group => new MacDevice(group.Key, MacText.Safe(group.Single().Name))).ToArray();
        var interfaces = metadata.Interfaces.Where(device => device.Id.Length > 0 && MacText.Safe(device.Id) == device.Id)
            .GroupBy(device => device.Id, StringComparer.Ordinal).Where(group => group.Count() == 1)
            .Select(group => new MacDevice(group.Key, MacText.Safe(group.Single().Name))).ToArray();
        var gpus = metadata.Gpus.Where(device => device.Id.Length > 0 && MacText.Safe(device.Id) == device.Id)
            .GroupBy(device => device.Id, StringComparer.Ordinal).Where(group => group.Count() == 1)
            .Select(group => new MacDevice(group.Key, MacText.Safe(group.Single().Name))).ToArray();
        var interfaceObserved = interfaces.Any(d => d.Id == resources.NetworkId) &&
            (Options.InterfaceId is null || Options.InterfaceId == resources.NetworkId);
        var gpuObserved = gpus.Any(d => d.Id == resources.GpuId) && (Options.GpuId is null || Options.GpuId == resources.GpuId);
        return new(Options, Options.DiskId is null ? "aggregate" : "manual", Options.SecondaryDiskId is null ? "disabled" : "manual",
            Options.DiskId is null ? disks.Length > 0 : disks.Any(d => d.Id == Options.DiskId),
            Options.SecondaryDiskId is not null && disks.Any(d => d.Id == Options.SecondaryDiskId),
            interfaceObserved, gpuObserved, interfaceObserved ? resources.NetworkId : null, gpuObserved ? resources.GpuId : null,
            disks.Take(200).ToArray(), interfaces.Take(200).ToArray(), gpus.Take(200).ToArray(),
            disks.Length > 200 || interfaces.Length > 200 || gpus.Length > 200);
    }

    public async Task<MacResult> SensorsAsync(int waitSeconds, CancellationToken token)
    {
        if (waitSeconds is < 0 or > 10) throw new ArgumentException("Sensor wait must be 0–10 seconds.");
        if (!Options.Sensors) return new(null, null, "disabled", Freshness: "notRequested", IsGap: true);
        await using var lease = await Runtime.AcquireAsync(token);
        var current = await Runtime.CurrentAsync(token);
        if (waitSeconds > 0)
        {
            await Task.Delay(TimeSpan.FromSeconds(waitSeconds), token);
            current = await Runtime.CurrentAsync(token);
        }
        if (current is null || !Runtime.IsFresh(current)) return new(current, null, "unavailable");
        var sensors = SensorReading(current);
        if (sensors is null) return new(current, null, "unavailable");
        var status = sensors.Status is "Monitoring" or "Partial" ? "ok" : sensors.Status == "Starting" ? "warmingUp" : "unavailable";
        return new(current, sensors, status, Count: 1);
    }

    public MacSensors? SensorReading(PublishedFrame current)
    {
        if (!Options.Sensors) return null;
        if (!_metadata.TryGetValue(current.Frame, out var metadata)) return null;
        var now = Stopwatch.GetTimestamp(); var utcNow = DateTimeOffset.UtcNow;
        var sensors = metadata.Sensors.At(now);
        var fresh = sensors.IsFresh(now) && sensors.Generation != Guid.Empty;
        var resource = current.Frame.Full.Resources;
        var gpu = fresh && (Options.GpuId is null || Options.GpuId == resource.GpuId) && sensors.Gpu is { } temperature ? resource.GpuThermals.FirstOrDefault(reading =>
            reading.AdapterId == resource.GpuId && reading.SensorGeneration == sensors.Generation && reading.SensorId == temperature.Id) : null;
        var gpuStatus = sensors.Gpu is null ? "unavailable" : gpu is null ? "notAssociated" : "matched";
        return new(sensors.Status.ToString(), sensors.Generation, sensors.ObservedAt > 0 ? sensors.ObservedUtc.ToUniversalTime() : null,
            fresh, fresh && sensors.Cpu is { } cpu ? new(MacText.Safe(cpu.Id), MacText.Safe(cpu.Name), cpu.Celsius, "AppleSMC") : null,
            gpu?.TemperatureCelsius is { } celsius ? new(MacText.Safe(gpu.SensorId), MacText.Safe(gpu.Name), celsius, "AppleSMC") : null,
            gpuStatus, fresh ? sensors.FanCount : null, fresh && sensors.FanCount is { } count ? count == 0 : null,
            fresh ? sensors.Fans.Select(fan => new MacFan(MacText.Safe(fan.Id), MacText.Safe(fan.Name), fan.Rpm)).ToArray() : [],
            DiskReading(metadata.DiskSensors.Primary, Options.DiskId, now, utcNow),
            DiskReading(metadata.DiskSensors.Secondary, Options.SecondaryDiskId, now, utcNow));
    }

    private static MacDiskTemperature DiskReading(MacDiskSensorObservation observation, string? selected, long now, DateTimeOffset utcNow)
    {
        var matched = selected is not null && observation.Target?.DeviceId == selected;
        var fresh = matched && observation.IsFresh(now, utcNow) && observation.Generation != Guid.Empty;
        var status = selected is null ? "NotSelected" : !matched ? "Unavailable" :
            observation.Status == MacDiskSensorStatus.Monitoring && !fresh ? "stale" : observation.Status.ToString();
        return new(status, selected, fresh ? observation.Celsius : null,
            observation.ObservedAt > 0 ? observation.ObservedUtc.ToUniversalTime() : null);
    }

    public async Task<MacResult> TrafficAsync(string sort, string filter, int limit, int durationSeconds,
        int? pid, string? startToken, string? domain, CancellationToken token, bool terminal = false, bool appsOnly = false)
    {
        if (sort is not ("receive" or "send" or "received" or "sent") || filter is null || filter.Length > 256 ||
            !ValidLimit(limit, terminal) || durationSeconds is < 0 or > 60 || pid is null && (startToken is not null || domain is not null))
            throw new ArgumentException("Invalid traffic query.");
        var expected = pid is { } processId ? Identity(processId, startToken, domain) : null;
        if (!Options.Traffic) return new(null, null, "disabled", Freshness: "notRequested", IsGap: true);
        if (!await _samplingSlots.WaitAsync(0, token)) return new(null, null, "busy");
        try
        {
            await using var lease = await Runtime.AcquireAsync(token);
            var current = await Runtime.CurrentAsync(token);
            if (current is null || !Runtime.IsFresh(current)) return new(current, null, "unavailable");
            // PID-only requests pin the initial lifetime for the entire observation.
            if (pid is { } requested && expected is null)
            {
                var process = current.Frame.Full.Processes.FirstOrDefault(process => process.ProcessId == requested);
                if (process is null) return new(current, null, "notObserved");
                expected = process.Identity;
            }
            if (durationSeconds > 0)
            {
                await Task.Delay(TimeSpan.FromSeconds(durationSeconds), token);
                current = await Runtime.CurrentAsync(token);
            }
            if (current is null || !Runtime.IsFresh(current)) return new(current, null, "unavailable");
            if (expected is { } identity)
            {
                var live = current.Frame.Full.Processes.FirstOrDefault(process => process.ProcessId == identity.ProcessId);
                if (live is not null && live.Identity != identity) return new(current, null, "identityMismatch");
            }
            var projection = ProjectTraffic(current, sort, filter, terminal ? 200 : limit, expected, includeAll: terminal, appsOnly: appsOnly);
            if (terminal && projection.Data is MacTraffic data)
            {
                var matches = data.Processes.ToArray();
                var rows = matches.Take(limit == 0 ? int.MaxValue : limit).ToArray();
                projection = projection with { Data = data with { Processes = rows }, Count = rows.Length, Truncated = rows.Length < matches.Length };
            }
            return projection;
        }
        finally { _samplingSlots.Release(); }
    }

    public MacResult ProjectTraffic(PublishedFrame current, string sort, string filter, int limit,
        ProcessLifetimeIdentity? expected = null, bool includeAll = false, bool historical = false, bool appsOnly = false)
    {
        if (sort is not ("receive" or "send" or "received" or "sent") || filter is null || filter.Length > 256 || limit is < 1 or > 200)
            throw new ArgumentException("Invalid traffic projection.");
        if (!Options.Traffic && !historical) return new(null, null, "disabled", Freshness: "notRequested", IsGap: true);
        var network = current.Frame.ObservedNetwork ?? current.Network;
        if (network is null || network.ObservationSessionId == Guid.Empty) return new(current, null, "unavailable");
        var referenceTime = historical ? current.Frame.Full.MonotonicTimestamp : Stopwatch.GetTimestamp();
        var sourceFresh = network.Frequency == Stopwatch.Frequency && network.TimestampQpc > 0 &&
            referenceTime >= network.TimestampQpc &&
            (referenceTime - network.TimestampQpc) / (double)network.Frequency <= 2.5;
        var ratesValid = sourceFresh && (network.Quality & ~(ProcessNetworkQuality.Provisional | ProcessNetworkQuality.Incomplete)) == 0;
        var owners = network.Owners.ToLookup(owner => (owner.Identity, owner.ImagePath));
        var live = current.Frame.Full.Processes.ToLookup(process => (process.Identity, process.ImagePath));
        var entries = network.Processes.Where(reading => (!appsOnly || IsApplicationPath(reading.ImagePath ?? "")) && reading.LifetimeDomain == ProcessLifetimeDomain.UnixMicroseconds &&
            (expected is null || reading.Identity == expected)).Select(reading =>
        {
            var names = owners[(reading.Identity, reading.ImagePath ?? "")].Select(owner => MacText.Safe(owner.Name)).Distinct(StringComparer.Ordinal).ToArray();
            var currentExecutable = reading.IsCurrent == true && live[(reading.Identity, reading.ImagePath ?? "")].Any();
            var name = names.Length == 1 ? names[0] : currentExecutable
                ? MacText.Safe(live[(reading.Identity, reading.ImagePath ?? "")].First().Name) : "";
            var segment = Convert.ToHexString(HMACSHA256.HashData(_segmentKey, Encoding.UTF8.GetBytes(
                $"{network.ObservationSessionId:N}\0{reading.Identity}\0{reading.ImagePath}\0{reading.ExecutableUuid:N}")))[..32];
            return new MacTrafficEntry(MacIdentity.From(reading.Identity), segment, name, currentExecutable,
                reading.ReceivedBytes, reading.SentBytes, ratesValid && currentExecutable ? reading.ReceiveBytesPerSecond : null,
                ratesValid && currentExecutable ? reading.SendBytesPerSecond : null);
        }).Where(entry => entry.Name.Contains(filter, StringComparison.OrdinalIgnoreCase) ||
            entry.Identity.Pid.ToString(System.Globalization.CultureInfo.InvariantCulture).Contains(filter, StringComparison.Ordinal));
        var ordered = sort switch
        {
            "send" => entries.OrderByDescending(entry => entry.SendBytesPerSecond ?? -1),
            "received" => entries.OrderByDescending(entry => entry.ReceivedBytes),
            "sent" => entries.OrderByDescending(entry => entry.SentBytes),
            _ => entries.OrderByDescending(entry => entry.ReceiveBytesPerSecond ?? -1)
        };
        var page = ordered.ThenBy(entry => entry.Identity.Pid).ThenBy(entry => entry.SegmentId, StringComparer.Ordinal).Take(includeAll ? int.MaxValue : limit + 1).ToArray();
        var status = !sourceFresh || network.Quality.HasFlag(ProcessNetworkQuality.Unavailable) ? "unavailable" :
            network.Quality.HasFlag(ProcessNetworkQuality.WarmingUp) ? "warmingUp" : expected is not null && page.Length == 0 ? "notObserved" : "ok";
        return new(current, new MacTraffic(network.ObservationSessionId, sourceFresh,
            network.Frequency == Stopwatch.Frequency && network.TimestampQpc > 0 && referenceTime >= network.TimestampQpc
                ? (referenceTime - network.TimestampQpc) / (double)network.Frequency : null,
            network.Quality.ToString(), network.IncompleteReasons.ToString(),
            "Native TCP/UDP across all interfaces; observed bytes since this collector subscribed, not selected-interface or lifetime totals.",
            page.Take(includeAll ? int.MaxValue : limit).ToArray()), status, includeAll ? page.Length : Math.Min(page.Length, limit), !includeAll && page.Length > limit);
    }
}

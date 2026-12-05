using System.Diagnostics;
using MonCore.MacOS;
using MonCore.Monitoring;

namespace MacMon;

internal static class DiskSensorSmoke
{
    internal static async Task<int> Run()
    {
        using var source = new MacFrameSource();
        var options = new SamplingOptions();
        source.Capture(options);
        if (source.DiskSensors.Primary.Status != MacDiskSensorStatus.Off) return 1;
        source.HardwareSensorsEnabled = true;
        var aggregate = source.Capture(options).Full;
        if (aggregate.Resources.DiskTemperatureCelsius is not null || source.DiskSensors.Primary.Status != MacDiskSensorStatus.NotSelected) return 1;
        var disk = source.DiskChoices.FirstOrDefault(d => d.Name.Contains("APPLE SSD", StringComparison.OrdinalIgnoreCase));
        if (disk is null)
        { Console.WriteLine("Disk sensors: no internal Apple SSD available for native acceptance; aggregate remains unavailable."); return 0; }
        source.PrimaryDiskId = disk.Id;
        async Task<MonitorSample> Wait(bool secondary)
        {
            var started = Stopwatch.GetTimestamp();
            MonitorSample sample;
            do
            {
                await Task.Delay(200);
                sample = source.Capture(options).Full;
                var observation = secondary ? source.DiskSensors.Secondary : source.DiskSensors.Primary;
                if (observation.Status != MacDiskSensorStatus.Starting) return sample;
            } while (Stopwatch.GetElapsedTime(started).TotalSeconds < 8);
            return sample;
        }
        var first = await Wait(false);
        var observation = source.DiskSensors.Primary;
        Console.WriteLine($"Disk sensors: {disk.Name}; status={observation.Status}; driver={observation.Target?.DriverRegistryId}; media={observation.Target?.MediaRegistryId}; temperature={first.Resources.DiskTemperatureCelsius:F2} °C");
        if (observation.Status != MacDiskSensorStatus.Monitoring || first.Resources.DiskTemperature?.DeviceId != disk.Id) return 1;
        source.PrimaryDiskId = null;
        var deselected = source.Capture(options).Full;
        if (deselected.Resources.DiskTemperature is not null || deselected.Resources.DiskTemperatureCelsius is not null) return 1;
        source.SecondaryDiskId = disk.Id;
        var second = await Wait(true);
        if (second.Resources.SecondaryDiskTemperature?.DeviceId != disk.Id || second.Resources.SecondaryDiskTemperatureCelsius is null || second.Resources.DiskTemperatureCelsius is not null) return 1;
        source.SecondaryDiskId = "missing-physical-disk";
        var missing = source.Capture(options).Full;
        if (missing.Resources.SecondaryDiskTemperatureCelsius is not null) return 1;
        source.HardwareSensorsEnabled = false;
        var off = source.Capture(options).Full;
        if (source.DiskSensors.Primary.Status != MacDiskSensorStatus.Off || off.Resources.DiskTemperatureCelsius is not null || off.Resources.SecondaryDiskTemperatureCelsius is not null) return 1;
        Console.WriteLine("Disk sensors: selected primary/secondary identity, aggregate exclusion, disconnect and disable invalidation passed.");
        return 0;
    }
}

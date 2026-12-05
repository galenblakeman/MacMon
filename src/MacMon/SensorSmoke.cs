using System.Diagnostics;
using System.Text.Json;
using MonCore.MacOS;
using MonCore.Monitoring;

namespace MacMon;

internal static class SensorSmoke
{
    internal static async Task<int> Run()
    {
        using var source = new MacFrameSource();
        var options = new SamplingOptions();
        if (source.Sensors.Status != MacSensorStatus.Off) return 1;
        source.HardwareSensorsEnabled = true;
        var deadline = Stopwatch.GetTimestamp();
        while (source.Sensors.Status == MacSensorStatus.Starting && Stopwatch.GetElapsedTime(deadline).TotalSeconds < 8)
            await Task.Delay(100);
        for (var i = 0; i < 3; i++)
        {
            var snapshot = source.Sensors;
            Console.WriteLine(JsonSerializer.Serialize(snapshot));
            if (snapshot.Status is MacSensorStatus.Starting or MacSensorStatus.Off or MacSensorStatus.Unavailable) return 1;
            var resource = source.Capture(options).Full.Resources;
            if (snapshot.Cpu is not null && resource.CpuTemperature is null) return 1;
            if (resource.HardwareFans.Any(f => !double.IsFinite(f.Rpm) || f.Rpm < 0)) return 1;
            await Task.Delay(2100);
        }
        source.HardwareSensorsEnabled = false;
        if (source.Sensors.Cpu is not null || source.Sensors.Fans.Count > 0 || source.Sensors.Status != MacSensorStatus.Off) return 1;
        Console.WriteLine("Sensor helper: fresh snapshots, explicit availability, read-only projection, disable invalidation passed.");
        return 0;
    }
}

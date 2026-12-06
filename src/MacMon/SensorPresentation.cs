using MonCore.MacOS;
using MonCore.Monitoring;

namespace MacMon;

public static class SensorPresentation
{
    public static string Temperature(double? celsius, bool fahrenheit = false) => celsius is { } value && ThermalHistory.IsTemperature(value)
        ? TemperatureAxis(value, fahrenheit) : "—";
    public static string TemperatureAxis(double value, bool fahrenheit) => fahrenheit
        ? UiText.Format("{0:F0} °F", value * 9 / 5 + 32) : UiText.Format("{0:F0} °C", value);
    public static string CpuSubtitle(MonitorSample sample, bool sensors, bool fahrenheit)
    {
        var frequency = !sample.IsGap && sample.Resources.CpuClockMhz is > 0 and { } mhz && double.IsFinite(mhz)
            ? $"{mhz / 1000:F1} GHz" : "—";
        return sensors ? frequency + " · " + Temperature(Value(sample, 0), fahrenheit) : frequency;
    }
    public static string GpuPowerText(MonitorSample? sample, MacGpuPowerSnapshot? power) =>
        sample is { IsGap: false } && power is not null && power.SampleTimestamp == sample.MonotonicTimestamp &&
        power.AdapterId.Length > 0 && power.AdapterId == sample.Resources.GpuId && power.Watts is { } watts &&
        double.IsFinite(watts) && watts is >= 0 and <= 10000 ? UiText.Format("{0:0.00} W", watts) : "—";
    public static string DiskLatencyText(double? seconds) => seconds is { } value && double.IsFinite(value) && value >= 0 && double.IsFinite(value * 1000)
        ? UiText.Format("{0:0.00} ms", value * 1000) : "—";
    public static CaptureMetric Metric(int metric) => metric switch
    { 4 => CaptureMetric.GpuTemperature, 3 => CaptureMetric.PrimaryDiskTemperature, 5 => CaptureMetric.SecondaryDiskTemperature, _ => CaptureMetric.CpuTemperature };
    public static double? Value(MonitorSample sample, int metric) => sample.IsGap ? null : ThermalMetrics.Value(Metric(metric), sample.Resources);
    public static string Identity(MonitorSample sample, int metric) => ThermalMetrics.Identity(Metric(metric), sample.Resources);
    public static string Status(MacSensorSnapshot snapshot) => UiText.Get(snapshot.Status switch
    {
        MacSensorStatus.Off => "Hardware sensors are off",
        MacSensorStatus.Starting => "Detecting hardware sensors…",
        MacSensorStatus.Monitoring => "Hardware sensors are monitoring",
        MacSensorStatus.Partial => "Some hardware sensors are unavailable",
        MacSensorStatus.Unsupported => "No supported hardware sensors were found",
        MacSensorStatus.AccessDenied => "macOS denied access to hardware sensors",
        _ => "Hardware sensor readings are unavailable · retrying…"
    });
    public static string DiskStatus(MacDiskSensorObservation reading, bool aggregate = false) => UiText.Get(reading.Status switch
    {
        MacDiskSensorStatus.Off => "Hardware sensors are off",
        MacDiskSensorStatus.NotSelected when aggregate => "Select a physical disk for temperature",
        MacDiskSensorStatus.Starting => "Reading disk temperature…",
        MacDiskSensorStatus.Monitoring => "Disk temperature available",
        MacDiskSensorStatus.Unsupported => "This disk does not expose supported NVMe temperature data",
        MacDiskSensorStatus.AccessDenied => "macOS denied access to disk temperature",
        _ => "Disk temperature is unavailable"
    });
    public static void AddDetails(List<ResourceDetailRow> rows, ResourceMetric metric, MonitorSample sample,
        MacSensorSnapshot sensors, bool fahrenheit, IReadOnlyList<MonitorSample> history, MacDiskSensorSnapshot? diskSensors = null)
    {
        if (metric is not (ResourceMetric.Cpu or ResourceMetric.Gpu or ResourceMetric.Storage or ResourceMetric.SecondDisk)) return;
        var disk = metric switch { ResourceMetric.Storage => diskSensors?.Primary, ResourceMetric.SecondDisk => diskSensors?.Secondary, _ => null };
        var recordedDisk = metric switch { ResourceMetric.Storage => sample.Resources.DiskTemperature, ResourceMetric.SecondDisk => sample.Resources.SecondaryDiskTemperature, _ => null };
        rows.Add(new(UiText.Get("Temperature"), Temperature(Value(sample, (int)metric), fahrenheit)));
        AddTemperatureIdentity(rows, metric, sample, recordedDisk);
        rows.Add(new(UiText.Get("Temperature peak · last 10 minutes"), Temperature(TemperaturePeak(sample, (int)metric, history), fahrenheit)));
        rows.Add(new(UiText.Get("Hardware sensors"), disk is not null
            ? DiskStatus(disk, metric == ResourceMetric.Storage && sample.Resources.DiskName == "All block-storage drivers") : Status(sensors)) { FullWidth = true });
        AddSensorObservation(rows, disk, recordedDisk, sensors);
        if (metric == ResourceMetric.Cpu) AddFans(rows, sample, sensors);
    }

    private static void AddTemperatureIdentity(List<ResourceDetailRow> rows, ResourceMetric metric, MonitorSample sample, DiskTemperatureReading? recordedDisk)
    {
        if (recordedDisk is not null)
        {
            rows.Add(new(UiText.Get("Temperature sensor"), UiText.Get("SSD composite temperature")));
            rows.Add(new(UiText.Get("Sensor source"), recordedDisk.Source));
        }
        if (metric == ResourceMetric.Cpu && sample.Resources.CpuTemperature is { } cpu)
        {
            rows.Add(new(UiText.Get("Temperature sensor"), UiText.Get(cpu.SensorName)));
            rows.Add(new(UiText.Get("Sensor source"), cpu.Source));
        }
        if (metric == ResourceMetric.Gpu && ThermalMetrics.Gpu(sample.Resources) is { } gpu)
            rows.Add(new(UiText.Get("Temperature sensor"), UiText.Get(gpu.Name)));
    }

    private static double? TemperaturePeak(MonitorSample sample, int index, IReadOnlyList<MonitorSample> history)
    {
        var identity = Identity(sample, index);
        return history.Reverse().TakeWhile(s => !s.IsGap && (sample.Timestamp - s.Timestamp).TotalSeconds is >= 0 and <= 600 &&
            Identity(s, index) == identity).Select(s => Value(s, index)).Where(v => v is not null).DefaultIfEmpty().Max();
    }

    private static void AddSensorObservation(List<ResourceDetailRow> rows, MacDiskSensorObservation? disk,
        DiskTemperatureReading? recordedDisk, MacSensorSnapshot sensors)
    {
        if (disk is not null)
        {
            if (recordedDisk is not null && disk.Target?.DeviceId == recordedDisk.DeviceId && disk.Generation == recordedDisk.Generation &&
                disk.IsFresh(System.Diagnostics.Stopwatch.GetTimestamp(), DateTimeOffset.UtcNow))
                rows.Add(new(UiText.Get("Sensor observation"), disk.ObservedUtc.ToLocalTime().ToString("HH:mm:ss zzz")));
        }
        else if (sensors.IsFresh(System.Diagnostics.Stopwatch.GetTimestamp()))
            rows.Add(new(UiText.Get("Sensor observation"), sensors.ObservedUtc.ToLocalTime().ToString("HH:mm:ss zzz")));
    }

    private static void AddFans(List<ResourceDetailRow> rows, MonitorSample sample, MacSensorSnapshot sensors)
    {
        foreach (var fan in sample.Resources.HardwareFans)
            rows.Add(new(fan.Name.StartsWith("Fan ", StringComparison.Ordinal) && int.TryParse(fan.Name.AsSpan(4), out var fanNumber) ? UiText.Format("Fan {0}", fanNumber) : fan.Name, UiText.Format("{0:N0} RPM", fan.Rpm)));
        if (sensors.FanCount == 0) rows.Add(new(UiText.Get("System fans"), UiText.Get("No fans installed")));
        else if (sensors.FanCount is null || sensors.FanCount > sample.Resources.HardwareFans.Count)
            rows.Add(new(UiText.Get("System fans"), UiText.Get("Fan information unavailable")));
    }
}

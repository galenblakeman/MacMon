using MonCore.MacOS;
using MonCore.Monitoring;

namespace MacMon;

internal static class ResourceGaugeDescriptions
{
    internal static string[] Create(MonitorSample sample, MacMemorySnapshot memory, MacPreferences preferences)
    {
        var r = sample.Resources;
        var usedMemory = (r.UsedMemoryBytes / 1073741824d)?.ToString("F1") ?? "—";
        string[] descriptions = [
            SensorPresentation.CpuSubtitle(sample, preferences.HardwareSensorsEnabled, preferences.Fahrenheit),
            UiText.Interpolate($"{usedMemory} / {MemoryTotal(r.TotalMemoryBytes)}\nPressure: {UiText.Get(memory.Pressure)} · compressed {TableUnits.Memory(memory.CompressedBytes)}"),
            UiText.Interpolate($"{r.NetworkName} · download\n↑ {ResourceGaugeHistory.NetworkRate(r.SendBytesPerSecond)}"),
            UiText.Interpolate($"{UiText.Get(r.DiskName)} · read + write\n{TableUnits.IoRate(ResourceCharts.DiskRate(r, false))}"),
            SensorPresentation.Temperature(preferences.HardwareSensorsEnabled ? SensorPresentation.Value(sample, 4) : null, preferences.Fahrenheit),
            UiText.Interpolate($"{UiText.Get(r.SecondaryDiskName)} · read + write\n{TableUnits.IoRate(ResourceCharts.DiskRate(r, true))}")];
        if (preferences.HardwareSensorsEnabled)
            foreach (var metric in new[] { 3, 5 })
                if (SensorPresentation.Value(sample, metric) is { } temperature)
                    descriptions[metric] += " · " + SensorPresentation.Temperature(temperature, preferences.Fahrenheit);
        return descriptions;
    }

    private static string MemoryTotal(ulong? bytes) => bytes is { } value ? $"{value / 1073741824d:F1} GiB" : "—";
}

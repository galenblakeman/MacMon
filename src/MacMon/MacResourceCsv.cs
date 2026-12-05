using System.Globalization;
using System.Text;
using MonCore.Monitoring;

namespace MacMon;

/// <summary>Preserve portable CSV columns and quoting, appending raw Celsius observations atomically.</summary>
public static class MacResourceCsv
{
    public static void Write(string path, IReadOnlyList<MonitorSample> samples)
    {
        var baseline = path + "." + Guid.NewGuid().ToString("N") + ".base.tmp";
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            CsvExport.Write(baseline, CsvExportKind.ResourceHistory, samples, [], DateTimeOffset.UnixEpoch, 0, 0);
            using (var input = new StreamReader(baseline))
            using (var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            using (var output = new StreamWriter(file, new UTF8Encoding(true)))
            {
                var quoted = false; var row = -1;
                while (input.Read() is var ch && ch >= 0)
                {
                    if (ch == '"') quoted = !quoted;
                    if (ch == '\r' && !quoted) continue;
                    if (ch != '\n' || quoted) { output.Write((char)ch); continue; }
                    if (row == -1) output.Write(",cpu_temperature_celsius,gpu_temperature_celsius,disk_temperature_celsius,secondary_disk_temperature_celsius,cpu_temperature_sensor,cpu_temperature_source,cpu_temperature_generation,cpu_temperature_sensor_id,gpu_adapter_id,gpu_temperature_sensor,gpu_temperature_sensor_id,gpu_temperature_source,gpu_temperature_generation,disk_temperature_device_id,disk_temperature_sensor_id,disk_temperature_source,disk_temperature_generation,secondary_disk_temperature_device_id,secondary_disk_temperature_sensor_id,secondary_disk_temperature_source,secondary_disk_temperature_generation");
                    else
                    {
                        if (row >= samples.Count) throw new InvalidDataException("Unexpected resource CSV row.");
                        var sample = samples[row];
                        foreach (var metric in new[] { 0, 4, 3, 5 })
                        { output.Write(','); output.Write(SensorPresentation.Value(sample, metric)?.ToString("G17", CultureInfo.InvariantCulture)); }
                        var cpu = sample.IsGap ? null : sample.Resources.CpuTemperature;
                        var gpu = sample.IsGap ? null : ThermalMetrics.Gpu(sample.Resources);
                        var disk = sample.IsGap ? null : sample.Resources.DiskTemperature;
                        var secondary = sample.IsGap ? null : sample.Resources.SecondaryDiskTemperature;
                        foreach (var text in new[] { cpu?.SensorName, cpu?.Source, cpu?.Generation.ToString("D"), cpu?.SensorId,
                            gpu?.AdapterId, gpu?.Name, gpu?.SensorId, gpu?.Source, gpu?.SensorGeneration?.ToString("D"), disk?.DeviceId, disk?.SensorId, disk?.Source, disk?.Generation.ToString("D"),
                            secondary?.DeviceId, secondary?.SensorId, secondary?.Source, secondary?.Generation.ToString("D") })
                        { output.Write(','); output.Write(Quote(text)); }
                    }
                    output.WriteLine(); row++;
                }
                if (quoted || row != samples.Count) throw new InvalidDataException("Incomplete resource CSV.");
                output.Flush(); file.Flush(true);
            }
            File.Move(temporary, path, true);
        }
        finally
        {
            if (File.Exists(baseline)) File.Delete(baseline);
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }
    private static string Quote(string? text)
    {
        if (text is null) return "";
        if (text.TrimStart().FirstOrDefault() is '=' or '+' or '-' or '@') text = "'" + text;
        return "\"" + text.Replace("\"", "\"\"") + "\"";
    }
}

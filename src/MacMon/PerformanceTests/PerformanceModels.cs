using System.Globalization;
using System.Text;

namespace MacMon.PerformanceTests;

internal enum PerformanceTestKind { CpuGpu, Memory, Disk, Network }
internal enum PerformanceRunState { Ready, Preparing, Running, Stopping, Completed, Stopped, Failed }

internal sealed record PerformanceConfiguration(PerformanceTestKind Kind, string Mode = "Both", int Seconds = 60,
    string? Device = null, string? Directory = null, long FileBytes = 1L << 30, int Passes = 3,
    string Provider = "MLab", bool Consent = false, bool Sensors = false,
    double? CpuTemperatureLimit = null, double? GpuTemperatureLimit = null, string GpuWorkload = "Automatic")
{
    internal int DeadlineSeconds => Kind == PerformanceTestKind.CpuGpu ? Seconds + 15 : Kind == PerformanceTestKind.Network ? 120 : 1800;
    internal void Validate()
    {
        if (!Enum.IsDefined(Kind) || Seconds is < 1 or > 1800 || Mode is not ("Both" or "CPU" or "GPU") ||
            Provider is not ("MLab" or "Cloudflare") || GpuWorkload is not ("Automatic" or "Shader" or "Geometry" or "Texture") || Passes is not (1 or 3 or 5) ||
            FileBytes is not (268435456 or 1073741824 or 2147483648)) throw new ArgumentException("Invalid test configuration.");
        if (Kind == PerformanceTestKind.Network && !Consent) throw new ArgumentException("Network consent is required.");
        if (Kind == PerformanceTestKind.Disk && (Directory is null || !Path.IsPathFullyQualified(Directory)))
            throw new ArgumentException("Choose a writable test folder.");
        if (CpuTemperatureLimit is { } cpu && (!double.IsFinite(cpu) || cpu is < 20 or > 120) ||
            GpuTemperatureLimit is { } gpu && (!double.IsFinite(gpu) || gpu is < 20 or > 120))
            throw new ArgumentException("Temperature limits must be between 20 and 120 °C.");
        if ((CpuTemperatureLimit is not null || GpuTemperatureLimit is not null) && !Sensors)
            throw new ArgumentException("Temperature limits require hardware sensors.");
    }
}

internal sealed record PerformanceReading(string Name, double Value, string Unit);
internal sealed record PerformanceUpdate(string Phase, double Seconds, PerformanceReading[] Readings,
    int Pass = 0, string? Context = null, int? ThermalState = null, PerformancePreview? Preview = null);
internal sealed record PerformancePreview(string Phase, string? Rgba = null, double?[]? CpuCores = null)
{
    internal const int Width = 96, Height = 64, Bytes = Width * Height * 4;
    internal bool Valid
    {
        get
        {
            if (Phase is not ("Shader" or "Geometry" or "Texture" or "CPU") ||
                CpuCores is { Length: > 256 } || CpuCores?.Any(value => value is not null && (!double.IsFinite(value.Value) || value is < 0 or > 100)) == true) return false;
            if (Rgba is null) return true;
            if (Phase == "CPU" || Rgba.Length != (Bytes + 2) / 3 * 4) return false;
            return Convert.TryFromBase64String(Rgba, new byte[Bytes], out var count) && count == Bytes;
        }
    }
}

internal sealed record PerformanceReport(Guid RunId, DateTimeOffset StartedAt, PerformanceConfiguration Configuration,
    PerformanceRunState State, string Reason, PerformanceUpdate[] Updates, string Environment, string? CleanupPath = null)
{
    internal string CopyText()
    {
        var text = new StringBuilder().AppendLine(UiText.Get("Performance tests") + " · MacMon · v1")
            .AppendLine($"{UiText.Get("Run")}: {RunId}").AppendLine($"{UiText.Get("Started")}: {StartedAt:O}")
            .AppendLine($"{UiText.Get("Environment")}: {Environment}").AppendLine(PerformancePresentation.Configuration(Configuration))
            .AppendLine($"{UiText.Get("Outcome")}: {UiText.Get(State.ToString())} · {UiText.Get(Reason)}");
        if (CleanupPath is { } cleanup) text.AppendLine(UiText.Format("Remaining test file: {0}", cleanup));
        foreach (var update in Updates)
        {
            text.AppendLine($"{UiText.Get(update.Phase)} · {update.Seconds.ToString("F3", CultureInfo.InvariantCulture)} s · {UiText.Format("Pass {0}", update.Pass)} · {update.Context}");
            foreach (var reading in update.Readings)
                text.AppendLine($"  {UiText.Get(reading.Name)}: {reading.Value.ToString("G8", CultureInfo.InvariantCulture)} {reading.Unit}");
        }
        return text.ToString();
    }
}

internal sealed record WorkerMessage(string Type, PerformanceUpdate? Update = null, string? Reason = null,
    PerformanceRunState State = PerformanceRunState.Running, int Version = 1, string? CleanupPath = null);

internal static class PerformanceStatistics
{
    internal static double Median(IEnumerable<double> source)
    {
        var values = source.Where(double.IsFinite).Order().ToArray();
        if (values.Length == 0) throw new InvalidOperationException("No completed measurements.");
        var middle = values.Length / 2;
        return values.Length % 2 == 0 ? (values[middle - 1] + values[middle]) / 2 : values[middle];
    }
}

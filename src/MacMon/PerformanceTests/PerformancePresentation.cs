namespace MacMon.PerformanceTests;

internal static class PerformancePresentation
{
    internal static string Kind(PerformanceTestKind kind) => UiText.Get(kind switch
    { PerformanceTestKind.CpuGpu => "CPU/GPU Stress Test", PerformanceTestKind.Memory => "Memory Speed Test", PerformanceTestKind.Disk => "Disk Speed Test", _ => "Network Speed Test" });
    internal static string NavigationLabel(PerformanceTestKind kind) => UiText.Get(kind switch
    { PerformanceTestKind.CpuGpu => "CPU/GPU", PerformanceTestKind.Memory => "Memory", PerformanceTestKind.Disk => "Disk", _ => "Network" });
    internal static string Mode(string mode) => UiText.Get(mode == "Both" ? "CPU + GPU" : mode);
    internal static string Configuration(PerformanceConfiguration config)
    {
        var lines = new List<string> { Kind(config.Kind) };
        switch (config.Kind)
        {
            case PerformanceTestKind.CpuGpu:
                lines.Add(UiText.Format("Workload: {0} · Duration: {1} min", Mode(config.Mode), config.Seconds / 60d));
                if (config.Mode != "CPU") lines.Add(UiText.Format("GPU: {0} · GPU workload: {1}", config.Device ?? UiText.Get("Unavailable"), UiText.Get(config.GpuWorkload)));
                if (config.CpuTemperatureLimit is { } cpu && config.Mode != "GPU") lines.Add(UiText.Format("CPU temperature limit: {0:G4} °C", cpu));
                if (config.GpuTemperatureLimit is { } gpu && config.Mode != "CPU") lines.Add(UiText.Format("GPU temperature limit: {0:G4} °C", gpu));
                break;
            case PerformanceTestKind.Memory:
                lines.Add(UiText.Get("256 MiB buffers · 512 MiB allocation · 10 passes. Copy counts bytes read and written.")); break;
            case PerformanceTestKind.Disk:
                lines.Add(UiText.Format("Folder: {0}", config.Directory));
                lines.Add(UiText.Format("File size: {0:G3} GiB · Passes: {1}", config.FileBytes / (double)(1L << 30), config.Passes)); break;
            case PerformanceTestKind.Network:
                lines.Add(UiText.Format("Provider: {0}", UiText.Get(config.Provider == "MLab" ? "Automatic (M-Lab)" : "Cloudflare"))); break;
        }
        return string.Join("\n", lines);
    }
}

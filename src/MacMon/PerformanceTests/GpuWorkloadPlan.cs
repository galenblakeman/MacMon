namespace MacMon.PerformanceTests;

internal static class GpuWorkloadPlan
{
    internal static readonly string[] Names = ["Shader", "Geometry", "Texture"];
    internal const double PhaseSeconds = 10;
    internal static int PhaseAt(string workload, double measuredSeconds) => workload == "Automatic"
        ? (int)(Math.Max(0, measuredSeconds) / PhaseSeconds) % 3 : Array.IndexOf(Names, workload);

    internal static double Duration(string workload, int phase, double measuredSeconds)
    {
        measuredSeconds = Math.Max(0, measuredSeconds);
        if (workload != "Automatic") return PhaseAt(workload, 0) == phase ? measuredSeconds : 0;
        var cycles = Math.Floor(measuredSeconds / (3 * PhaseSeconds));
        return cycles * PhaseSeconds + Math.Clamp(measuredSeconds - cycles * 3 * PhaseSeconds - phase * PhaseSeconds, 0, PhaseSeconds);
    }
    internal static string Metric(int phase) => phase switch { 0 => "GPU shader threads", 1 => "GPU geometry vertices", _ => "GPU texture threads" };
    internal static int ItemsPerBatch(int phase) => phase == 0 ? 262144 : phase == 1 ? 1572864 : 65536;
}

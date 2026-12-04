using System.Diagnostics;
using System.Text.Json;
using Avalonia.Threading;

namespace MacMon;

/// <summary>Explicit isolated GUI profiling. Never reads/writes the ordinary application profile.</summary>
internal static class DiagnosticSession
{
    internal static bool Active { get; private set; }
    private static int _seconds;
    internal static void Configure(string[] args)
    {
        string? Value(string name)
        { var index = Array.IndexOf(args, name); return index >= 0 && index + 1 < args.Length ? args[index + 1] : null; }
        var directory = Value("--diagnostic-profile");
        if (directory is null || !Path.IsPathFullyQualified(directory) ||
            !File.Exists(Path.Combine(directory, ".macmon-diagnostic")) ||
            !int.TryParse(Value("--diagnostic-seconds"), out var seconds) || seconds is < 30 or > 3600)
            throw new ArgumentException("Diagnostic profiling requires an absolute marked profile directory and --diagnostic-seconds 30..3600.");
        var resolved = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));
        if (resolved == Path.TrimEndingDirectorySeparator(MacPaths.AppSupport))
            throw new ArgumentException("Diagnostic profiling cannot use the ordinary MacMon profile.");
        MacPaths.DiagnosticAppSupport = resolved; _seconds = seconds; Active = true;
    }
    internal static void Attach(MainWindow window)
    {
        var readings = new List<Reading>();
        var process = Process.GetCurrentProcess();
        var began = Stopwatch.GetTimestamp();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        timer.Tick += (_, _) =>
        {
            process.Refresh();
            var elapsed = Stopwatch.GetElapsedTime(began).TotalSeconds;
            var state = window.DiagnosticState();
            readings.Add(new(elapsed, process.TotalProcessorTime.TotalMilliseconds, process.WorkingSet64,
                GC.GetTotalMemory(false), state));
            if (elapsed >= _seconds) { timer.Stop(); window.Close(); }
        };
        window.Closed += (_, _) =>
        {
            timer.Stop(); process.Dispose();
            var output = Path.Combine(MacPaths.AppSupport, "diagnostic-samples.json");
            File.WriteAllText(output, JsonSerializer.Serialize(readings, new JsonSerializerOptions { WriteIndented = true }));
        };
        timer.Start();
    }
    private sealed record Reading(double Seconds, double CpuMilliseconds, long ResidentBytes, long ManagedBytes, DiagnosticState State);
}

internal sealed record DiagnosticState(int Tab, int ResourceSamples, int ConnectionSamples, int NetworkOwners,
    bool TrafficUnavailable, bool HistoryMemoryLimited, bool WindowVisible, bool ChartVisible, bool ActivityVisible, bool MenuBarAvailable, bool CompactMode,
    bool IncludeJobWorkers, int JobInventoryCount, int JobRows, int InlineWorkerRows, int ExpandedJobs, bool JobInventoryFresh);

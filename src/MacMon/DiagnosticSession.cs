using System.Diagnostics;
using System.Text.Json;
using System.Runtime.InteropServices;
using Avalonia.Threading;
using MonCore.Monitoring;

namespace MacMon;

/// <summary>Explicit isolated GUI profiling. Never reads/writes the ordinary application profile.</summary>
internal static class DiagnosticSession
{
    internal static bool Active { get; private set; }
    private static int _seconds;
    private static int _measureUntil;
    private static bool _measureMarked;
    private sealed record SampleHealth(long Samples, long Gaps, double MaximumIntervalSeconds, long LatestTimestamp);
    private static SampleHealth _health = new(0, 0, 0, 0);
    internal static void Observe(MonitorSample sample)
    {
        var prior = Volatile.Read(ref _health);
        Volatile.Write(ref _health, new(prior.Samples + 1,
            prior.Gaps + (prior.Samples > 0 && sample.IsGap ? 1 : 0),
            Math.Max(prior.MaximumIntervalSeconds, prior.LatestTimestamp > 0
                ? (sample.MonotonicTimestamp - prior.LatestTimestamp) / (double)Stopwatch.Frequency : 0),
            sample.MonotonicTimestamp));
    }
    internal static void Configure(string[] args)
    {
        string? Value(string name)
        { var index = Array.IndexOf(args, name); return index >= 0 && index + 1 < args.Length ? args[index + 1] : null; }
        var directory = Value("--diagnostic-profile");
        if (directory is null || !Path.IsPathFullyQualified(directory) ||
            !File.Exists(Path.Combine(directory, ".macmon-diagnostic")) ||
            !int.TryParse(Value("--diagnostic-seconds"), out var seconds) || seconds is < 30 or > 3660)
            throw new ArgumentException("Diagnostic profiling requires an absolute marked profile directory and --diagnostic-seconds 30..3660.");
        var resolved = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));
        if (resolved == Path.TrimEndingDirectorySeparator(MacPaths.AppSupport))
            throw new ArgumentException("Diagnostic profiling cannot use the ordinary MacMon profile.");
        var measureUntil = seconds;
        if (Value("--diagnostic-measure-until") is { } stop &&
            (!int.TryParse(stop, out measureUntil) || measureUntil < 30 || measureUntil > seconds))
            throw new ArgumentException("Diagnostic measurement must end within the configured duration.");
        _measureUntil = measureUntil; _measureMarked = false;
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
            var health = Volatile.Read(ref _health);
            readings.Add(new(elapsed, process.TotalProcessorTime.TotalMilliseconds, process.WorkingSet64,
                GC.GetTotalMemory(false), state, ReapedChildCpuMilliseconds(), health,
                health.LatestTimestamp > 0 ? Stopwatch.GetElapsedTime(health.LatestTimestamp).TotalSeconds : null));
            // Publish after accounting for this tick; optional tail profiling is
            // launched only after the measured window has ended.
            if (!_measureMarked && elapsed >= _measureUntil)
            {
                File.WriteAllText(Path.Combine(MacPaths.AppSupport, "measurement-complete"),
                    elapsed.ToString("R", System.Globalization.CultureInfo.InvariantCulture));
                File.WriteAllText(Path.Combine(MacPaths.AppSupport, "tail-chart-polylines.json"),
                    JsonSerializer.Serialize(window.DiagnosticChartPolylines().Select(series =>
                        series.Select(point => new[] { point.X, point.Y }))));
                _measureMarked = true;
            }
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
    // Darwin 64-bit rusage: two 16-byte timevals followed by fourteen opaque longs.
    [StructLayout(LayoutKind.Sequential, Size = 16)]
    private struct TimeValue { public long Seconds; public int Microseconds; }
    [StructLayout(LayoutKind.Sequential, Size = 144)]
    private struct ResourceUsage { public TimeValue User; public TimeValue System; }
    [DllImport("/usr/lib/libSystem.B.dylib", EntryPoint = "getrusage")]
    private static extern int GetResourceUsage(int who, out ResourceUsage usage);
    private static double? ReapedChildCpuMilliseconds() => OperatingSystem.IsMacOS() && GetResourceUsage(-1, out var usage) == 0
        ? (usage.User.Seconds + usage.System.Seconds) * 1000d + (usage.User.Microseconds + usage.System.Microseconds) / 1000d : null;
    private sealed record Reading(double Seconds, double CpuMilliseconds, long ResidentBytes, long ManagedBytes, DiagnosticState State,
        double? ReapedChildCpuMilliseconds, SampleHealth Sampling, double? LatestSampleAgeSeconds);
}

internal sealed record DiagnosticState(int Tab, int ResourceSamples, int ConnectionSamples, int NetworkOwners,
    bool TrafficUnavailable, bool HistoryMemoryLimited, bool WindowVisible, bool ChartVisible, bool ActivityVisible, bool MenuBarAvailable, bool CompactMode,
    bool IncludeJobWorkers, int JobInventoryCount, int JobRows, int InlineWorkerRows, int ExpandedJobs, bool JobInventoryFresh);

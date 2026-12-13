using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using MacMon.Runtime;
using MonCore.MacOS;

var smoke = args.Length == 2 && args[0] == "--smoke" && Path.IsPathFullyQualified(args[1]);
if (!OperatingSystem.IsMacOS() || args.Length != 0 && !smoke) return 1;
// Smoke runs require a new directory so a diagnostic cannot alter an existing archive.
if (smoke && Directory.Exists(args[1])) return 2;
using var stop = new CancellationTokenSource();
if (smoke) stop.CancelAfter(TimeSpan.FromSeconds(12));
using var term = PosixSignalRegistration.Create(PosixSignal.SIGTERM, context => { context.Cancel = true; stop.Cancel(); });
using var interrupt = PosixSignalRegistration.Create(PosixSignal.SIGINT, context => { context.Cancel = true; stop.Cancel(); });
using var sampler = new MacResourceTrendSampler();
var files = new MacBackgroundHistory(smoke ? args[1] : null);
try
{
    var started = Stopwatch.StartNew();
    var worker = new MacBackgroundRecorder(files).RunAsync(sampler.Sample, MacBootIdentity.Read(), stop.Token);
    await Task.WhenAny(worker, Task.Delay(Timeout.InfiniteTimeSpan, stop.Token));
    await worker.WaitAsync(TimeSpan.FromSeconds(8));
    if (smoke)
    {
        var recent = files.ReadRecent(); var trends = await files.ReadTrendsAsync(); var health = await files.ReadHealthAsync();
        Console.WriteLine(JsonSerializer.Serialize(new { elapsedSeconds = started.Elapsed.TotalSeconds,
            cpuSeconds = Process.GetCurrentProcess().TotalProcessorTime.TotalSeconds,
            workingSetBytes = Environment.WorkingSet, samples = recent?.Entries.Count,
            resourceOnly = recent?.Entries.All(entry => entry.Sample.ResourceOnly && entry.Sample.Processes.Count == 0),
            minuteBuckets = trends?.Buckets.Length, health }));
        return recent is { Entries.Count: > 1 } && trends is { Buckets.Length: > 0 } && health is { RecentFailed: false, TrendFailed: false, LastReadingUtc: not null } ? 0 : 1;
    }
    return 0;
}
catch (Exception error) { Console.Error.WriteLine(error.Message); return 1; }

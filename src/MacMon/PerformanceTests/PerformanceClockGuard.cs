using System.Diagnostics;

namespace MacMon.PerformanceTests;

internal sealed class PerformanceClockGuard(DateTimeOffset wall, double sleepTime)
{
    internal bool Interrupted(DateTimeOffset now, double elapsed, double currentSleepTime) =>
        Math.Abs((now - wall).TotalSeconds - elapsed) > 3 || currentSleepTime - sleepTime > .05;

    internal static async Task Observe(CancellationTokenSource stop, Action interrupted)
    {
        var guard = new PerformanceClockGuard(DateTimeOffset.UtcNow, PerformanceNative.SleepTime());
        var clock = Stopwatch.StartNew();
        try
        {
            using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(250));
            while (await timer.WaitForNextTickAsync(stop.Token))
                if (guard.Interrupted(DateTimeOffset.UtcNow, clock.Elapsed.TotalSeconds, PerformanceNative.SleepTime()))
                { interrupted(); await stop.CancelAsync(); return; }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
    }
}

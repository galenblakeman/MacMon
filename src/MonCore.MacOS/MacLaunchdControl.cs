using System.Diagnostics;

namespace MonCore.MacOS;

public enum LaunchdAction { Start, Stop, Restart }
public enum LaunchdControlStatus { Requested, RestartedByPolicy, Changed, Unavailable, Failed, RestartIncomplete }
public sealed record LaunchdControlResult(LaunchdControlStatus Status, string? Error = null)
{
    public bool Accepted => Status is LaunchdControlStatus.Requested or LaunchdControlStatus.RestartedByPolicy;
}

public sealed partial class MacLaunchdReader
{
    private readonly SemaphoreSlim _control = new(1, 1);

    // Legacy start/stop deliberately address the same caller bootstrap context as list.
    // Manager names do not establish gui/user/system domain identity. Never guess one.
    internal static bool ValidControlLabel(string label) => label.Length is > 0 and <= 4096 &&
        !label.StartsWith('-') && !label.Any(char.IsControl);

    public static bool CanControl(LaunchdJob job, LaunchdAction action) => Enum.IsDefined(action) &&
        job.Id.Context.UserId > 0 && ValidControlLabel(job.Id.Label) &&
        (action == LaunchdAction.Start ? job.ReportedPid is null :
            job.ReportedPid is > 0 && job.ReportedPid != Environment.ProcessId &&
            job.ObservedIdentity is { } identity && identity.ProcessId == job.ReportedPid &&
            identity.StartToken > 0 && identity.Domain == MonCore.Monitoring.ProcessLifetimeDomain.UnixMicroseconds);

    /// <summary>Requires explicit user confirmation by the caller. Revalidates the captured job before control.</summary>
    public async Task<LaunchdControlResult> Control(LaunchdJob expected, LaunchdAction action,
        CancellationToken cancellationToken = default)
    {
        if (!CanControl(expected, action)) return new(LaunchdControlStatus.Unavailable);
        await _control.WaitAsync(cancellationToken);
        var stopped = false;
        try
        {
            var snapshot = await Read(cancellationToken);
            if (!snapshot.Available) return new(LaunchdControlStatus.Unavailable, snapshot.Error);
            if (!MatchesExpected(snapshot, expected)) return new(LaunchdControlStatus.Changed);
            var command = action == LaunchdAction.Start ? "start" : "stop";
            var result = await _runner.RunJob(command, expected.Id.Label, cancellationToken);
            if (result.ExitCode != 0) return new(LaunchdControlStatus.Failed, $"launchctl {command}: exit {result.ExitCode}");
            if (action != LaunchdAction.Restart) return new(LaunchdControlStatus.Requested);
            stopped = true;
            return await RestartAfterStop(expected, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or
            System.ComponentModel.Win32Exception or TimeoutException or PlatformNotSupportedException or NotSupportedException)
        { return new(stopped ? LaunchdControlStatus.RestartIncomplete : LaunchdControlStatus.Failed, ex.Message); }
        finally { _control.Release(); }
    }
    private static bool MatchesExpected(LaunchdSnapshot snapshot, LaunchdJob expected)
    {
        var current = snapshot.Jobs.SingleOrDefault(job => job.Id == expected.Id);
        return snapshot.Context == expected.Id.Context && current is not null &&
            current.ReportedPid == expected.ReportedPid && current.ObservedIdentity == expected.ObservedIdentity;
    }

    private async Task<LaunchdControlResult> RestartAfterStop(LaunchdJob expected, CancellationToken cancellationToken)
    {
        // stop is asynchronous. Do not mistake a start of the old instance for a restart.
        var began = Stopwatch.GetTimestamp();
        while (Stopwatch.GetElapsedTime(began).TotalSeconds < 5)
        {
            var snapshot = await Read(cancellationToken);
            var current = snapshot.Jobs.SingleOrDefault(job => job.Id == expected.Id);
            if (!snapshot.Available || snapshot.Context != expected.Id.Context || current is null)
                return new(LaunchdControlStatus.RestartIncomplete, snapshot.Error);
            if (current.ReportedPid is null)
            {
                var result = await _runner.RunJob("start", expected.Id.Label, cancellationToken);
                return result.ExitCode == 0 ? new(LaunchdControlStatus.Requested) :
                    new(LaunchdControlStatus.RestartIncomplete, $"launchctl start: exit {result.ExitCode}");
            }
            if (current.ObservedIdentity is { } observed && observed != expected.ObservedIdentity)
                return new(LaunchdControlStatus.RestartedByPolicy);
            await Task.Delay(100, cancellationToken);
        }
        return new(LaunchdControlStatus.RestartIncomplete);
    }
}

using MonCore.Monitoring;

namespace MacMon.Runtime;

public sealed partial class MacMonitor
{
    /// <summary>Bind one watch to its initial process lifetime, exact app path or bootstrap context before repeating captures.</summary>
    public async Task<MacRecordingOptions> PinRecordingTargetAsync(MacRecordingOptions request, CancellationToken token)
    {
        var options = request.Validated();
        var metric = options.SelectedMetric();
        if (!MacIncidentMetric.IsTargeted(metric)) return options;
        if (MacIncidentMetric.IsNetwork(metric) && !Options.Traffic)
            throw new ArgumentException("Targeted network capture requires explicit traffic opt-in.");
        await using var lease = await Runtime.AcquireAsync(token);
        var frame = await Runtime.CurrentAsync(token);
        if (frame is null || !Runtime.IsFresh(frame)) throw new InvalidOperationException("No fresh observation to bind the target.");
        MacJobs? jobs = null;
        if (MacIncidentMetric.IsJob(metric))
        {
            jobs = (await JobsAsync("", 200, token, includeAll: true)).Data as MacJobs;
            if (jobs is not { Available: true, Truncated: false, ContextToken: { } context })
                throw new InvalidOperationException("No verified bootstrap context.");
            return options with { ExpectedJobContext = options.ExpectedJobContext ?? context };
        }
        var target = new MacCaptureTarget(options);
        target.Evaluate(frame, jobs);
        if (metric == CaptureMetric.Process)
        {
            if (target.Status is not null || target.SelectedProcess is not { } process)
                throw new InvalidOperationException("The requested process lifetime was not observed.");
            var identity = MacIdentity.From(process);
            return options with { ExpectedStartToken = identity.StartToken, ExpectedDomain = identity.Domain };
        }
        if (target.CapturedTarget is not { } path || !Path.IsPathFullyQualified(path))
            throw new InvalidOperationException("The application name does not identify one executable; supply an exact path.");
        return options with { Target = path };
    }
}

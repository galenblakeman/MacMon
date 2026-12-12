using System.Diagnostics;
using MacMon.Runtime;
using MonCore.Monitoring;

namespace MacMon;

/// <summary>A frozen investigation. It never changes live selection or restores actionable process targets.</summary>
internal sealed class IncidentWorkspace
{
    internal IncidentRecording Recording { get; private set; }
    internal IReadOnlyList<MonitorSample> Samples { get; }
    internal IReadOnlyDictionary<SampleKey, ConnectionCapture> Traffic { get; }
    internal int Index { get; private set; }
    internal MonitorSample? Selected => Samples.Count == 0 ? null : Samples[Index];
    internal CaptureMetric Metric => Recording.Metric;

    internal IncidentWorkspace(IncidentRecording recording)
    {
        Recording = recording;
        Samples = recording.Observations.Select(item => item.Sample with { Timestamp = item.Sample.Timestamp.ToLocalTime() }).ToArray();
        Traffic = recording.Observations.Where(item => item.Network is not null).ToDictionary(
            item => SampleKey.Of(item.Sample), item => new ConnectionCapture(item.Sample, null, item.Owners, item.Network));
        Index = Math.Clamp(recording.SelectedIndex, 0, Math.Max(0, Samples.Count - 1));
    }

    internal static IncidentWorkspace Capture(IReadOnlyList<MonitorSample> samples,
        IReadOnlyList<ConnectionCapture> traffic, MonitorSample? selected, CaptureMetric metric = CaptureMetric.Cpu)
    {
        var retained = samples.TakeLast(3600).ToArray();
        var byKey = traffic.GroupBy(item => SampleKey.Of(item.Sample)).ToDictionary(group => group.Key, group => group.Last());
        var observations = retained.Select((sample, index) =>
        {
            var capture = byKey.GetValueOrDefault(SampleKey.Of(sample));
            var changes = IncidentTimeline.Changes(index > 0 ? retained[index - 1] : null, sample);
            return new IncidentObservation(sample, capture?.Network is { } network
                ? network with { Flows = [], CurrentFlows = null } : null,
                capture?.Owners ?? [], changes?.Started, changes?.Stopped);
        }).ToArray();
        var at = selected is null ? retained.Length - 1 : Array.FindIndex(retained, SampleKey.Of(selected).Matches);
        return new(new(IncidentRecording.CurrentVersion, Stopwatch.Frequency, observations, metric, Math.Max(0, at < 0 ? retained.Length - 1 : at)));
    }

    internal void Select(int index) => Index = Math.Clamp(index, 0, Math.Max(0, Samples.Count - 1));
    internal void SetMetric(CaptureMetric metric) => Recording = Recording with { Metric = metric };
    internal void SetEvents(IncidentEventResult events) => Recording = Recording with { WindowsEvents = events };
    internal IncidentRecording Snapshot() => Recording with { SelectedIndex = Index };
    internal IncidentTimeline.Comparison? Compare() => Selected is { } selected
        ? IncidentTimeline.Compare(Samples, selected, Metric, Traffic) : null;

    internal string Coverage => Selected is not { } sample ? UiText.Get("No retained observations") :
        UiText.Format("{0} observations · {1} gaps · {2} retained process rows · {3} unavailable processes",
            Samples.Count, Samples.Count(item => item.IsGap), sample.Processes.Count, sample.UnavailableProcesses);
}

internal sealed record SavedIncident(string Path, DateTimeOffset SavedAt)
{
    public override string ToString() => $"{System.IO.Path.GetFileName(Path)} · {SavedAt.LocalDateTime:g}";
}

internal static class IncidentLibrary
{
    internal static string Folder => Path.Combine(MacPaths.AppSupport, "Incidents");
    internal static IReadOnlyList<SavedIncident> List(string? folder = null, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        folder ??= Folder;
        try
        {
            return Directory.EnumerateFiles(folder, "*.mmincident", new EnumerationOptions { AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = false })
                .Select(path =>
                {
                    token.ThrowIfCancellationRequested();
                    return new SavedIncident(path, File.GetLastWriteTimeUtc(path));
                }).OrderByDescending(item => item.SavedAt).ThenBy(item => item.Path, StringComparer.Ordinal).Take(200).ToArray();
        }
        catch (DirectoryNotFoundException) { return []; }
    }
    internal static IReadOnlyList<SavedIncident> ListFolders(IReadOnlyList<string> folders, CancellationToken token) =>
        folders.SelectMany(folder => List(folder, token)).DistinctBy(item => item.Path, StringComparer.Ordinal)
            .OrderByDescending(item => item.SavedAt).ThenBy(item => item.Path, StringComparer.Ordinal).Take(200).ToArray();
    internal static string Save(IncidentWorkspace workspace, string? folder = null)
    {
        folder ??= Folder;
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, $"MacMon-{DateTimeOffset.UtcNow:yyyyMMddTHHmmssfffZ}-{Guid.NewGuid():N}.mmincident");
        MacEvidenceFiles.SaveIncident(path, workspace.Snapshot(), overwrite: false);
        return path;
    }
}

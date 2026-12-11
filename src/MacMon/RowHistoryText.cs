using System.Diagnostics;
using System.Globalization;
using System.Text;
using MonCore.MacOS;
using MonCore.Monitoring;

namespace MacMon;

/// <summary>Copies bounded retained observations, preserving missing values and exact identities.</summary>
public static class RowHistoryText
{
    private static string Cell(string text) => text.Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ');
    private static string Number(double? value) => value is { } number && double.IsFinite(number)
        ? number.ToString("0.###", CultureInfo.InvariantCulture) : "—";
    private static void Row(StringBuilder text, params string[] values) => text.AppendLine(string.Join('\t', values.Select(Cell)));
    private static StringBuilder Header(string title, params string[] columns)
    {
        var text = new StringBuilder().AppendLine(title);
        Row(text, columns.Select(UiText.Get).ToArray()); return text;
    }
    internal static MonitorSample[] Window(IReadOnlyList<MonitorSample> samples)
    {
        if (samples.Count == 0) return [];
        var end = samples[^1];
        return samples.Where(sample => sample.MonotonicTimestamp <= end.MonotonicTimestamp &&
            (end.MonotonicTimestamp - sample.MonotonicTimestamp) / (double)Stopwatch.Frequency <= 30).TakeLast(31).ToArray();
    }
    internal static ProcessUsage[] Members(ProcessUsage target, bool grouped, MonitorSample sample) => sample.Processes.Where(p => grouped
        ? MacFrameSource.IdentityPolicy.Comparer.Equals(MacFrameSource.IdentityPolicy.ExecutableKey(p), MacFrameSource.IdentityPolicy.ExecutableKey(target))
        : p.Identity == target.Identity && p.ImagePath == target.ImagePath).ToArray();
    private static double? Sum(ProcessUsage[] members, Func<ProcessUsage, double?> value) => members.Length == 0 || members.Any(p => value(p) is null)
        ? null : members.Sum(p => value(p)!.Value);
    private static void Metrics(StringBuilder text, MonitorSample sample, string state, ProcessUsage[] members)
    {
        Row(text, sample.Timestamp.ToString("O"), state, string.Join(",", members.Select(p => p.ProcessId)),
            Number(sample.IsGap ? null : Sum(members, p => p.ObservedCpuPercent)),
            Number(Sum(members, p => p.WorkingSetBytes)), Number(sample.IsGap ? null : Sum(members, p => p.IoBytesPerSecond)),
            Number(Sum(members, p => p.ThreadCount)));
    }
    public static string Process(ProcessUsage target, bool grouped, IReadOnlyList<MonitorSample> samples)
    {
        var text = Header(UiText.Get("History") + " · " + target.Name + " · " + target.ImagePath,
            "Observed", "Status", "PID", "CPU", "Resident bytes", "I/O bytes/s", "Threads");
        foreach (var sample in Window(samples))
        {
            var members = Members(target, grouped, sample);
            Metrics(text, sample, UiText.Get(sample.IsGap || members.Length == 0 ? "Unavailable" : "Observed"), members);
        }
        return text.ToString();
    }
    public static string Job(LaunchdJobId target, IReadOnlyList<MonitorSample> samples, Func<long, LaunchdSnapshot?> inventoryAt)
    {
        var text = Header(UiText.Get("History") + " · " + target.Label + " · " + LaunchdPresentation.Context(target.Context),
            "Observed", "Status", "PID", "CPU", "Resident bytes", "I/O bytes/s", "Threads");
        text.AppendLine(UiText.Get("Job history contains verified host observations only."));
        foreach (var sample in Window(samples))
        {
            var inventory = inventoryAt(sample.MonotonicTimestamp);
            var job = inventory?.Context == target.Context ? inventory.Jobs.FirstOrDefault(j => j.Id == target) : null;
            var process = job is null ? null : LaunchdPresentation.Match(job, sample, true);
            Metrics(text, sample, job is null ? UiText.Get("Unavailable") : job.ReportedPid is > 0 ? UiText.Get("Running") : UiText.Get("Not running"),
                process is null ? [] : [process]);
        }
        return text.ToString();
    }
    public static string Traffic(ConnectionRow target, ConnectionCapture end, IReadOnlyList<ConnectionCapture> history)
    {
        var text = Header(UiText.Get("Traffic history") + " · " + target.Name + " · " + target.Path,
            "Observed", "Status", "Receive/s", "Send/s", "Received", "Sent");
        foreach (var capture in history.Where(c => ConnectionTrafficPresentation.Moment(c) <= ConnectionTrafficPresentation.Moment(end) &&
            ConnectionTrafficPresentation.Moment(c) >= ConnectionTrafficPresentation.Moment(end) - 30).TakeLast(31))
        {
            var row = TrafficRow(target, end, capture);
            Row(text, capture.Sample.Timestamp.ToString("O"), UiText.Get(row is null ? "Unavailable" : row.TrafficIncomplete ? "Incomplete" : "Observed"),
                Number(row?.ReceiveRateValue), Number(row?.SendRateValue), Number(row?.ReceivedBytes), Number(row?.SentBytes));
        }
        return text.ToString();
    }
    private static ConnectionRow? TrafficRow(ConnectionRow target, ConnectionCapture end, ConnectionCapture capture)
    {
        return end.Network is not null && capture.Network?.ObservationSessionId == end.Network.ObservationSessionId && !capture.Sample.IsGap &&
                (capture.Network.Quality & (ProcessNetworkQuality.Unavailable | ProcessNetworkQuality.WarmingUp)) == 0
                ? ConnectionsPresentation.All(capture, [], trafficSeconds: 0).FirstOrDefault(r => r.Key == target.Key) : null;
    }
}

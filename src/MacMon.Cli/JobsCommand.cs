using System.CommandLine;
using MacMon.Runtime;
using MonCore.Monitoring;
using MonCore.Terminal;

namespace MacMon.Cli;

internal static class JobsCommand
{
    internal static void Add(RootCommand root, Func<MacMonitor> create, TextWriter output, TextWriter error)
    {
        var command = new Command("jobs", "Loaded launchd jobs with verified CPU, resident-memory, I/O and optional observed worker totals");
        var monitoring = new MonitoringOptions(command);
        var top = TerminalCommandSupport.Count("--top", "Unpinned rows; 0 is All", 20, 0, 1000);
        var duration = TerminalCommandSupport.Count("--duration", "Observation window in seconds", 5, 1, 60);
        var sort = new Option<string>("--sort") { DefaultValueFactory = _ => "cpu" }; sort.AcceptOnlyFromAmong("cpu", "memory", "io", "name");
        var filter = new Option<string>("--filter") { DefaultValueFactory = _ => "" };
        var status = new Option<string>("--status") { DefaultValueFactory = _ => "all" }; status.AcceptOnlyFromAmong("all", "running", "stopped");
        var workers = new Option<bool>("--workers") { DefaultValueFactory = _ => true, Description = "Sum verified host and observed descendants; other job roots are boundaries" };
        var format = CliCsv.Format(); var noColor = new Option<bool>("--no-color");
        command.Add(top); command.Add(duration); command.Add(sort); command.Add(filter); command.Add(status); command.Add(workers); command.Add(format); command.Add(noColor);
        TerminalCommandSupport.SetAction(command, error, async (parsed, token) =>
        {
            if (parsed.GetValue(filter)!.Length > 256) throw new ArgumentException("Filter exceeds 256 characters.");
            await using var monitor = create(); monitor.Configure(monitoring.Read(parsed));
            await using var lease = await monitor.Runtime.AcquireAsync(token);
            await monitor.Runtime.CurrentAsync(token);
            await Task.Delay(TimeSpan.FromSeconds(parsed.GetValue(duration)), token);
            var inventory = await monitor.JobsAsync("", 200, token, includeAll: true);
            var frame = await monitor.Runtime.CurrentAsync(token);
            if (inventory.Data is not MacJobs jobs || !jobs.Available || frame is null || !monitor.Runtime.IsFresh(frame))
                return await CliCommand.WriteAsync(inventory with { Status = "unavailable" }, monitor, output, parsed.GetValue(format)!, parsed.GetValue(noColor));
            var ranked = InteractiveWatch.Processes(monitor.Runtime.ReadAfter(0), frame, "cpu", "", 0).ToDictionary(p => p.Identity);
            var table = InteractiveWatch.JobsTable(jobs, frame.Frame.Full, ranked, parsed.GetValue(sort)!, parsed.GetValue(status) switch { "running" => 1, "stopped" => 2, _ => 0 }, parsed.GetValue(workers), parsed.GetValue(filter)!, 0);
            var truncated = parsed.GetValue(top) > 0 && table.Rows.Count > parsed.GetValue(top);
            if (truncated) table = table with { Rows = table.Rows.Take(parsed.GetValue(top)).ToArray() };
            var data = new MacJobMetricsReport(jobs.ObservedAtUtc, jobs.Scope, parsed.GetValue(workers), table.Rows.Select(row => new MacJobMetrics(row.Cells[0], int.TryParse(row.Cells[1], out var pid) ? pid : null,
                row.Cells[2], Read(row.Cells[3]), ulong.TryParse(row.Cells[4], out var rss) ? rss : null, Read(row.Cells[5]), int.Parse(row.Cells[6], System.Globalization.CultureInfo.InvariantCulture), int.Parse(row.Cells[7], System.Globalization.CultureInfo.InvariantCulture)) { Identity = jobs.Jobs.FirstOrDefault(j => j.Label == row.Key)?.Identity }).ToArray())
            { Available = jobs.Available, UserId = jobs.UserId, Manager = jobs.Manager, Truncated = truncated };
            if (parsed.GetValue(format) == "table") { TerminalAppearance.RenderReport(table, output, parsed.GetValue(noColor)); return 0; }
            return await CliCommand.WriteAsync(new(frame, data, Count: data.Jobs.Count, Truncated: data.Truncated, Historical: true, Freshness: "recentObservation"), monitor, output, parsed.GetValue(format)!, parsed.GetValue(noColor));
        }, _ => "Jobs query failed; check query bounds and caller bootstrap-context access.");
        root.Add(command);
    }
    private static double? Read(string value) => double.TryParse(value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var number) ? number : null;
}

public sealed record MacJobMetrics(string Label, int? Pid, string State, double? CpuPercent, ulong? ResidentBytes, double? IoBytesPerSecond, int ObservedWorkers, int LastExitStatus)
{
    public MacIdentity? Identity { get; init; }
}
public sealed record MacJobMetricsReport(DateTimeOffset ObservedAtUtc, string Scope, bool IncludeWorkers, IReadOnlyList<MacJobMetrics> Jobs)
{
    public bool Available { get; init; }
    public uint? UserId { get; init; }
    public string? Manager { get; init; }
    public bool Truncated { get; init; }
}

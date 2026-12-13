using System.CommandLine;
using MacMon.Runtime;
using MonCore.Terminal;

namespace MacMon.Cli;

internal static class ArchiveCommands
{
    internal static void Add(RootCommand root, Func<MacMonitor> createMonitor, TextWriter output, TextWriter error)
    {
        var usage = new Command("usage-history", "Read saved GUI Usage; dates use the archive time zone, not live session totals");
        var first = new Option<string>("--start-date") { Required = true, Description = "First inclusive calendar date yyyy-MM-dd" };
        var last = new Option<string>("--end-date") { Required = true, Description = "Last inclusive calendar date, at most 35 days" };
        var sort = new Option<string>("--sort") { DefaultValueFactory = _ => "cpu-time" };
        sort.AcceptOnlyFromAmong("cpu-time", "io", "processes", "last-active");
        var filter = new Option<string>("--filter") { DefaultValueFactory = _ => "", Description = "Public names only" };
        var top = TerminalCommandSupport.Count("--top", "Maximum applications", 20, 1, 200);
        var usageFile = new Option<string?>("--file") { Description = "Absolute archive path; defaults to MacMon GUI usage-history.json" };
        usage.Add(first); usage.Add(last); usage.Add(sort); usage.Add(filter); usage.Add(top); usage.Add(usageFile);
        Bind(usage, (archives, parsed, token) => archives.UsageAsync(parsed.GetValue(first)!, parsed.GetValue(last)!,
            parsed.GetValue(sort)!, parsed.GetValue(filter)!, parsed.GetValue(top), parsed.GetValue(usageFile), token));
        root.Add(usage);

        var trends = CreateTrends("trends"); root.Add(trends);

        Command CreateTrends(string name)
        {
            var trends = new Command(name, "Read a page of saved UTC-minute resource trends with whole-window coverage and peak");
            var metric = new Option<string>("--metric") { Required = true, Description = "Mac ResourceTrendMetric, e.g. Cpu, MemoryPercent, PrimaryDiskLatency or Gpu" };
            var hours = TerminalCommandSupport.Count("--hours", "Elapsed window hours", 24, 1, 168);
            var end = new Option<DateTimeOffset?>("--end-utc") { Description = "Fixed window end; defaults to current minute end" };
            var before = new Option<DateTimeOffset?>("--before-utc") { Description = "Exclusive minute cursor from nextBeforeUtc; keep end fixed" };
            var limit = TerminalCommandSupport.Count("--limit", "Minute points per page", 120, 1, 240);
            var source = new Option<string>("--source") { DefaultValueFactory = _ => "session", Description = "session or background committed resource history" };
            source.AcceptOnlyFromAmong("session", "background"); trends.Add(source);
            var trendFile = new Option<string?>("--file") { Description = "Absolute archive path; defaults to MacMon GUI resource-trends.json.gz" };
            var cli = new Option<bool>("--cli"); var directory = new Option<string?>("--record-directory"); trends.Add(cli); trends.Add(directory);
            trends.Add(metric); trends.Add(hours); trends.Add(end); trends.Add(before); trends.Add(limit); trends.Add(trendFile);
            Bind(trends, (archives, parsed, token) => archives.TrendsAsync(parsed.GetValue(metric)!, parsed.GetValue(hours),
                parsed.GetValue(end), parsed.GetValue(before), parsed.GetValue(limit), InvestigationCommands.ResolveRecordingFile(parsed.GetValue(trendFile), parsed.GetValue(cli), parsed.GetValue(directory), "cli-resource-trends.json.gz"), token, Enum.Parse<MacArchiveSource>(parsed.GetValue(source)!, true)));
            return trends;
        }
        // Added after the history parent is registered.
        root.Subcommands.Single(c => c.Name == "history").Add(CreateTrends("trends"));

        var incidents = new Command("incidents", "Read saved Mac .mmincident investigations; never record, delete or restore a live session");
        var list = new Command("list", "List saved incident filenames and modification metadata without opening recordings");
        var folder = new Option<string?>("--folder") { Description = "Absolute folder; defaults to MacMon GUI Incidents" };
        var fileLimit = TerminalCommandSupport.Count("--limit", "Maximum files", 20, 1, 200);
        list.Add(folder); list.Add(fileLimit);
        Bind(list, (archives, parsed, token) => archives.ListIncidentsAsync(parsed.GetValue(folder), parsed.GetValue(fileLimit), token));
        var read = new Command("read", "Read resource/process observations from one saved Mac incident; private evidence text is omitted");
        var file = new Option<string>("--file") { Required = true, Description = "Absolute .mmincident path or filename in the default GUI incident library" };
        var offset = TerminalCommandSupport.Count("--offset", "Zero-based observation offset", 0, 0, 3599);
        var points = TerminalCommandSupport.Count("--limit", "Observations per page", 20, 1, 120);
        var processes = TerminalCommandSupport.Count("--top", "Process rows per observation", 10, 1, 100);
        read.Add(file); read.Add(offset); read.Add(points); read.Add(processes);
        Bind(read, (archives, parsed, token) => archives.IncidentAsync(parsed.GetValue(file)!, parsed.GetValue(offset),
            parsed.GetValue(points), parsed.GetValue(processes), token));
        incidents.Add(list); incidents.Add(read); root.Add(incidents);

        void Bind(Command command, Func<MacArchives, ParseResult, CancellationToken, Task<MacResult>> query)
        {
            var format = CliCsv.Format();
            var noColor = new Option<bool>("--no-color");
            command.Add(format); command.Add(noColor);
            TerminalCommandSupport.SetAction(command, error, async (parsed, token) =>
            {
                await using var monitor = createMonitor();
                var result = await query(monitor.Archives, parsed, token);
                return await CliCommand.WriteAsync(result, monitor, output, parsed.GetValue(format)!, parsed.GetValue(noColor));
            }, _ => "MacMon archive query failed. Check --help, absolute paths and query bounds.");
        }
    }
}

using System.CommandLine;
using MacMon.Runtime;
using MonCore.Terminal;

namespace MacMon.Cli;

internal static class InvestigationCommands
{
    internal static void Add(RootCommand root, Func<MacMonitor> create, TextWriter output, TextWriter error)
    {
        var history = root.Subcommands.Single(command => command.Name == "history");
        history.Add(Inspect("investigate", "history"));
        var incident = new Command("incident", "Record, watch, inspect or compare native Mac incidents");
        incident.Add(Inspect("inspect", "incident"));
        var compare = new Command("compare", "Compare two saved Mac incidents without sampling");
        var first = new Argument<string>("first"); var second = new Argument<string>("second");
        var metric = new Option<string?>("--metric"); var format = CliCsv.Format(); var noColor = new Option<bool>("--no-color");
        compare.Add(first); compare.Add(second); compare.Add(metric); compare.Add(format); compare.Add(noColor);
        TerminalCommandSupport.SetAction(compare, error, async (parsed, token) =>
        {
            await using var monitor = create();
            return await CliCommand.WriteAsync(await monitor.Archives.CompareIncidentsAsync(Path.GetFullPath(parsed.GetValue(first)!), Path.GetFullPath(parsed.GetValue(second)!), parsed.GetValue(metric), token), monitor,
                output, parsed.GetValue(format)!, parsed.GetValue(noColor));
        }, _ => "Incident comparison failed; choose two readable Mac incidents with a compatible metric.");
        incident.Add(compare); incident.Add(RecordCommand.Create(create, output, error));
        incident.Add(IncidentWatchCommand.Create(create, output, error));
        root.Add(incident);

        Command Inspect(string name, string source)
        {
            var command = new Command(name, "Inspect the nearest retained observation or a resource peak, with before/during/after evidence");
            var file = new Option<string?>("--file"); var positional = new Argument<string?>("file") { Arity = ArgumentArity.ZeroOrOne };
            var at = new Option<DateTimeOffset?>("--at"); var index = new Option<int?>("--index"); var peak = new Option<bool>("--peak");
            var metric = new Option<string?>("--metric");
            var cli = new Option<bool>("--cli") { Description = "Use the default CLI recording directory" };
            var directory = new Option<string?>("--record-directory"); var format = CliCsv.Format(); var noColor = new Option<bool>("--no-color");
            command.Add(file); if (source == "incident") command.Add(positional);
            command.Add(at); command.Add(index); command.Add(peak); command.Add(metric); command.Add(cli); command.Add(directory); command.Add(format); command.Add(noColor);
            TerminalCommandSupport.SetAction(command, error, async (parsed, token) =>
            {
                var selectedFile = ResolveRecordingFile(parsed.GetValue(file) ?? (source == "incident" ? parsed.GetValue(positional) : null), parsed.GetValue(cli), parsed.GetValue(directory), "cli-history.mmh.gz");
                if (selectedFile is not null) selectedFile = Path.GetFullPath(selectedFile);
                if (source != "history" && parsed.GetValue(cli)) throw new ArgumentException("--cli requires history.");
                await using var monitor = create();
                return await CliCommand.WriteAsync(await monitor.Archives.InvestigateAsync(selectedFile, source, parsed.GetValue(metric), parsed.GetValue(at), parsed.GetValue(index), parsed.GetValue(peak), token),
                    monitor, output, parsed.GetValue(format)!, parsed.GetValue(noColor));
            }, _ => "Investigation failed; select retained evidence and one timestamp, index or peak.");
            return command;
        }
    }
    internal static string? ResolveRecordingFile(string? file, bool cli, string? directory, string name)
    {
        if (file is not null && cli || directory is not null && !cli) throw new ArgumentException("Choose --file or --cli; --record-directory requires --cli.");
        return cli ? Path.Combine(RecordingDirectory(directory), name) : file is null ? null : Path.GetFullPath(file);
    }
    internal static string RecordingDirectory(string? directory = null) => Path.GetFullPath(directory ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Library", "Application Support", "MacMon", "Cli", "Recordings"));
}

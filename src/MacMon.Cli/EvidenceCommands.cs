using System.CommandLine;
using MacMon.Runtime;
using MonCore.Terminal;

namespace MacMon.Cli;

internal static class EvidenceCommands
{
    internal static void Add(RootCommand root, Func<MacMonitor> createMonitor, TextWriter output, TextWriter error)
    {
        var history = new Command("history", "Read committed Mac GUI detailed history without restoring or modifying it");
        var start = new Option<DateTimeOffset>("--start-utc") { Required = true, Description = "Inclusive start with UTC offset" };
        var end = new Option<DateTimeOffset>("--end-utc") { Required = true, Description = "Exclusive end; at most one hour" };
        var sort = new Option<string>("--sort") { DefaultValueFactory = _ => "cpu" };
        sort.AcceptOnlyFromAmong("cpu", "memory", "io", "threads");
        var offset = TerminalCommandSupport.Count("--offset", "Matching observation offset", 0, 0, 3600);
        var limit = TerminalCommandSupport.Count("--limit", "Observations per page", 20, 1, 30);
        var top = TerminalCommandSupport.Count("--top", "Retained processes per observation", 3, 1, 5);
        var file = new Option<string?>("--file") { Description = "Absolute history.mmh.gz path; defaults to GUI checkpoint" };
        history.Add(start); history.Add(end); history.Add(sort); history.Add(offset); history.Add(limit); history.Add(top); history.Add(file);
        Bind(history, (monitor, parsed, token) => monitor.Archives.DetailedHistoryAsync(parsed.GetValue(start), parsed.GetValue(end),
            parsed.GetValue(sort)!, parsed.GetValue(offset), parsed.GetValue(limit), parsed.GetValue(top), parsed.GetValue(file), token));
        root.Add(history);

        var events = new Command("events", "Read bounded Mac diagnostic report and unified error/fault metadata; private text is omitted");
        var eventStart = new Option<DateTimeOffset>("--start-utc") { Required = true };
        var eventEnd = new Option<DateTimeOffset>("--end-utc") { Required = true, Description = "Exclusive end; at most 24 hours" };
        var app = new Option<string>("--application") { DefaultValueFactory = _ => "", Description = "Public report name filter; maximum 256 characters" };
        var eventOffset = TerminalCommandSupport.Count("--offset", "Matching event offset", 0, 0, 500);
        var eventLimit = TerminalCommandSupport.Count("--limit", "Events per page", 50, 1, 100);
        var hideNames = new Option<bool>("--hide-names");
        events.Add(eventStart); events.Add(eventEnd); events.Add(app); events.Add(eventOffset); events.Add(eventLimit); events.Add(hideNames);
        Bind(events, (monitor, parsed, token) => monitor.Evidence.EventsAsync(parsed.GetValue(eventStart), parsed.GetValue(eventEnd),
            parsed.GetValue(app)!, parsed.GetValue(eventOffset), parsed.GetValue(eventLimit), !parsed.GetValue(hideNames), token));
        root.Add(events);

        var diagnose = new Command("diagnose", "Triage Mac slow, freeze or crash symptoms with observed evidence, missing coverage and next checks");
        var symptom = new Option<string>("--symptom") { DefaultValueFactory = _ => "slow" };
        symptom.AcceptOnlyFromAmong("slow", "freeze", "crash");
        var time = new Option<DateTimeOffset?>("--incident-utc") { Description = "Past incident time; uses saved GUI history and native evidence" };
        var application = new Option<string>("--application") { DefaultValueFactory = _ => "" };
        var hide = new Option<bool>("--hide-names");
        var historyFile = new Option<string?>("--history-file") { Description = "Absolute Mac history path; requires --incident-utc" };
        var incidentFile = new Option<string?>("--incident-file") { Description = "Absolute .mmincident path; uses saved selection if time omitted" };
        diagnose.Add(symptom); diagnose.Add(time); diagnose.Add(application); diagnose.Add(hide); diagnose.Add(historyFile); diagnose.Add(incidentFile);
        Bind(diagnose, (monitor, parsed, token) => monitor.DiagnoseAsync(parsed.GetValue(symptom)!, parsed.GetValue(time),
            parsed.GetValue(application)!, !parsed.GetValue(hide), parsed.GetValue(historyFile), parsed.GetValue(incidentFile), token));
        root.Add(diagnose);

        void Bind(Command command, Func<MacMonitor, ParseResult, CancellationToken, Task<MacResult>> query)
        {
            var format = TerminalCommandSupport.Format("table or json"); var noColor = new Option<bool>("--no-color");
            command.Add(format); command.Add(noColor);
            TerminalCommandSupport.SetAction(command, error, async (parsed, token) =>
            {
                await using var monitor = createMonitor();
                var result = await query(monitor, parsed, token);
                return await CliCommand.WriteAsync(result, monitor, output, parsed.GetValue(format)!, parsed.GetValue(noColor));
            }, _ => "MacMon evidence query failed. Check --help, absolute paths and interval bounds.");
        }
    }
}

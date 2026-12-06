using System.CommandLine;
using MacMon.Runtime;
using MonCore.Terminal;

namespace MacMon.Cli;

internal static class CrashCommand
{
    internal static void Add(RootCommand root, Func<MacMonitor> create, TextWriter output, TextWriter error)
    {
        var command = new Command("crashes", "Group recurring native crash/hang signatures; raw reasons, report IDs and paths remain omitted");
        var days = TerminalCommandSupport.Count("--days", "Retained report window in days", 30, 1, 30);
        var filter = new Option<string>("--filter") { DefaultValueFactory = _ => "" }; var format = CliCsv.Format(); var noColor = new Option<bool>("--no-color");
        command.Add(days); command.Add(filter); command.Add(format); command.Add(noColor);
        TerminalCommandSupport.SetAction(command, error, async (parsed, token) =>
        {
            await using var monitor = create();
            return await CliCommand.WriteAsync(await monitor.Evidence.CrashesAsync(parsed.GetValue(days), parsed.GetValue(filter)!, token), monitor, output, parsed.GetValue(format)!, parsed.GetValue(noColor));
        }, _ => "Crash query failed; check diagnostic-report access and filter bounds."); root.Add(command);
    }
}

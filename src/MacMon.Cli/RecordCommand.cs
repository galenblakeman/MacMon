using System.CommandLine;
using MacMon.Runtime;
using MonCore.Terminal;

namespace MacMon.Cli;

internal static class RecordCommand
{
    internal static void Add(RootCommand root, Func<MacMonitor> createMonitor, TextWriter output, TextWriter error) => root.Add(Create(createMonitor, output, error));
    internal static Command Create(Func<MacMonitor> createMonitor, TextWriter output, TextWriter error)
    {
        var command = new Command("record", "Save a bounded Mac incident, optionally after a sustained resource threshold; no active probes");
        var monitoring = new MonitoringOptions(command);
        var destination = new Option<string>("--output") { Required = true, Description = "Local .mmincident path, including private executable attribution; parent must exist" };
        var duration = TerminalCommandSupport.Count("--duration", "Recording duration or maximum wait for a trigger", 30, 1, 3600);
        var metric = new Option<string>("--metric") { DefaultValueFactory = _ => "Cpu", Description = "Cpu, Memory, PrimaryDisk, SecondaryDisk, Network, Gpu, native thermal/latency, ProcessCpu, ApplicationCpu/Memory/Network, JobCpu/Memory/Network" };
        var target = new Option<string?>("--target") { Description = "PID, exact application name/path, or caller-context job label for targeted thresholds (resident MiB, decimal Mbps, or machine-capacity CPU %)" };
        var endpoints = new Option<bool>("--include-endpoints"); command.Add(target); command.Add(endpoints);
        var threshold = new Option<double?>("--threshold") { Description = "At least this raw-unit value for --for consecutive observed seconds" };
        var hold = TerminalCommandSupport.Count("--for", "Sustained observed seconds", 3, 1, 300);
        var before = TerminalCommandSupport.Count("--before", "Pre-trigger context seconds", 30, 0, 120);
        var after = TerminalCommandSupport.Count("--after", "Post-trigger context seconds", 30, 0, 120);
        var events = new Option<bool>("--events") { Description = "Save available native report/log text and coverage locally; this may contain private data" };
        var overwrite = new Option<bool>("--overwrite") { Description = "Allow replacing an unchanged existing incident only after a complete recording" };
        var format = TerminalCommandSupport.Format("Completion summary as table or json"); var noColor = new Option<bool>("--no-color");
        command.Add(destination); command.Add(duration); command.Add(metric); command.Add(threshold); command.Add(hold);
        command.Add(before); command.Add(after); command.Add(events); command.Add(overwrite); command.Add(format); command.Add(noColor);
        TerminalCommandSupport.SetAction(command, error, async (parsed, token) =>
        {
            if (parsed.GetValue(threshold) is null && new Option[] { hold, before, after }.Any(option => parsed.GetResult(option) is { Implicit: false }))
                throw new ArgumentException("--for, --before and --after require --threshold.");
            var options = new MacRecordingOptions(parsed.GetValue(destination)!, parsed.GetValue(duration), parsed.GetValue(metric)!,
                parsed.GetValue(threshold), parsed.GetValue(hold), parsed.GetValue(before), parsed.GetValue(after), parsed.GetValue(events), parsed.GetValue(overwrite)) { Target = parsed.GetValue(target), IncludeEndpoints = parsed.GetValue(endpoints) }.Validated();
            await using var monitor = createMonitor(); monitor.Configure(monitoring.Read(parsed));
            var result = await monitor.RecordAsync(options, token);
            return await CliCommand.WriteAsync(result, monitor, output, parsed.GetValue(format)!, parsed.GetValue(noColor));
        }, _ => "MacMon recording failed. Check metric/units, time bounds and output ownership; existing evidence is preserved.");
        return command;
    }
}

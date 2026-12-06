using System.CommandLine;

namespace MacMon.Cli;

internal static class CliCommandLocalization
{
    // Only display descriptions are localized. Command names, accepted values and protocol fields remain invariant.
    internal static readonly Dictionary<string, string> Commands = new()
    {
        ["snapshot"] = "Resources", ["processes"] = "Processes", ["process"] = "Process details", ["connections"] = "Connections",
        ["jobs"] = "Jobs", ["usage"] = "Usage", ["hardware"] = "Hardware information", ["sample"] = "Performance", ["devices"] = "Monitored devices",
        ["sensors"] = "Hardware sensors", ["traffic"] = "Traffic", ["watch"] = "Interactive monitoring", ["usage-history"] = "Saved Usage",
        ["trends"] = "Resource trends", ["incidents"] = "Incidents", ["list"] = "List", ["read"] = "Read", ["history"] = "History",
        ["events"] = "Events", ["diagnose"] = "Diagnosis", ["settings"] = "CLI settings", ["show"] = "Show saved CLI settings.",
        ["reset"] = "Reset saved CLI settings.", ["set"] = "Change saved CLI settings.", ["record"] = "Save incident", ["incident"] = "Incident",
        ["compare"] = "Compare incidents", ["investigate"] = "Investigation", ["inspect"] = "Investigation", ["export"] = "Export CSV",
        ["update"] = "Updates", ["check"] = "Check for updates", ["install"] = "Download update", ["crashes"] = "Crashes and hangs"
    };
    internal static readonly Dictionary<string, string> Options = new()
    {
        ["--disk"] = "Primary disk", ["--disk2"] = "Secondary disk", ["--interface"] = "Network interface", ["--gpu"] = "GPU",
        ["--sensors"] = "Hardware sensors", ["--traffic"] = "Toggle native traffic", ["--network"] = "Toggle native traffic",
        ["--no-settings"] = "Ignore saved CLI settings", ["--include-paths"] = "Include executable paths", ["--settings"] = "CLI settings file",
        ["--no-save"] = "Do not save interactive changes.", ["--pinned-only"] = "Only pinned rows", ["--record-directory"] = "CLI recording directory",
        ["--record-retention"] = "Retention in seconds", ["--checkpoint-interval"] = "Checkpoint interval in seconds", ["--apps-only"] = "Only application bundles",
        ["--group"] = "Group executable paths", ["--top"] = "Maximum rows (0 = All)", ["--sort"] = "Sort", ["--filter"] = "Search",
        ["--tab"] = "View", ["--no-color"] = "Disable colored output.", ["--include-endpoints"] = "Include connection endpoints",
        ["--format"] = "Output format", ["--file"] = "Recording file", ["--output"] = "Output file", ["--source"] = "Source", ["--kind"] = "Data",
        ["--start-utc"] = "Start time (UTC)", ["--end-utc"] = "End time (UTC)", ["--start-date"] = "Start date", ["--end-date"] = "End date",
        ["--pid"] = "PID", ["--expected-start-token"] = "Expected process start token", ["--expected-domain"] = "Process lifetime domain",
        ["--duration"] = "Duration in seconds", ["--interval"] = "Interval in seconds", ["--wait"] = "Wait in seconds", ["--hours"] = "Hours",
        ["--before-utc"] = "Exclusive minute cursor", ["--limit"] = "Page size", ["--offset"] = "Offset", ["--folder"] = "Folder",
        ["--metric"] = "Metric", ["--at"] = "Selected time (UTC)", ["--incident-utc"] = "Selected time (UTC)", ["--index"] = "Observation index",
        ["--peak"] = "Peak", ["--cli"] = "Read CLI recordings", ["--history-file"] = "History file", ["--incident-file"] = "Incident file",
        ["--application"] = "Application", ["--hide-names"] = "Hide application names", ["--symptom"] = "Symptom", ["--status"] = "State",
        ["--workers"] = "Observed workers", ["--target"] = "PID, executable path or launchd label", ["--threshold"] = "Threshold",
        ["--for"] = "Sustained seconds", ["--before"] = "Pre-trigger seconds", ["--after"] = "Post-trigger seconds", ["--events"] = "Save native event evidence",
        ["--overwrite"] = "Replace an existing output file", ["--download-directory"] = "Download directory", ["--days"] = "Days (1–90)",
        ["--maximum-seconds"] = "Watch deadline in seconds (0 = unlimited)", ["--max-captures"] = "Capture limit (0 = unlimited)",
        ["--keep"] = "Completed captures to retain", ["--cooldown"] = "Cooldown in seconds", ["--traffic-seconds"] = "Traffic period", ["--language"] = "Language",
        ["--help"] = "Help"
    };
    internal static void Apply(Command command)
    {
        if (CliText.Language != "en")
        {
            command.Description = command is RootCommand ? "MacMon · " + CliText.Get("Resources") + " · " + CliText.Get("CPU uses machine capacity; memory is resident bytes.") :
                CliText.Get(Commands.GetValueOrDefault(command.Name, command.Name));
            foreach (var option in command.Options)
                if (Options.TryGetValue(option.Name, out var key)) option.Description = CliText.Get(key);
            foreach (var argument in command.Arguments) argument.Description = CliText.Get(argument.Name == "folder" ? "Folder" : "Recording file");
        }
        foreach (var child in command.Subcommands) Apply(child);
    }
}

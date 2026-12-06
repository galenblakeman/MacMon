using System.CommandLine;
using System.Text.Json;
using MonCore.Terminal;

namespace MacMon.Cli;

internal static class SettingsCommand
{
    internal static void Add(RootCommand root, TextWriter output, TextWriter error)
    {
        var settings = new Command("settings", "Inspect or reset CLI-only watch preferences and pins; no GUI settings or collectors");
        foreach (var verb in new[] { "show", "reset" })
        {
            var command = new Command(verb, verb == "show" ? "Show view preferences and public pin labels; private identity keys are omitted" :
                "Reset CLI preferences and pins, preserving an existing file in a private sibling backup");
            var path = new Option<string?>("--settings") { Description = "CLI-only preferences .json path" };
            var format = TerminalCommandSupport.Format("table or json"); var noColor = new Option<bool>("--no-color");
            command.Add(path); command.Add(format); command.Add(noColor);
            TerminalCommandSupport.SetAction(command, error, async (parsed, _) =>
            {
                var store = new CliSettingsStore(parsed.GetValue(path));
                var backup = verb == "reset" ? store.Reset() : null;
                var saved = store.Load(); var p = saved.Preferences;
                var status = saved.Writable ? "ok" : "unavailable";
                if (parsed.GetValue(format) == "json")
                    await output.WriteLineAsync(JsonSerializer.Serialize(new
                    {
                        schemaVersion = 1, source = "MacMon.Cli", status, storageStatus = saved.Status, saved.Writable, backup,
                        data = new { p.Top, p.Tab, p.Filter, p.Grouped, p.PinnedOnly, p.NoColor, p.ProcessSort, p.UsageSort, p.TrafficSort, p.AppsOnly, p.Views, p.IncludeWorkers, p.JobStatus, p.JobSort, p.ConnectionSort, p.JobPins,
                            pins = p.Pins.Select(pin => new { pin.Name, pin.Grouped, binding = pin.FollowsExecutable ? "executable" : "bootScopedLifetime" }).ToArray() }
                    }, CliSettingsStore.Json));
                else TerminalTableRenderer.Render(new(["Storage", "Tab", "Top", "Grouped", "Pins"],
                    [new("settings", [saved.Status, p.Tab, p.Top.ToString(System.Globalization.CultureInfo.InvariantCulture), p.Grouped.ToString(),
                        p.Pins.Length.ToString(System.Globalization.CultureInfo.InvariantCulture)], "")],
                    backup is null ? "CLI-only preferences; private pin keys omitted. Watch merges debounced control changes and saves on exit; --no-save uses defaults and writes nothing." :
                        "Previous preferences preserved in " + backup), output, parsed.GetValue(noColor));
                return saved.Writable ? 0 : 1;
            }, _ => "CLI settings operation failed; the existing preferences file is preserved.");
            settings.Add(command);
        }
        root.Add(settings);
    }
}

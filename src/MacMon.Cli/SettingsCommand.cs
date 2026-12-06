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
                        data = new { p.Top, p.Tab, p.Filter, p.Grouped, p.PinnedOnly, p.NoColor, p.ProcessSort, p.UsageSort, p.TrafficSort, p.AppsOnly, p.Views, p.IncludeWorkers, p.JobStatus, p.JobSort, p.ConnectionSort, p.JobPins, p.TrafficEnabled, p.TrafficSeconds,
                            pins = p.Pins.Select(pin => new { pin.Name, pin.Grouped, binding = pin.FollowsExecutable ? "executable" : "bootScopedLifetime" }).ToArray() }
                    }, CliSettingsStore.Json));
                else TerminalTableRenderer.Render(new(["Storage", "Tab", "Top", "Grouped", "Pins"],
                    [new("settings", [saved.Status, p.Tab, p.Top.ToString(System.Globalization.CultureInfo.InvariantCulture), p.Grouped.ToString(),
                        p.Pins.Length.ToString(System.Globalization.CultureInfo.InvariantCulture)], "")],
                    backup is null ? "CLI-only preferences; private pin keys omitted. Watch merges debounced control changes and saves on exit; --no-save loads preferences without writing; --no-settings uses defaults." :
                        "Previous preferences preserved in " + backup), output, parsed.GetValue(noColor));
                return saved.Writable ? 0 : 1;
            }, _ => "CLI settings operation failed; the existing preferences file is preserved.");
            settings.Add(command);
        }
        var set = new Command("set", "Change explicit CLI-only preferences without starting collectors");
        var setPath = new Option<string?>("--settings"); var network = new Option<bool?>("--network"); network.Aliases.Add("--traffic");
        var period = new Option<int?>("--traffic-seconds"); var limit = new Option<int?>("--top"); var setFormat = TerminalCommandSupport.Format("table or json");
        set.Add(setPath); set.Add(network); set.Add(period); set.Add(limit); set.Add(setFormat);
        TerminalCommandSupport.SetAction(set, error, async (parsed, _) =>
        {
            if (parsed.GetValue(network) is null && parsed.GetValue(period) is null && parsed.GetValue(limit) is null) throw new ArgumentException("Choose a preference to set.");
            var store = new CliSettingsStore(parsed.GetValue(setPath)); var saved = store.Load();
            var updated = saved.Preferences with { TrafficEnabled = parsed.GetValue(network) ?? saved.Preferences.TrafficEnabled,
                TrafficSeconds = parsed.GetValue(period) ?? saved.Preferences.TrafficSeconds, Top = parsed.GetValue(limit) ?? saved.Preferences.Top };
            if (parsed.GetValue(limit) is { } top) updated = updated with { Views = updated.Views.ToDictionary(p => p.Key, p => p.Value with { Top = top }) };
            store.Save(updated.Validated(), saved);
            await output.WriteLineAsync(parsed.GetValue(setFormat) == "json" ? JsonSerializer.Serialize(new { schemaVersion = 1, status = "ok", data = new { updated.Top, updated.TrafficEnabled, updated.TrafficSeconds } }, CliSettingsStore.Json) : "CLI preferences saved."); return 0;
        }, _ => "Settings were not changed; check values and file ownership.");
        settings.Add(set);
        root.Add(settings);
    }
}

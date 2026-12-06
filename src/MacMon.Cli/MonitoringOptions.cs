using System.CommandLine;
using MacMon.Runtime;

namespace MacMon.Cli;

internal sealed class MonitoringOptions
{
    private readonly Option<string?> _disk = new("--disk") { Description = "Primary disk ID from devices; auto means all block-storage drivers" };
    private readonly Option<string?> _disk2 = new("--disk2") { Description = "Distinct second physical disk ID; none disables it" };
    private readonly Option<string?> _network = new("--interface") { Description = "Network interface ID from devices; auto selects an active adapter" };
    private readonly Option<string?> _gpu = new("--gpu") { Description = "GPU ID from devices; auto selects the busiest readable adapter" };
    private readonly Option<bool> _sensors;
    private readonly Option<bool> _traffic;
    internal MonitoringOptions(Command command, bool sensors = false, bool traffic = false)
    {
        _sensors = new("--sensors") { Description = "Enable read-only hardware sensor helpers", DefaultValueFactory = _ => sensors };
        _traffic = new("--traffic") { Description = "Enable native per-app TCP/UDP observations across all interfaces", DefaultValueFactory = _ => traffic };
        command.Add(_disk); command.Add(_disk2); command.Add(_network); command.Add(_gpu); command.Add(_sensors); command.Add(_traffic);
    }
    internal bool TrafficExplicit(ParseResult parsed) => parsed.GetResult(_traffic) is { Implicit: false };
    internal MacMonitorOptions Read(ParseResult parsed) => new MacMonitorOptions(parsed.GetValue(_disk), parsed.GetValue(_disk2),
        parsed.GetValue(_network), parsed.GetValue(_gpu), parsed.GetValue(_sensors), parsed.GetValue(_traffic)).Validated();
}

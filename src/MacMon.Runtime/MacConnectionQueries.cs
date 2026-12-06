using System.Globalization;
using MonCore.Monitoring;

namespace MacMon.Runtime;

public sealed partial class MacMonitor
{
    /// <summary>Public name/PID search uses full-lifetime ownership; endpoints participate only after opt-in.</summary>
    public static CapturedFrame FilterConnections(CapturedFrame frame, string filter, bool appsOnly = false, bool includeEndpoints = false, string sort = "pid")
    {
        if (filter is null || filter.Length > 256 || sort is not ("pid" or "name")) throw new ArgumentException("Invalid connection filter/sort.");
        if (frame.Connections is not { } inventory) return frame;
        var owners = frame.Full.Processes.ToLookup(p => p.Identity);
        ProcessUsage? Owner(NetworkConnection connection) => connection.ProcessCreationTicks is { } start
            ? owners[new(connection.ProcessId, start, connection.LifetimeDomain)].FirstOrDefault() : null;
        var matches = inventory.Connections.Where(connection =>
        {
            var owner = Owner(connection);
            return (!appsOnly || owner is not null && IsApplication(owner)) &&
                (filter.Length == 0 || connection.ProcessId.ToString(CultureInfo.InvariantCulture).Contains(filter, StringComparison.Ordinal) ||
                 MacText.Safe(owner?.Name).Contains(filter, StringComparison.OrdinalIgnoreCase) || includeEndpoints &&
                 (connection.LocalEndpoint.ToString().Contains(filter, StringComparison.OrdinalIgnoreCase) || connection.RemoteEndpoint?.ToString().Contains(filter, StringComparison.OrdinalIgnoreCase) == true));
        });
        var ordered = sort == "name" ? matches.OrderBy(c => MacText.Safe(Owner(c)?.Name), StringComparer.OrdinalIgnoreCase).ThenBy(c => c.ProcessId) : matches.OrderBy(c => c.ProcessId);
        return frame with { Connections = inventory with { Connections = ordered.ToArray() } };
    }
}

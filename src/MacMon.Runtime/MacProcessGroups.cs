using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using MonCore.Headless;
using MonCore.Monitoring;

namespace MacMon.Runtime;

public sealed record MacProcessGroup(string GroupId, string Name, int MemberCount,
    IReadOnlyList<MacIdentity> Members, bool MembersTruncated, double? CpuPercent,
    ulong? ResidentBytes, bool ResidentComplete, double? IoBytesPerSecond, long? Threads);
public sealed record MacGroupedProcesses(string Scope, IReadOnlyList<MacProcessGroup> Groups);
public sealed record MacGroupedSnapshot(MacSystem System, MacGroupedProcesses Processes);

public sealed partial class MacMonitor
{
    public async Task<MacResult> GroupedSnapshotAsync(string sort, string filter, int limit, CancellationToken token, bool terminal = false, bool appsOnly = false)
    {
        Validate(sort, filter, limit, terminal);
        await using var lease = await Runtime.AcquireAsync(token);
        var current = await Runtime.CurrentAsync(token);
        if (current is null || !Runtime.IsFresh(current)) return new(current, null, "unavailable");
        var sample = appsOnly ? current.Frame.Full with { Processes = current.Frame.Full.Processes.Where(IsApplication).ToArray() } : current.Frame.Full;
        var result = ProjectProcessGroups([sample], sample, sort, filter, terminal ? 200 : limit, includeAll: terminal);
        if (terminal && limit > 0 && result.Data is MacGroupedProcesses groups)
            result = result with { Data = groups with { Groups = groups.Groups.Take(limit).ToArray() }, Count = Math.Min(limit, groups.Groups.Count), Truncated = groups.Groups.Count > limit || result.Truncated };
        return result with { Publication = current,
            Data = new MacGroupedSnapshot(MacSystem.From(current.Frame.Full) with { Selection = Options }, (MacGroupedProcesses)result.Data!) };
    }

    public string ProcessGroupId(ProcessUsage process) => Convert.ToHexString(HMACSHA256.HashData(_segmentKey,
        Encoding.UTF8.GetBytes(ProcessIdentityPolicy.ExactPaths.ExecutableKey(process))));

    public MacResult ProjectProcessGroups(IReadOnlyList<MonitorSample> history, MonitorSample current,
        string sort, string filter, int limit, bool includeAll = false)
    {
        Validate(sort, filter, limit);
        var policy = ProcessIdentityPolicy.ExactPaths;
        var members = current.Processes.GroupBy(policy.ExecutableKey, policy.Comparer)
            .ToDictionary(group => group.Key, group => group.ToArray(), policy.Comparer);
        var ranked = HeadlessQueries.ListProcesses(history, ParseSort(sort), "", 0, policy, grouped: true);
        var groups = ranked.Processes.Where(group => members.ContainsKey(policy.ExecutableKey(group)))
            .Select(group =>
            {
                var key = policy.ExecutableKey(group); var active = members[key];
                var complete = active.All(process => process.WorkingSetBytes.HasValue);
                ulong? resident = complete ? active.Aggregate(0UL, (sum, process) => checked(sum + process.WorkingSetBytes!.Value)) : null;
                return (Group: new MacProcessGroup(Convert.ToHexString(HMACSHA256.HashData(_segmentKey, Encoding.UTF8.GetBytes(key))),
                    MacText.Safe(group.Name), active.Length,
                    active.OrderBy(process => process.ProcessId).ThenBy(process => process.CreationTicks).Take(200)
                        .Select(process => MacIdentity.From(process.Identity)).ToArray(), active.Length > 200,
                    group.ObservedCpuPercent, resident, complete, group.IoBytesPerSecond, group.ThreadCount), Members: active);
            })
            // A matching member selects the whole group; never reduce its totals to only matching members.
            .Where(row => row.Members.Any(process => MacText.Safe(process.Name).Contains(filter, StringComparison.OrdinalIgnoreCase) ||
                process.ProcessId.ToString(CultureInfo.InvariantCulture).Contains(filter, StringComparison.Ordinal)))
            .OrderByDescending(row => sort switch { "memory" => row.Group.ResidentBytes, "io" => row.Group.IoBytesPerSecond,
                "threads" => row.Group.Threads, _ => row.Group.CpuPercent })
            .ThenBy(row => row.Group.GroupId, StringComparer.Ordinal).Take(includeAll ? int.MaxValue : limit + 1).Select(row => row.Group).ToArray();
        return new(null, new MacGroupedProcesses("Exact case-sensitive executable paths; unreadable paths stay separate by lifetime. IDs are host-local and opaque. CPU/I/O are observed window sums; resident memory is a current sum and may double-count shared pages. Unknown resident members make the sum unavailable. I/O can be a partial observed sum. Groups have no actionable PID.",
            groups.Take(includeAll ? int.MaxValue : limit).ToArray()), Count: includeAll ? groups.Length : Math.Min(limit, groups.Length),
            Truncated: !includeAll && groups.Length > limit || groups.Take(includeAll ? int.MaxValue : limit).Any(group => group.MembersTruncated));
    }
}

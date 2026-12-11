using System.Diagnostics;
using System.Globalization;
using static MonCore.MacOS.DarwinObjects;

namespace MonCore.MacOS;

internal sealed record MacGpuClient(ulong RegistryId, int ProcessId, string Layout, IReadOnlyList<ulong> Nanoseconds);
internal sealed record MacProcessGpuObservation(long Timestamp, IReadOnlyList<MacGpuClient> Clients);

/// <summary>Optional driver-defined GPU time, across all reporting accelerators. No device share is inferred.</summary>
internal static class DarwinProcessGpuReader
{
    internal static IReadOnlyList<MacGpuClient> Read() => Services("IOAccelerator", accelerator =>
        Children(accelerator, ReadClient, 4096)).SelectMany(clients => clients)
        .OfType<MacGpuClient>().DistinctBy(client => client.RegistryId).ToArray();

    private static MacGpuClient? ReadClient(uint entry)
    {
        if (IORegistryEntryGetRegistryEntryID(entry, out var id) != 0) return null;
        var pid = CreatorPid(Property(entry, "IOUserClientCreator", Text));
        if (pid is null) return null;
        // Some Intel drivers expose a direct total; do not also count its AppUsage breakdown.
        var direct = Property(entry, "accumulatedGPUTime", Counter);
        if (direct is { } total) return new(id, pid.Value, "direct", [total]);
        var usage = Property(entry, "AppUsage");
        try
        {
            var entries = Array(usage);
            if (entries.Length == 0) return null;
            var counters = new List<ulong>(entries.Length);
            var labels = new List<string>(entries.Length);
            foreach (var item in entries)
            {
                if (Counter(Get(item, "accumulatedGPUTime")) is not { } counter) return null;
                counters.Add(counter); labels.Add(Text(Get(item, "API")));
            }
            return new(id, pid.Value, string.Join('\0', labels), counters);
        }
        finally { Release(usage); }
    }

    internal static int? CreatorPid(string creator)
    {
        if (!creator.StartsWith("pid ", StringComparison.Ordinal)) return null;
        var end = creator.IndexOf(',', 4);
        return end > 4 && int.TryParse(creator.AsSpan(4, end - 4), NumberStyles.None,
            CultureInfo.InvariantCulture, out var pid) && pid > 0 ? pid : null;
    }

    internal static double? Percent(MacProcessGpuObservation? previous, MacProcessGpuObservation? current)
    {
        if (previous is null || current is null) return null;
        var seconds = (current.Timestamp - previous.Timestamp) / (double)Stopwatch.Frequency;
        if (seconds is <= 0 or > 2.5) return null;
        var before = previous.Clients.ToDictionary(client => client.RegistryId);
        double delta = 0;
        var available = false;
        foreach (var client in current.Clients)
        {
            if (!before.TryGetValue(client.RegistryId, out var prior) || prior.ProcessId != client.ProcessId ||
                prior.Layout != client.Layout || prior.Nanoseconds.Count != client.Nanoseconds.Count ||
                client.Nanoseconds.Count == 0) continue;
            if (ClientDelta(prior, client) is not { } clientDelta) continue;
            available = true; delta += clientDelta;
        }
        // Concurrent work can exceed 100%; this is observed GPU time, not device utilization.
        return available ? delta / (seconds * 1_000_000_000d) * 100 : null;
    }
    private static double? ClientDelta(MacGpuClient prior, MacGpuClient client)
    {
        double delta = 0;
        for (var i = 0; i < client.Nanoseconds.Count; i++)
        {
            if (client.Nanoseconds[i] < prior.Nanoseconds[i]) return null;
            delta += client.Nanoseconds[i] - prior.Nanoseconds[i];
        }
        return delta;
    }
}

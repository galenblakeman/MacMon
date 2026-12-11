using MonCore.Monitoring;

namespace MacMon;

internal enum DiskIoRange { Selected, AroundSelection, Entire }
internal sealed record SampledProcessIo(ProcessUsage Process, double? Mean, double? Peak, double? EstimatedBytes,
    double Seconds, int Readings, int Missing);
internal sealed record SampledDeviceIo(string Role, string Name, double? Read, double? Write, int Readings);
internal sealed record DiskIoSnapshot(DateTimeOffset? Start, DateTimeOffset? End, int Observations, int Gaps,
    long Omitted, int TotalProcesses, IReadOnlyList<SampledProcessIo> Processes, IReadOnlyList<SampledDeviceIo> Devices);

/// <summary>Inspection of retained interval counters. Never claims per-operation or per-volume process attribution.</summary>
internal static class DiskIoInspection
{
    internal static DiskIoSnapshot Inspect(IReadOnlyList<MonitorSample> samples, int selectedIndex, DiskIoRange range)
    {
        if (samples.Count == 0) return new(null, null, 0, 0, 0, 0, [], []);
        var (observations, lower) = ObservationIndexes(samples, selectedIndex, range);
        var processes = new Dictionary<(ProcessLifetimeIdentity, string), List<(ProcessUsage Process, double Seconds, double? Rate)>>();
        var devices = new Dictionary<(string Role, string Name), List<(double? Read, double? Write)>>();
        foreach (var index in observations)
        {
            var sample = samples[index];
            if (sample.IsGap) continue;
            var seconds = ValidInterval(samples, index);
            if (double.IsFinite(lower)) seconds = Math.Max(0, Math.Min(seconds, ProcessRanking.Moment(sample) - lower));
            foreach (var process in sample.Processes.DistinctBy(process => (process.Identity, process.ImagePath)))
            {
                if (process.CreationTicks <= 0) continue;
                var key = (process.Identity, process.ImagePath);
                if (!processes.TryGetValue(key, out var values)) processes.Add(key, values = []);
                values.Add((process, seconds, Rate(process.IoBytesPerSecond)));
            }
            var resources = sample.Resources;
            AddDevice("Disk", resources.DiskName, resources.DiskReadBytesPerSecond, resources.DiskWriteBytesPerSecond);
            AddDevice("Disk 2", resources.SecondaryDiskName, resources.SecondaryDiskReadBytesPerSecond, resources.SecondaryDiskWriteBytesPerSecond);
        }
        var rows = processes.Values.Select(values =>
        {
            var known = values.Where(item => item.Rate is not null).ToArray();
            var measured = known.Where(item => item.Seconds > 0).ToArray();
            return new SampledProcessIo(values[^1].Process,
                known.Length > 0 ? known.Average(item => item.Rate!.Value) : null,
                known.Length > 0 ? known.Max(item => item.Rate!.Value) : null,
                measured.Length > 0 ? measured.Sum(item => item.Rate!.Value * item.Seconds) : null,
                measured.Sum(item => item.Seconds), known.Length, values.Count - known.Length);
        }).OrderByDescending(row => row.Mean.HasValue).ThenByDescending(row => row.Mean)
            .ThenByDescending(row => row.Peak).ThenBy(row => row.Process.ProcessId).ToArray();
        var deviceRows = devices.Select(pair => new SampledDeviceIo(pair.Key.Role, pair.Key.Name,
            Mean(pair.Value.Select(item => item.Read)), Mean(pair.Value.Select(item => item.Write)), pair.Value.Count(item => item.Read.HasValue || item.Write.HasValue))).ToArray();
        return new(observations.Min(index => samples[index].Timestamp), observations.Max(index => samples[index].Timestamp), observations.Length,
            observations.Count(index => samples[index].IsGap), observations.Sum(index => (long)samples[index].CompactedProcesses + samples[index].UnavailableProcesses),
            rows.Length, rows.Take(128).ToArray(), deviceRows);

        void AddDevice(string role, string name, double? read, double? write)
        {
            if (string.IsNullOrWhiteSpace(name) && read is null && write is null) return;
            var key = (role, name);
            if (!devices.TryGetValue(key, out var values)) devices.Add(key, values = []);
            values.Add((Rate(read), Rate(write)));
        }
    }
    private static double? Rate(double? value) => value is { } number && double.IsFinite(number) && number >= 0 ? number : null;
    private static double? Mean(IEnumerable<double?> values)
    {
        var known = values.Where(value => value.HasValue).Select(value => value!.Value).ToArray();
        return known.Length == 0 ? null : known.Average();
    }
    private static double ValidInterval(IReadOnlyList<MonitorSample> samples, int index)
    {
        var sample = samples[index];
        if (!double.IsFinite(sample.IntervalSeconds) || sample.IntervalSeconds is <= 0 or > 2.5) return 0;
        if (index > 0)
        {
            var previous = samples[index - 1];
            var elapsed = ProcessRanking.Moment(sample) - ProcessRanking.Moment(previous);
            if (previous.IsGap || elapsed is <= 0 or > 2.5) return 0;
        }
        return sample.IntervalSeconds;
    }
    private static (int[] Indexes, double Lower) ObservationIndexes(IReadOnlyList<MonitorSample> samples, int selectedIndex, DiskIoRange range)
    {
        selectedIndex = Math.Clamp(selectedIndex, 0, samples.Count - 1);
        var selected = ProcessRanking.Moment(samples[selectedIndex]);
        var first = range == DiskIoRange.Selected ? selectedIndex : 0;
        var last = range == DiskIoRange.Selected ? selectedIndex : samples.Count - 1;
        var lower = range == DiskIoRange.AroundSelection ? selected - 15 : double.NegativeInfinity;
        var upper = range == DiskIoRange.AroundSelection ? selected + 15 : double.PositiveInfinity;
        var observations = Enumerable.Range(first, last - first + 1).Where(index =>
            ProcessRanking.Moment(samples[index]) >= lower && ProcessRanking.Moment(samples[index]) <= upper).ToArray();
        return (observations, lower);
    }
}

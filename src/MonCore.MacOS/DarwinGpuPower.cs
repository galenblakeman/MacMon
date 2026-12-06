using System.Diagnostics;
using System.Runtime.InteropServices;
using static MonCore.MacOS.DarwinObjects;

namespace MonCore.MacOS;

public sealed record MacGpuPowerSnapshot(long SampleTimestamp, string AdapterId, double? Watts);
internal sealed record MacGpuEnergySnapshot(string AdapterId, Guid Generation, long Counter, double JoulesPerUnit, long Timestamp);

/// <summary>Optional single-Apple-GPU IOReport energy estimate; never substitutes an energy subdomain.</summary>
internal sealed partial class DarwinGpuPower : IDisposable
{
    private const string IOReport = "/usr/lib/libIOReport.dylib";
    private IntPtr _subscription, _channels;
    private Guid _generation;
    private bool _disabled;

    internal MacGpuEnergySnapshot? Read(MacGpuSnapshot gpu)
    {
        if (_disabled || !gpu.CanEstimatePower || gpu.Id.Length == 0) return null;
        IntPtr sample = IntPtr.Zero;
        try
        {
            if (_subscription == IntPtr.Zero)
            {
                var group = Key("Energy Model");
                IntPtr requested = IntPtr.Zero;
                try
                {
                    requested = IOReportCopyChannelsInGroup(group, IntPtr.Zero, 0, 0, 0);
                    if (requested != IntPtr.Zero)
                        _subscription = IOReportCreateSubscription(IntPtr.Zero, requested, out _channels, 0, IntPtr.Zero);
                }
                finally { Release(requested); Release(group); }
                if (_subscription == IntPtr.Zero || _channels == IntPtr.Zero) { Dispose(); return null; }
                _generation = Guid.NewGuid();
            }
            sample = IOReportCreateSamples(_subscription, _channels, IntPtr.Zero);
            if (sample == IntPtr.Zero) { _generation = Guid.NewGuid(); return null; }
            var candidates = Array(Get(sample, "IOReportChannels"))
                .Where(channel => Text(IOReportChannelGetChannelName(channel)) == "GPU Energy").ToArray();
            if (candidates.Length != 1) { _generation = Guid.NewGuid(); return null; }
            var channel = candidates[0];
            var factor = UnitScale(Text(IOReportChannelGetUnitLabel(channel)));
            var counter = IOReportSimpleGetIntegerValue(channel, 0);
            if (factor is null || counter < 0) { _generation = Guid.NewGuid(); return null; }
            return new(gpu.Id, _generation, counter, factor.Value, Stopwatch.GetTimestamp());
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        { Dispose(); return null; }
        finally { Release(sample); }
    }

    internal static double? UnitScale(string unit) => unit switch
    { "nJ" => 1e-9, "uJ" => 1e-6, "mJ" => 1e-3, "J" => 1, _ => null };

    internal static double? Calculate(MacGpuEnergySnapshot? before, MacGpuEnergySnapshot? current, string adapterId, bool intervalValid)
    {
        if (!intervalValid || before is null || current is null || !SameEnergySource(before, current, adapterId) ||
            !ValidEnergyCounters(before, current)) return null;
        var seconds = (current.Timestamp - before.Timestamp) / (double)Stopwatch.Frequency;
        if (seconds is <= 0 or > 2.5) return null;
        var watts = (current.Counter - before.Counter) * current.JoulesPerUnit / seconds;
        return double.IsFinite(watts) && watts is >= 0 and <= 10000 ? watts : null;
    }

    public void Dispose()
    {
        Release(_channels); Release(_subscription);
        _channels = _subscription = IntPtr.Zero; _disabled = true;
    }
    [LibraryImport(IOReport)] private static partial IntPtr IOReportCopyChannelsInGroup(IntPtr group, IntPtr subgroup, ulong a, ulong b, ulong c);
    [LibraryImport(IOReport)] private static partial IntPtr IOReportCreateSubscription(IntPtr allocator, IntPtr channels, out IntPtr subscribed, ulong options, IntPtr unknown);
    [LibraryImport(IOReport)] private static partial IntPtr IOReportCreateSamples(IntPtr subscription, IntPtr channels, IntPtr unknown);
    [LibraryImport(IOReport)] private static partial IntPtr IOReportChannelGetChannelName(IntPtr channel);
    [LibraryImport(IOReport)] private static partial IntPtr IOReportChannelGetUnitLabel(IntPtr channel);
    [LibraryImport(IOReport)] private static partial long IOReportSimpleGetIntegerValue(IntPtr channel, int index);

    private static bool SameEnergySource(MacGpuEnergySnapshot before, MacGpuEnergySnapshot current, string adapterId) =>
        adapterId.Length > 0 && current.AdapterId == adapterId && before.AdapterId == current.AdapterId &&
        before.Generation == current.Generation && before.JoulesPerUnit == current.JoulesPerUnit &&
        current.JoulesPerUnit is 1e-9 or 1e-6 or 1e-3 or 1;
    private static bool ValidEnergyCounters(MacGpuEnergySnapshot before, MacGpuEnergySnapshot current) =>
        before.Counter >= 0 && current.Counter >= before.Counter && current.Timestamp > before.Timestamp;
}

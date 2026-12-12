using MacMon.Runtime;
using MonCore.Monitoring;

namespace MacMon.Cli;

public static partial class InteractiveWatch
{
    internal sealed partial class WatchView
    {
        private int _nativeDetailGeneration;
        private Task<(int Generation, string[] Lines)>? _nativeDetails;
        private bool PollNativeDetails()
        {
            var changed = false;
            if (_nativeDetails is { IsCompleted: true })
            {
                var result = _nativeDetails.GetAwaiter().GetResult(); _nativeDetails = null;
                if (state.Details && state.DetailGeneration == result.Generation) { state.AppendNativeDetails(result.Lines); changed = true; }
            }
            if (!state.Details || state.DetailProcess is not { } process || _nativeDetails is not null || _nativeDetailGeneration == state.DetailGeneration) return changed;
            _nativeDetailGeneration = state.DetailGeneration;
            if (state.HistoricalSequence is not null) { state.AppendNativeDetails(["Historical observation: current native details are not projected onto this sample."]); return true; }
            var generation = state.DetailGeneration;
            _nativeDetails = Task.Run(() => ReadNativeDetails(process, generation));
            return changed;
        }
        private static (int Generation, string[] Lines) ReadNativeDetails(ProcessUsage process, int generation)
        {
            try
            {
                var read = OperatingSystem.IsMacOS() ? new MonCore.MacOS.MacProcessInspector().Read(process) : null;
                return (generation, NativeDetailLines(read));
            }
            catch { return (generation, new[] { "Current native details unavailable." }); }
        }

        internal static string[] NativeDetailLines(MonCore.MacOS.MacProcessInspection? read)
        {
            return read is null ? new[] { "Current native details unavailable; lifetime/path verification did not match or access was denied." } :
                new[] { $"Current native acquisition: {read.ObservedAt:O}", $"Physical footprint: {TerminalAppearance.Bytes(read.PhysicalFootprintBytes)}", $"Open files: {read.OpenFileCount?.ToString() ?? "—"}", $"Unix nice: {read.Nice?.ToString() ?? "—"}" };
        }

    }

    internal static string ProcessDetails(ProcessUsage? process, DateTimeOffset observed, bool paths)
    {
        if (process is null) return "Current native metadata unavailable; no PID-only lookup was used.";
        return $"Observed: {observed:O}\nName: {MacText.Safe(process.Name)}\nApplication: {MacText.Safe(process.AppName)}\n" +
            $"Started: {process.StartedAtUtc?.ToString("O") ?? "—"}\nIdentity: {process.LifetimeDomain}:{process.ProcessId}:{process.CreationTicks}\n" +
            $"Executable: {(paths ? MacText.Safe(process.ImagePath) : CliText.Get("omitted; use --include-paths"))}\n" +
            $"Parent PID: {process.ParentProcessId}\nProduct: {MacText.Safe(process.ProductName)}\nVersion: {MacText.Safe(process.FileVersion)}\n" +
            CliText.Get("CPU uses machine capacity; memory is resident bytes.") + "\n" + CliText.Get("Disk is estimated I/O activity; GPU is device-wide.");
    }
}

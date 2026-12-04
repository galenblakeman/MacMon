using System.Globalization;
using MonCore.Monitoring;
using MonCore.MacOS;

namespace MacMon;

public static class ProcessDetails
{
    public static string State(PinnedProcessState state) => UiText.Get(state.ToString());
    public static string Text(PinnedProcess selected, MonitorSample sample, bool grouped, bool historical, ApplicationMetadata? metadata = null, MacApplicationSnapshot? application = null, bool applicationChecked = false, MacProcessInspection? resources = null)
    {
        var p = selected.Usage;
        var lines = new List<string> { p.Name,
            UiText.Interpolate($"Observed: {sample.Timestamp.ToLocalTime():yyyy-MM-dd HH:mm:ss zzz}"),
            UiText.Format("View: {0} · {1}", UiText.Get(historical ? "Historical retained observations" : "Live"), State(selected.State)),
            UiText.Format("{0}: {1}", UiText.Get(grouped ? "Representative PID" : "PID"), p.ProcessId),
            UiText.Format("Started: {0}", p.StartedAtUtc?.ToLocalTime().ToString("O", CultureInfo.InvariantCulture) ?? UiText.Get("Unavailable")),
            UiText.Interpolate($"Lifetime: {p.LifetimeDomain} · {p.CreationTicks}"),
            UiText.Format("CPU: {0}% of machine capacity (five-second average)", Number(p.ObservedCpuPercent)),
            UiText.Format("{0}: {1} bytes", UiText.Get(grouped ? "Resident sum" : "Resident"), p.WorkingSetBytes?.ToString(CultureInfo.CurrentCulture) ?? "—"),
            UiText.Format("Disk I/O: {0} (five-second average; excludes network)", TableUnits.IoRate(p.IoBytesPerSecond)),
            UiText.Format("Threads: {0}", p.ThreadCount?.ToString(CultureInfo.CurrentCulture) ?? "—") };
        if (grouped) { lines.Add(UiText.Format("Observed members: {0}", string.Join(", ", p.MemberIds))); lines.Add(UiText.Get("Resident sums may count shared pages repeatedly.")); }
        lines.Add(UiText.Format("Executable: {0}", p.ImagePath.Length == 0 ? UiText.Get("Unavailable") : p.ImagePath));
        if (applicationChecked || resources is not null)
        {
            if (resources?.Identity != p.Identity) resources = null;
            lines.Add(UiText.Get(grouped ? "Current native resources for representative PID (not group totals):" : "Current native process resources (may differ from the selected observation):"));
            lines.Add(UiText.Format("Physical footprint: {0}", ResourceDetails.Bytes(resources?.PhysicalFootprintBytes)));
            lines.Add(UiText.Format("Open files: {0}", resources?.OpenFileCount?.ToString(CultureInfo.CurrentCulture) ?? "—"));
            lines.Add(UiText.Format("Unix nice value: {0}", resources?.Nice?.ToString(CultureInfo.CurrentCulture) ?? "—"));
            lines.Add(UiText.Get("Physical footprint is macOS memory accounting, not Windows private committed bytes. Open files exclude Mach ports and other kernel objects. Nice is not a Windows priority class or thread QoS."));
            if (resources is not null) lines.Add(UiText.Format("Native resources observed: {0}", resources.ObservedAt.ToLocalTime().ToString("O", CultureInfo.InvariantCulture)));
        }
        if (applicationChecked)
        {
            if (application?.Identity != p.Identity) application = null;
            lines.Add(UiText.Format(grouped ? "Current macOS role for representative PID: {0}" : "Current macOS application role: {0}", ApplicationClassification.Description(application)));
            lines.Add(UiText.Get("Activation policy describes current application registration, not visible windows. App only filters still match bundle executables, including helpers."));
            if (application is not null) lines.Add(UiText.Format("Application role observed: {0}", application.ObservedAt.ToLocalTime().ToString("O", CultureInfo.InvariantCulture)));
        }
        if (metadata is not null)
        {
            lines.Add(UiText.Get("Current bundle metadata (read from disk; may differ from the selected observation):"));
            lines.Add(UiText.Format("Application version: {0}", metadata.Version ?? UiText.Get("Unavailable")));
            lines.Add(UiText.Format("Application build: {0}", metadata.Build ?? UiText.Get("Unavailable")));
            if (metadata.ReadAt is { } readAt) lines.Add(UiText.Format("Metadata read: {0}", readAt.ToLocalTime().ToString("O", CultureInfo.InvariantCulture)));
        }
        lines.Add(UiText.Get("— means unavailable."));
        return string.Join("\n", lines);
    }
    private static string Number(double? value) => value?.ToString("F1", CultureInfo.CurrentCulture) ?? "—";
}

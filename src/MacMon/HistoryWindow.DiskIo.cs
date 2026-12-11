using Avalonia.Controls;
using MonCore.Monitoring;

namespace MacMon;

public sealed record HistoryProcessIoRow(string Name, int Pid, string Path, string Mean, string Peak, string Estimated, string Observed);
public sealed record HistoryDeviceIoRow(string Device, string Read, string Write, string Observed);
public sealed record HistoryTraceIoRow(string Name, int Pid, string Read, string Write, string Operations);

public sealed partial class HistoryWindow
{
    private bool _updatingDiskIo;
    private IncidentDiskTrace? _shownTrace;
    private IncidentWorkspace? _ioWorkspace;
    private int _ioIndex = -2, _ioRange = -1;
    private bool _ioRecorded;
    private string? _ioLanguage;
    private string _diskIoReport = "";
    private void InitializeDiskIo()
    {
        DiskIoRangeChoice.ItemsSource = new[] { UiText.Get("Selected observation"), UiText.Get("±15 seconds"), UiText.Get("Entire recording") };
        DiskIoRangeChoice.SelectedIndex = 1;
        DiskIoRangeChoice.SelectionChanged += (_, _) => RefreshDiskIo();
        DetailViews.SelectionChanged += (_, e) => { if (e.Source == DetailViews) RefreshDiskIo(); };
        DiskIoSourceChoice.SelectionChanged += (_, _) => { if (!_updatingDiskIo) RefreshDiskIo(); };
        RefreshDiskIo();
    }
    private void RefreshDiskIo(bool force = false)
    {
        if (_updatingDiskIo || DiskIoRangeChoice is null || !force && DetailViews.SelectedItem != DiskIoTab) return;
        _updatingDiskIo = true;
        try
        {
            var trace = _workspace.Recording.DiskTrace;
            var recorded = trace is not null && (DiskIoSourceChoice.SelectedIndex == 1 || !ReferenceEquals(trace, _shownTrace));
            var range = (DiskIoRange)Math.Clamp(DiskIoRangeChoice.SelectedIndex, 0, 2);
            var index = recorded || range == DiskIoRange.Entire ? -1 : _workspace.Index;
            if (DiskIoUnchanged(trace, index, range, recorded)) return;
            _shownTrace = trace; _ioWorkspace = _workspace; _ioIndex = index; _ioRange = (int)range; _ioRecorded = recorded; _ioLanguage = UiText.Language;
            DiskIoSourceChoice.ItemsSource = trace is null ? new[] { UiText.Get("Sampled I/O") } : new[] { UiText.Get("Sampled I/O"), UiText.Get("Recorded trace") };
            DiskIoSourceChoice.SelectedIndex = recorded ? 1 : 0;
            DiskIoSourceChoice.IsVisible = trace is not null;
            DiskIoRangeChoice.IsVisible = !recorded;
            SampledIoDetails.IsVisible = !recorded; RecordedIoDetails.IsVisible = recorded;
            if (recorded) { PresentRecordedTrace(trace!); return; }
            PresentSampledIo(range);
        }
        finally { _updatingDiskIo = false; }
    }
    private bool DiskIoUnchanged(IncidentDiskTrace? trace, int index, DiskIoRange range, bool recorded) =>
        ReferenceEquals(_ioWorkspace, _workspace) && ReferenceEquals(_shownTrace, trace) && _ioIndex == index &&
        _ioRange == (int)range && _ioRecorded == recorded && _ioLanguage == UiText.Language;

    private void PresentRecordedTrace(IncidentDiskTrace trace)
    {
        if (trace.Status is not (IncidentDiskTraceStatus.Recorded or IncidentDiskTraceStatus.Shortened))
        {
            DiskIoSummary.Text = UiText.Get(trace.Status switch { IncidentDiskTraceStatus.RequiresAdministrator => "The trace required administrator access on its source system.",
                IncidentDiskTraceStatus.VolumeUnavailable => "The trace volume was unavailable.", IncidentDiskTraceStatus.Busy => "The trace collector was busy.", _ => "Disk trace details were unavailable." });
            DiskIoCoverage.Text = UiText.Get("No per-operation trace measurements were recorded.");
            RecordedIoList.ItemsSource = Array.Empty<HistoryTraceIoRow>();
            _diskIoReport = DiskIoSummary.Text + "\n" + DiskIoCoverage.Text;
            return;
        }
        DiskIoSummary.Text = UiText.Format("Recorded trace · {0} · {1:G} – {2:T} · {3} attributed / {4} observed operations", trace.Volume,
            trace.StartUtc?.ToLocalTime(), trace.EndUtc?.ToLocalTime(), trace.Processes.Sum(row => row.Operations), trace.ObservedOperations);
        DiskIoCoverage.Text = UiText.Format("{0} attributed / {1} observed bytes · {2} boundary operations · {3} lost events",
            TableUnits.IoTotal(trace.Processes.Sum(row => (double)row.ReadBytes + row.WriteBytes)), TableUnits.IoTotal(trace.ObservedBytes), trace.BoundaryOperations, trace.EventsLost);
        if (trace.Status == IncidentDiskTraceStatus.Shortened || trace.LimitsReached || trace.EventsLost > 0)
            DiskIoCoverage.Text += "\n" + UiText.Get("Partial trace coverage.");
        var rows = trace.Processes.Select(row => new HistoryTraceIoRow(row.Name, row.ProcessId, TableUnits.IoTotal(row.ReadBytes),
            TableUnits.IoTotal(row.WriteBytes), row.Operations.ToString())).ToArray();
        RecordedIoList.ItemsSource = rows;
        _diskIoReport = string.Join('\n', DiskIoSummary.Text, DiskIoCoverage.Text,
            string.Join('\n', rows.Select(row => $"{row.Name}\t{row.Pid}\t{row.Read}\t{row.Write}\t{row.Operations}")));
    }
    private void PresentSampledIo(DiskIoRange range)
    {
        var snapshot = DiskIoInspection.Inspect(_workspace.Samples, _workspace.Index, range);
        DiskIoSummary.Text = snapshot.Start is { } start && snapshot.End is { } end
            ? UiText.Format("{0:G} – {1:T} · {2} observations · {3} gaps · {4} omitted/unavailable process rows", start.ToLocalTime(), end.ToLocalTime(), snapshot.Observations, snapshot.Gaps, snapshot.Omitted)
            : UiText.Get("No retained observations");
        DiskIoCoverage.Text = UiText.Get("Sampled process I/O spans all devices. Device readings are independent; per-operation counts, file paths and per-disk process attribution were not recorded.");
        var rows = snapshot.Processes.Select(row => new HistoryProcessIoRow(row.Process.Name, row.Process.ProcessId, row.Process.ImagePath,
            TableUnits.IoRate(row.Mean), TableUnits.IoRate(row.Peak), TableUnits.IoTotal(row.EstimatedBytes),
            UiText.Format("{0:F1}s · {1} readings", row.Seconds, row.Readings))).ToArray();
        ProcessIoList.ItemsSource = rows;
        var devices = snapshot.Devices.Select(row => new HistoryDeviceIoRow(UiText.Get(row.Role) + " · " +
            (string.IsNullOrEmpty(row.Name) ? UiText.Get("Unavailable") : UiText.Get(row.Name)), TableUnits.IoRate(row.Read), TableUnits.IoRate(row.Write), row.Readings.ToString())).ToArray();
        DeviceIoSummary.Text = string.Join('\n', devices.Select(row => row.Device + " · " + UiText.Get("Read rate") + " " + row.Read + " · " + UiText.Get("Write rate") + " " + row.Write));
        DiskIoProcessCoverage.Text = UiText.Format("{0} of {1} process lifetimes shown · {2} missing I/O readings in shown rows. Estimated bytes use valid measured intervals only; gaps and missing readings are excluded.", rows.Length, snapshot.TotalProcesses, snapshot.Processes.Sum(row => (long)row.Missing));
        DiskIoEmpty.IsVisible = rows.Length == 0;
        _diskIoReport = string.Join('\n', DiskIoSummary.Text, DiskIoCoverage.Text, DiskIoProcessCoverage.Text,
            string.Join('\n', devices.Select(row => $"{row.Device}\t{row.Read}\t{row.Write}\t{row.Observed}")),
            string.Join('\n', rows.Select(row => $"{row.Name}\t{row.Pid}\t{row.Mean}\t{row.Peak}\t{row.Estimated}\t{row.Observed}\n{row.Path}")));
    }
}

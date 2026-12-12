using Avalonia.Controls;
using MonCore.Monitoring;

namespace MacMon;

/// <summary>An interactive flyout; copy/report actions carry the displayed snapshot, not the current selection.</summary>
public sealed partial class CaptureCard : UserControl
{
    private readonly Flyout _flyout;
    private string? _text;
    private MacCaptureRecord? _report;
    public event Action<string>? CopyRequested;
    public event Action? LiveRequested;
    public event Action<MacCaptureRecord>? ReportRequested;
    public bool IsOpen => _flyout.IsOpen;
    public CaptureCard()
    {
        InitializeComponent();
        _flyout = new Flyout { Content = this, Placement = PlacementMode.BottomEdgeAlignedLeft, ShowMode = FlyoutShowMode.Transient };
        _flyout.FlyoutPresenterClasses.Add("captureCard");
        CopyReading.Click += (_, _) => { if (_text is { } text) CopyRequested?.Invoke(text); };
        ResumeLive.Click += (_, _) => { Hide(); LiveRequested?.Invoke(); };
        ViewReport.Click += (_, _) => { if (_report is { } report) ReportRequested?.Invoke(report); };
    }
    public void Update(MonitorSample? sample, string? text, MacCaptureRecord? report, bool fahrenheit = false)
    {
        _text = sample is null ? null : text;
        _report = report is { State: "Saved" } && File.Exists(report.ReportPath) ? report : null;
        CaptureTitle.Text = sample is null ? UiText.Get("Captured") : $"{UiText.Get("Captured")} · {sample.Timestamp:yyyy-MM-dd HH:mm:ss zzz}";
        CaptureReading.Text = sample is null ? UiText.Get("Selected capture has expired.") :
            UiText.Get("←/→ samples · Home oldest · End/Esc Live · ⌥←/→ Auto");
        ToolTip.SetTip(this, sample is null ? null : ResourceCharts.Describe(sample));
        SnapshotReadings.IsVisible = sample is not null;
        if (sample is not null)
        {
            UpdateSecondaryReadings(sample, fahrenheit);
            SnapshotCpu.Text = ResourceCharts.Reading(sample, 0);
            SnapshotMemory.Text = ResourceCharts.Reading(sample, 1);
            SnapshotGpu.Text = ResourceCharts.Reading(sample, 4);
            SnapshotDisk.Text = ResourceCharts.Reading(sample, 3);
            SnapshotDisk2.Text = ResourceCharts.Reading(sample, 5);
            SnapshotDiskName.Text = DiskName("Disk", sample.Resources.DiskName);
            SnapshotDisk2Name.Text = DiskName("Disk 2", sample.Resources.SecondaryDiskName);
            ToolTip.SetTip(SnapshotDiskName, SnapshotDiskName.Text);
            ToolTip.SetTip(SnapshotDisk2Name, SnapshotDisk2Name.Text);
            SnapshotSecondaryDisk.IsVisible = !string.IsNullOrEmpty(sample.Resources.SecondaryDiskName);
            SnapshotNetwork.Text = $"↓ {ResourceCharts.Reading(sample, 2)}";
        }
        CopyReading.IsEnabled = _text is not null;
        CaptureReportLabel.Text = _report?.Label;
        ToolTip.SetTip(CaptureReportLabel, _report?.Label);
        ReportBanner.IsVisible = ViewReport.IsVisible = _report is not null;
    }
    private void UpdateSecondaryReadings(MonitorSample sample, bool fahrenheit)
    {
        var r = sample.Resources;
        SnapshotCpuSecondary.Text = SensorPresentation.CpuSubtitle(sample, true, fahrenheit);
        SnapshotMemorySecondary.Text = $"{TableUnits.Memory(r.UsedMemoryBytes)} / {TableUnits.Memory(r.TotalMemoryBytes)}";
        SnapshotGpuSecondary.Text = $"{SensorPresentation.Temperature(SensorPresentation.Value(sample, 4), fahrenheit)}\n{UiText.Get("Shared")}: {TableUnits.Memory(r.GpuSharedMemoryUsedBytes)}";
        var networkName = string.IsNullOrWhiteSpace(r.NetworkName) ? "—" : r.NetworkName;
        SnapshotNetworkSecondary.Text = $"↑ {ResourceGaugeHistory.NetworkRate(sample.IsGap ? null : r.SendBytesPerSecond)}\n{networkName}";
        SnapshotDiskSecondary.Text = DiskSupplement(sample, false, fahrenheit);
        SnapshotDisk2Secondary.Text = DiskSupplement(sample, true, fahrenheit);
        foreach (var block in new[] { SnapshotCpuSecondary, SnapshotMemorySecondary, SnapshotGpuSecondary,
                     SnapshotNetworkSecondary, SnapshotDiskSecondary, SnapshotDisk2Secondary })
            Avalonia.Automation.AutomationProperties.SetName(block, block.Text);
    }

    private static string DiskSupplement(MonitorSample sample, bool second, bool fahrenheit)
    {
        var r = sample.Resources;
        var legacy = ResourceCharts.LegacyDisk(r);
        var unavailable = sample.IsGap || second && legacy;
        var secondaryCounters = second || legacy;
        var read = unavailable ? null : secondaryCounters ? r.SecondaryDiskReadBytesPerSecond : r.DiskReadBytesPerSecond;
        var write = unavailable ? null : secondaryCounters ? r.SecondaryDiskWriteBytesPerSecond : r.DiskWriteBytesPerSecond;
        var latency = unavailable ? null : second ? r.SecondaryDiskResponseSeconds : r.DiskResponseSeconds;
        var temperature = legacy ? null : SensorPresentation.Value(sample, second ? 5 : 3);
        return $"{UiText.Get("Read")}: {TableUnits.IoRate(read)}\n{UiText.Get("Write")}: {TableUnits.IoRate(write)}\n{SensorPresentation.DiskLatencyText(latency)} · {SensorPresentation.Temperature(temperature, fahrenheit)}";
    }

    private static string DiskName(string label, string name) => string.IsNullOrEmpty(name) ? UiText.Get(label) : $"{UiText.Get(label)} · {name}";

    public void ShowAt(Control target)
    {
        if (target.IsEffectivelyVisible && TopLevel.GetTopLevel(target) is not null && !IsOpen) _flyout.ShowAt(target);
    }
    public void Hide() => _flyout.Hide();
    public void FocusActions() => (CopyReading.IsEnabled ? CopyReading : ResumeLive).Focus();
}

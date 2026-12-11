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
    public void Update(MonitorSample? sample, string? text, MacCaptureRecord? report)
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
            SnapshotCpu.Text = ResourceCharts.Reading(sample, 0);
            SnapshotMemory.Text = ResourceCharts.Reading(sample, 1);
            SnapshotGpu.Text = ResourceCharts.Reading(sample, 4);
            SnapshotDisk.Text = ResourceCharts.Reading(sample, 3);
            SnapshotDisk2.Text = ResourceCharts.Reading(sample, 5);
            SnapshotDiskName.Text = DiskName("Disk", sample.Resources.DiskName);
            SnapshotDisk2Name.Text = DiskName("Disk 2", sample.Resources.SecondaryDiskName);
            SnapshotSecondaryDisk.IsVisible = !string.IsNullOrEmpty(sample.Resources.SecondaryDiskName);
            SnapshotNetwork.Text = $"↓ {ResourceCharts.Reading(sample, 2)}\n↑ {ResourceGaugeHistory.NetworkRate(sample.IsGap ? null : sample.Resources.SendBytesPerSecond)}";
        }
        CopyReading.IsEnabled = _text is not null;
        ViewReport.IsVisible = _report is not null;
    }
    private static string DiskName(string label, string name) => string.IsNullOrEmpty(name) ? UiText.Get(label) : $"{UiText.Get(label)} · {name}";

    public void ShowAt(Control target)
    {
        if (target.IsEffectivelyVisible && TopLevel.GetTopLevel(target) is not null && !IsOpen) _flyout.ShowAt(target);
    }
    public void Hide() => _flyout.Hide();
    public void FocusActions() => (CopyReading.IsEnabled ? CopyReading : ResumeLive).Focus();
}

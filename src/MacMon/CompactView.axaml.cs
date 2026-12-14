using Avalonia.Controls;

namespace MacMon;

public sealed partial class CompactView : UserControl
{
    public event Action? InfoRequested;
    public event Action? PerformanceTestsRequested;
    public event Action? ExportRequested;
    public event Action? FullViewRequested;
    public event Action? SettingsRequested;
    public event Action<bool>? TopmostChanged;
    public GaugeDetailsStrip DetailsStrip => CompactGaugeDetails;
    public ResourceGauge[] Gauges { get; }
    public bool AlwaysOnTop { get => CompactOnTop.IsChecked == true; set => CompactOnTop.IsChecked = value; }
    public string Status { get => LiveStatus.Text ?? ""; set { LiveStatus.Text = value; ToolTip.SetTip(LiveStatus, value); } }
    public CompactView()
    {
        InitializeComponent();
        Gauges = [Cpu, Memory, Network, Storage, Gpu, SecondDisk];
        CompactPerformanceTests.Click += (_, _) => { CompactMore.Flyout?.Hide(); PerformanceTestsRequested?.Invoke(); };
        CompactInfo.Click += (_, _) => { CompactMore.Flyout?.Hide(); InfoRequested?.Invoke(); };
        CompactExport.Click += (_, _) => { CompactMore.Flyout?.Hide(); ExportRequested?.Invoke(); };
        ExpandView.Click += (_, _) => FullViewRequested?.Invoke();
        CompactSettings.Click += (_, _) => { CompactMore.Flyout?.Hide(); SettingsRequested?.Invoke(); };
        CompactOnTop.IsCheckedChanged += (_, _) => TopmostChanged?.Invoke(AlwaysOnTop);
    }
    public void SetSecondDiskVisible(bool visible) { SecondDiskCard.IsVisible = visible; ResourceCards.Columns = visible ? 6 : 5; }
    public void SetTitleInset(double inset) => CompactTitleActions.Margin = new Avalonia.Thickness(inset, 0, 0, 0);
    public void FocusFullView() => ExpandView.Focus();
}

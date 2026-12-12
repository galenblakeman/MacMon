using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input.Platform;

namespace MacMon;

public sealed partial class MainWindow
{
    private readonly CaptureCard _captureCard = new();
    private MonCore.Monitoring.SampleKey? _cardSampleKey;
    private string? _cardText;
    private string? _cardLanguage;
    private bool _restoringCharts;
    private int _historyRange = 2;
    private CheckBox CpuVisible => CpuGauge.SeriesToggle;
    private CheckBox MemoryVisible => MemoryGauge.SeriesToggle;
    private CheckBox NetworkVisible => NetworkGauge.SeriesToggle;
    private CheckBox StorageVisible => StorageGauge.SeriesToggle;
    private CheckBox[] MetricSwitches => [CpuVisible, MemoryVisible, NetworkVisible, StorageVisible, GpuGauge.SeriesToggle, SecondDiskGauge.SeriesToggle];
    private RadioButton[] RangeChips => [Range2, Range10, Range30, Range60];
    private sealed record ChartChoice(string Label, ResourceChartMode Mode, int Focus = 0)
    { public override string ToString() => UiText.Get(Label); }
    private static readonly ChartChoice[] ChartChoices = [new("Overlay", ResourceChartMode.Overlay),
        new("Small multiples", ResourceChartMode.SmallMultiples), new("Heatmap", ResourceChartMode.Heatmap),
        new("Logical processors", ResourceChartMode.LogicalProcessors),
        new("Temperatures", ResourceChartMode.Temperatures),
        new("Focus · CPU", ResourceChartMode.Focus), new("Focus · Memory", ResourceChartMode.Focus, 1),
        new("Focus · Disk", ResourceChartMode.Focus, 3), new("Focus · Disk 2", ResourceChartMode.Focus, 5),
        new("Focus · Network", ResourceChartMode.Focus, 2), new("Focus · GPU", ResourceChartMode.Focus, 4)];
    private ChartChoice[] AvailableChartChoices => ChartChoices.Where(c => (c.Focus != 5 || SecondDiskCard.IsVisible) && (c.Mode != ResourceChartMode.Temperatures || _preferences.HardwareSensorsEnabled)).ToArray();
    private void UpdateDiskLayout()
    {
        var enabled = _source.SecondaryDiskId is not null;
        var selected = ChartModeBox.SelectedItem;
        SecondDiskCard.IsVisible = enabled; ResourceCards.Columns = enabled ? 6 : 5;
        if (ChartLegend.Children.OfType<Control>().FirstOrDefault(control => control.Tag is int index && index == 5) is { } secondLegend) secondLegend.IsVisible = enabled;
        CompactPanel.SetSecondDiskVisible(enabled);
        _restoringCharts = true;
        try
        {
            ChartModeBox.ItemsSource = AvailableChartChoices;
            ChartModeBox.SelectedItem = AvailableChartChoices.Contains(selected) ? selected : AvailableChartChoices[0];
        }
        finally { _restoringCharts = false; }
        ApplyChartChoices(false);
    }
    private void InitializeCharts()
    {
        ToggleChartControls.Flyout!.Opened += (_, _) => HideResourceDetails();
        ChartModeBox.ItemTemplate = new FuncDataTemplate<ChartChoice>((choice, _) => choice is null ? null : UiText.Label(choice.Label));
        ChartModeBox.ContainerPrepared += (_, args) => args.Container.Classes.Set("logicalEnd",
            ChartModeBox.Items[args.Index] is ChartChoice { Mode: ResourceChartMode.LogicalProcessors });
        _captureCard.CopyRequested += async text =>
        {
            if (Clipboard is { } clipboard) { await clipboard.SetTextAsync(text); _operationStatus = UiText.Get("Capture copied."); Update(); }
        };
        _captureCard.LiveRequested += ReturnToLive;
        _captureCard.ReportRequested += OpenReport;
        _captureCard.KeyDown += (_, args) => Chart.Navigate(args);
        Chart.KeyDown += (_, args) =>
        {
            if (!args.Handled && args.Key == Avalonia.Input.Key.Tab && _captureCard.IsOpen)
            { _captureCard.FocusActions(); args.Handled = true; }
        };
        Chart.DetachedFromVisualTree += (_, _) => _captureCard.Hide();
        Chart.LiveRequested += ReturnToLive;
        ChartModeBox.ItemsSource = AvailableChartChoices;
        foreach (var index in new[] { 0, 1, 3, 5, 2, 4 })
        {
            var toggle = MetricSwitches[index];
            toggle.VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center;
            var label = new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 3, Margin = new(8, 2), Tag = index };
            var text = UiText.Label(ResourceCharts.Names[index]);
            text.VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center;
            label.Children.Add(toggle); label.Children.Add(text);
            ChartLegend.Children.Add(label);
        }
        ToggleChartPanel.Click += (_, _) => SetPanelCollapsed(true, !_preferences.ChartPanelCollapsed);
        ToggleActivityPanel.Click += (_, _) => SetPanelCollapsed(false, !_preferences.ActivityPanelCollapsed);
        DataTabs.SelectionChanged += (_, args) =>
        {
            if (args.Source == DataTabs && IsVisible && _preferences.ActivityPanelCollapsed) SetPanelCollapsed(false, false);
        };
        DataTabs.AddHandler(Avalonia.Input.InputElement.PointerPressedEvent, (_, args) =>
        {
            if (_preferences.ActivityPanelCollapsed && args.GetPosition(DataTabs).Y <= 34) SetPanelCollapsed(false, false);
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        ChartModeBox.SelectionChanged += (_, _) => ApplyChartChoices(true);
        foreach (var toggle in MetricSwitches) toggle.IsCheckedChanged += (_, _) => ApplyChartChoices(false);
        foreach (var (chip, index) in RangeChips.Select((chip, index) => (chip, index)))
            chip.IsCheckedChanged += (_, _) => { if (!_restoringCharts && chip.IsChecked == true) SetHistoryRange(index); };
    }
    private MacPreferences CurrentChart() => _preferences with
    {
        ChartMode = Chart.Mode, VisibleMetrics = MetricSwitches.Select((toggle, index) => toggle.IsChecked == true ? 1 << index : 0).Sum(),
        FocusMetric = Chart.Mode == ResourceChartMode.Focus ? Chart.FocusMetric : _preferences.FocusMetric, HistoryRange = _historyRange
    };
    private void SetHistoryRange(int index)
    {
        if (_preferences.ChartPanelCollapsed) SetPanelCollapsed(true, false);
        _historyRange = Math.Clamp(index, 0, 3);
        _restoringCharts = true;
        try { SetHistoryRangeCore(index); }
        finally { _restoringCharts = false; }
        Chart.RangeSeconds = Math.Min(RangeSeconds, _preferences.RetentionSeconds);
        Update();
    }
    private void RestoreCharts()
    {
        _restoringCharts = true;
        try
        {
            var focus = _preferences.FocusMetric == 5 && !SecondDiskCard.IsVisible ? 0 : _preferences.FocusMetric;
            ChartModeBox.SelectedIndex = Array.FindIndex(AvailableChartChoices, c => c.Mode == _preferences.ChartMode &&
                (c.Mode != ResourceChartMode.Focus || c.Focus == focus));
            for (var i = 0; i < MetricSwitches.Length; i++) MetricSwitches[i].IsChecked = (_preferences.VisibleMetrics & (1 << i)) != 0;
            SetHistoryRangeCore(_preferences.HistoryRange);
        }
        finally { _restoringCharts = false; }
        ApplyChartChoices(false);
    }
    private void SetHistoryRangeCore(int index)
    {
        _historyRange = Math.Clamp(index, 0, 3);
        var activeRange = new[] { 120, 600, 1800, 3600 }[_historyRange] <= _preferences.RetentionSeconds ? _historyRange : 0;
        RangeChips[activeRange].IsChecked = true;
        Chart.RangeSeconds = Math.Min(RangeSeconds, _preferences.RetentionSeconds);
        for (var i = 0; i < RangeChips.Length; i++)
            RangeChips[i].IsVisible = new[] { 120, 600, 1800, 3600 }[i] <= _preferences.RetentionSeconds;
    }
    private void ApplyChartChoices(bool choseLayout)
    {
        if (_restoringCharts || ChartModeBox.SelectedItem is not ChartChoice choice) return;
        if (choseLayout)
        {
            _preferences = CurrentChart().SelectChart(choice.Mode, choice.Mode == ResourceChartMode.Focus ? choice.Focus : null);
            SetPanelCollapsed(true, false);
            RestoreCharts();
            return;
        }
        ToolTip.SetTip(ChartModeBox, choice.ToString());
        Chart.Mode = choice.Mode;
        Chart.SensorsEnabled = _preferences.HardwareSensorsEnabled;
        Chart.Fahrenheit = _preferences.Fahrenheit;
        _restoringCharts = true;
        try
        {
            for (var i = 0; i < MetricSwitches.Length; i++)
            {
                var focused = choice.Mode == ResourceChartMode.Focus && i == choice.Focus;
                MetricSwitches[i].IsEnabled = !focused;
                if (focused) MetricSwitches[i].IsChecked = true;
            }
        }
        finally { _restoringCharts = false; }
        ApplyChartMetrics(choice);
        ApplyPanelVisibility();
        Chart.InvalidateVisual(); UpdateChartLabels();
    }
    private void SetPanelCollapsed(bool chart, bool collapsed)
    {
        if (!_preferences.ChartPanelCollapsed && !_preferences.ActivityPanelCollapsed)
            _preferences = _preferences with { DashboardRatio = MainLayout.RowDefinitions[1].Height.Value /
                Math.Max(.01, MainLayout.RowDefinitions[3].Height.Value) };
        _preferences = chart ? _preferences with { ChartPanelCollapsed = collapsed }
            : _preferences with { ActivityPanelCollapsed = collapsed };
        ApplyPanelVisibility();
        Update();
    }
    private void ApplyPanelVisibility()
    {
        if (ChartBody is null) return;
        PrepareCollapsedPanels();
        ChartBody.IsVisible = !_preferences.ChartPanelCollapsed;
        ActivitySummary.IsVisible = !_preferences.ActivityPanelCollapsed;
        ChartLegend.IsVisible = Chart.Mode != ResourceChartMode.LogicalProcessors;
        if (_preferences.ChartPanelCollapsed || Chart.Mode == ResourceChartMode.LogicalProcessors) ToggleChartControls.Flyout?.Hide();
        ToggleChartControls.IsVisible = Chart.Mode != ResourceChartMode.LogicalProcessors;
        foreach (var item in DataTabs.Items.OfType<TabItem>())
            if (item.Content is Control content) content.IsVisible = !_preferences.ActivityPanelCollapsed;
        ChartProcessDivider.IsVisible = !_preferences.ChartPanelCollapsed && !_preferences.ActivityPanelCollapsed;
        UpdateFullMinimumHeight();
        ApplyPanelRows();
        UpdatePanelToggleLabels();
    }
    private void UpdateChartReadout()
    {
        var paused = _inspection.IsHistorical;
        var label = UiText.Get(paused ? "Return to Live" : "Pause");
        ButtonIcon.SetKind(ChartViewButton, paused ? "Start" : "Pause");
        ChartViewButton.Content = label;
        ChartViewButton.Classes.Set("active", paused);
        ChartViewButton.IsEnabled = paused || _session.Latest is not null;
        Avalonia.Automation.AutomationProperties.SetName(ChartViewButton, label);
        ToolTip.SetTip(ChartViewButton, label + " (F8)");
        ChartPauseTime.IsVisible = paused;
        ChartPauseTime.Text = _inspection.SelectedKey?.Timestamp.ToLocalTime().ToString("HH:mm:ss");
        ChartViewStatus.Text = UiText.Get(paused
            ? TrailHistory().Count == 0 ? "Capture expired from retained history · return to Live or select another moment" : "Collection continues"
            : "Live");
        ToolTip.SetTip(ChartViewStatus, ChartViewStatus.Text);
    }
    private void ToggleChartView()
    {
        SetPanelCollapsed(true, false);
        if (_inspection.IsHistorical) ReturnToLive();
        else if (_session.Latest is { } sample)
        {
            _captureCard.Hide();
            if (!_historyOrigins.SameBoot(TrailHistory().LastOrDefault(), sample)) ClearSelection();
            _inspection.Select(sample); Update();
        }
    }
    private void UpdateCaptureCard()
    {
        var sample = TrailHistory().LastOrDefault();
        var report = _captures.LastOrDefault(c => c.Peak == _inspection.SelectedKey && c.State == "Saved");
        var key = sample is null ? (MonCore.Monitoring.SampleKey?)null : MonCore.Monitoring.SampleKey.Of(sample);
        if (!_captureCard.IsOpen || key != _cardSampleKey || _cardLanguage != UiText.Language)
        {
            _cardSampleKey = key;
            _cardLanguage = UiText.Language;
            _cardText = sample is null ? null : CaptureText(sample);
        }
        _captureCard.Update(sample, _cardText, report, _preferences.Fahrenheit);
    }
    private string CaptureText(MonCore.Monitoring.MonitorSample sample)
    {
        var rows = PresentedProcesses(sample).Select(row => row.Process).ToArray();
        var note = UiText.Format("Displayed {0} rows: CPU and disk I/O averaged over five observed seconds; resident and threads are latest observations. Filter: {1}", UiText.Get(Grouped ? "grouped" : "individual"), ProcessSearchBox.Text);
        return MacCaptureReports.Text(sample, rows, note);
    }
    private void ReturnToLive()
    {
        _captureCard.Hide();
        if (!_historyOrigins.SameBoot(TrailHistory().LastOrDefault(), _session.LatestFull)) ClearSelection();
        _inspection.Live(); Update();
    }
    private void UpdateChartLabels() => UpdateChartReadout();

    private void PrepareCollapsedPanels()
    {
        if (_preferences.ChartPanelCollapsed)
        {
            if (ChartBody.IsKeyboardFocusWithin || ChartProcessDivider.IsKeyboardFocusWithin || ChartLegend.IsKeyboardFocusWithin) ToggleChartPanel.Focus();
            ToggleChartControls.Flyout?.Hide();
            _captureCard.Hide();
        }
        if (_preferences.ActivityPanelCollapsed && DataTabs.Items.OfType<TabItem>().Any(item => item.Content is Control content && content.IsKeyboardFocusWithin))
            ToggleActivityPanel.Focus();
    }

    private void ApplyPanelRows()
    {
        MainLayout.RowDefinitions[2].Height = ChartProcessDivider.IsVisible ? new GridLength(6) : new GridLength(0);
        MainLayout.RowDefinitions[1].MinHeight = _preferences.ChartPanelCollapsed ? 140 : 240;
        MainLayout.RowDefinitions[1].Height = _preferences.ChartPanelCollapsed ? GridLength.Auto : new GridLength(_preferences.DashboardRatio, GridUnitType.Star);
        MainLayout.RowDefinitions[3].MinHeight = _preferences.ActivityPanelCollapsed ? 34 : 200;
        MainLayout.RowDefinitions[3].Height = _preferences.ActivityPanelCollapsed ? GridLength.Auto : new GridLength(1, GridUnitType.Star);
    }

    private void UpdatePanelToggleLabels()
    {
        ButtonIcon.SetKind(ToggleChartPanel, _preferences.ChartPanelCollapsed ? "ChevronDown" : "ChevronUp");
        ButtonIcon.SetKind(ToggleActivityPanel, _preferences.ActivityPanelCollapsed ? "ChevronUp" : "ChevronDown");
        Avalonia.Automation.AutomationProperties.SetHelpText(ToggleChartPanel, UiText.Get(_preferences.ChartPanelCollapsed ? "Collapsed" : "Expanded"));
        Avalonia.Automation.AutomationProperties.SetHelpText(ToggleActivityPanel, UiText.Get(_preferences.ActivityPanelCollapsed ? "Collapsed" : "Expanded"));
    }
    private void ApplyChartMetrics(ChartChoice choice)
    {
        UpdateChartLegend(choice.Mode);
        Chart.VisibleMetrics = MetricSwitches.Select((toggle, i) => toggle.IsChecked == true ? 1 << i : 0).Sum() & (SecondDiskCard.IsVisible ? 63 : 31);
        if (choice.Mode == ResourceChartMode.Temperatures) Chart.VisibleMetrics &= 57;
        Chart.FocusMetric = ResourceCharts.Focus(Chart.VisibleMetrics, choice.Focus);
        if (choice.Mode == ResourceChartMode.Focus && Chart.VisibleMetrics != 0)
        {
            _restoringCharts = true;
            try { ChartModeBox.SelectedIndex = Array.FindIndex(AvailableChartChoices, c => c.Mode == ResourceChartMode.Focus && c.Focus == Chart.FocusMetric); }
            finally { _restoringCharts = false; }
        }
    }

    private void UpdateChartLegend(ResourceChartMode mode)
    {
        foreach (var legend in ChartLegend.Children.OfType<Control>())
            if (legend.Tag is int metric) legend.IsVisible = (metric != 5 || SecondDiskCard.IsVisible) &&
                (mode != ResourceChartMode.Temperatures || metric is 0 or 3 or 4 or 5);
    }
}

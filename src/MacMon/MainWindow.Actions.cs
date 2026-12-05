using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Input.Platform;
using MonCore.Monitoring;

namespace MacMon;

public sealed partial class MainWindow
{
    private void UpdateTitleBarInsets()
    {
        // Preserve the native macOS traffic-light controls while sharing their title row.
        var inset = OperatingSystem.IsMacOS() && IsExtendedIntoWindowDecorations ? 76 : 0;
        TitleActions.Margin = new Avalonia.Thickness(inset, 0, 0, 0);
        CompactPanel.SetTitleInset(inset);
    }
    private void UpdateTabSummary()
    {
        ProcessCountLabel.IsVisible = DataTabs.SelectedIndex == 0;
        JobSummary.IsVisible = DataTabs.SelectedIndex == 1;
        UsageStatus.IsVisible = DataTabs.SelectedIndex == 3;
        ConnectionSummary.IsVisible = DataTabs.SelectedIndex == 2;
    }
    private async Task ShowHardwareInfo()
    {
        var reader = new MonCore.MacOS.MacHardwareInventoryReader();
        var dialog = new HardwareInfoWindow(async cancellationToken =>
            HardwarePresentation.Create(await reader.Read(cancellationToken)));
        if (CompactMode) dialog.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        await dialog.ShowDialog(this);
    }
    private async Task ShowAbout()
    {
        var dialog = new AboutWindow();
        if (CompactMode) dialog.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        await dialog.ShowDialog(this);
    }
    private async Task ShowGuide()
    {
        var dialog = new GuideWindow();
        if (CompactMode) dialog.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        await dialog.ShowDialog(this);
        if (dialog.Destination is { } destination) await NavigateGuide(destination);
    }
    private async Task NavigateGuide(GuideDestination destination)
    {
        if (_closing) return;
        SetCompactView(false);
        switch (destination)
        {
            case GuideDestination.Processes: DataTabs.SelectedIndex = 0; SetPanelCollapsed(false, false); break;
            case GuideDestination.Jobs: DataTabs.SelectedIndex = 1; SetPanelCollapsed(false, false); break;
            case GuideDestination.Usage: DataTabs.SelectedIndex = 3; SetPanelCollapsed(false, false); break;
            case GuideDestination.Connections: DataTabs.SelectedIndex = 2; SetPanelCollapsed(false, false); break;
            case GuideDestination.LogicalProcessors:
                SetPanelCollapsed(true, false);
                _preferences = CurrentChart().SelectChart(ResourceChartMode.LogicalProcessors);
                RestoreCharts(); Update(); break;
            case GuideDestination.History: await ShowHistory(); break;
            case GuideDestination.Appearance: await ShowSettings(SettingsSection.Appearance); break;
            case GuideDestination.Monitoring: await ShowSettings(SettingsSection.History); break;
            case GuideDestination.Captures: await ShowSettings(SettingsSection.AutomaticCaptures); break;
            case GuideDestination.Export: await ShowExportDialog(); break;
        }
    }
    private async Task ShowExportDialog()
    {
        var dialog = new ExportDialog(ExportDialog.InitialKind(CompactMode, DataTabs.SelectedIndex));
        if (CompactMode) dialog.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        if (await dialog.ShowDialog<ExportSelection?>(this) is { } selection)
            await Export(selection.Kind, selection.ChartRange);
    }
    private void OnRowPinClick(object? sender, RoutedEventArgs args)
    {
        if (sender is not Button { DataContext: ProcessRow row } || row.Grouped != Grouped ||
            !_historyOrigins.CanPin(TrailHistory().LastOrDefault(), Grouped, _inspection.IsHistorical)) return;
        // Use the clicked row's exact lifetime, never a re-resolved PID after the click.
        _pins.Toggle(row.Process, Grouped); UpdateRetention(); UpdateProcesses(); args.Handled = true;
    }
    private bool _refreshingUsage;
    private string? _usageSelection;
    private void InitializeUsageActions()
    {
        UsageList.SelectionChanged += (_, _) =>
        {
            if (!_refreshingUsage) _usageSelection = (UsageList.SelectedItem as UsageRow)?.App.Key;
            UpdateUsageSelection();
        };
        UsageShowProcesses.Click += (_, _) => { if (UsageList.SelectedItem is UsageRow row) NavigateToProcesses(row); };
        UsageProperties.Click += async (_, _) =>
        {
            if (UsageList.SelectedItem is UsageRow row) await new ProcessDialog("App usage", UsageDetails(row)).ShowDialog<bool>(this);
        };
        CopyUsageApp.Click += async (_, _) =>
        {
            if (UsageList.SelectedItem is UsageRow row && Clipboard is { } clipboard) await clipboard.SetTextAsync(UsageDetails(row));
        };
        RevealUsageApp.Click += (_, _) =>
        {
            if (UsageList.SelectedItem is not UsageRow row || !File.Exists(row.Path)) return;
            try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("/usr/bin/open")
                { UseShellExecute = false, ArgumentList = { "-R", row.Path } }); }
            catch (Exception ex) when (ex is IOException or System.ComponentModel.Win32Exception)
            { _operationStatus = UiText.Interpolate($"Could not reveal executable: {ex.Message}"); }
        };
    }
    private static string UsageDetails(UsageRow row) => UiText.Interpolate($"{row.Name}\nCPU time: {row.Cpu}\nBusy share: {row.Share}\nI/O: {row.DiskIo}\n") +
        UiText.Interpolate($"Seen (running): {row.Processes}\nLast active: {row.LastActive}\nExecutable: {row.Path}");
    private void UpdateUsageSelection()
    {
        var row = UsageList.SelectedItem as UsageRow;
        UsageProperties.IsEnabled = CopyUsageApp.IsEnabled = row is not null;
        UsageShowProcesses.IsEnabled = row is not null && UsageNavigation.Resolve(row.App, _session.History.Samples, _session.LatestFull) is not null;
        ToolTip.SetTip(UsageShowProcesses, UsageShowProcesses.IsEnabled ? UiText.Get("Show in Processes") : UiText.Get("This app's process sample is no longer retained. Choose another app or return to Live."));
        RevealUsageApp.IsEnabled = row is not null && File.Exists(row.Path);
        UsageSelectionName.Text = row?.Name ?? UiText.Get("Select an app");
        ToolTip.SetTip(UsageSelectionName,row?.Name);
        UsageSelectionIcon.IsVisible = row is not null; UsageSelectionIcon.Source = row?.Icon;
        UsageSelection.Text = row is null ? "" : UiText.Get(TablePresentation.ApplicationBundle(row.Path) is null ? "Background" : "App") + " · " + row.Path;
        ToolTip.SetTip(UsageSelection,row?.Path);
    }
    private async Task CopyUsageRows()
    {
        if (Clipboard is not { } clipboard) return;
        var rows = (UsageList.ItemsSource as IEnumerable<UsageRow> ?? []).ToArray();
        if (_usagePeriod is not { } period) return;
        var text = UiText.Format("Usage period {0:O} – {1:O} · {2}", period.Since, period.Latest, UsageCoverage.Text ?? "") + "\n" +
            UsagePresentation.Report(rows, period.Since, new(period.NotAttributedTicks, period.MachineBusyTicks), period);
        await clipboard.SetTextAsync(text); _operationStatus = UiText.Interpolate($"Copied {rows.Length} usage rows"); Update();
    }
}

using Avalonia.Controls;
using Avalonia.Input;
using MonCore.MacOS;
using MonCore.Monitoring;

namespace MacMon;

public sealed partial class MainWindow
{
    private bool SelectContextProcess(ProcessRow row)
    {
        if (row.Grouped != Grouped) return false;
        var current = (ProcessList.ItemsSource as IEnumerable<ProcessRow> ?? []).FirstOrDefault(candidate =>
            candidate.Grouped == row.Grouped && (Grouped
                ? MacFrameSource.IdentityPolicy.Comparer.Equals(MacFrameSource.IdentityPolicy.ExecutableKey(candidate.Process), MacFrameSource.IdentityPolicy.ExecutableKey(row.Process))
                : candidate.Process.Identity == row.Process.Identity));
        if (current is null) return false;
        ProcessList.SelectedItem = current; UpdateSelection(); return true;
    }
    private void OnProcessContextRequested(object? sender, ContextRequestedEventArgs args)
    {
        if (sender is not Control { DataContext: ProcessRow row } target || !SelectContextProcess(row)) return;
        MenuItem Item(string label, string icon, Func<Task> action, bool enabled = true) => TableInteractions.Item(label, icon,
            async () => { if (SelectContextProcess(row)) await action(); }, enabled);
        var history = ProcessRowHistory(row.Process, row.Grouped);
        var canCopyHistory = history.Any(sample => RowHistoryText.Members(row.Process, row.Grouped, sample).Length > 0);
        var captureTarget = new CaptureRuleTarget(false, row.Process.ImagePath);
        var menu = new ContextMenu { ItemsSource = new Control[]
        {
            Item("Properties", "Info", ShowProcessDetails),
            Item("Reveal in Finder", "Folder", () => { RevealSelectedExecutable(); return Task.CompletedTask; }, File.Exists(row.Process.ImagePath)),
            Item("Copy details", "Copy", CopyProcess),
            TableInteractions.Item("Copy history", "Copy", () => CopyRowHistory(RowHistoryText.Process(row.Process, row.Grouped, history)), canCopyHistory),
            Item("Show in Connections", "Network", () => { NavigateProcessConnections(row.Process); return Task.CompletedTask; }, CanShowConnections(row.Process)),
            Item("Show in Usage", "Process", () => { NavigateProcessUsage(row.Process); return Task.CompletedTask; }, UsageForProcess(row.Process) is not null),
            new Separator(),
            Item(row.Pinned ? "Unpin selected" : "Pin selected", "Pin", () =>
            {
                if (PinSelection.IsEnabled) { _pins.Toggle(row.Process, Grouped); UpdateRetention(); UpdateProcesses(); }
                return Task.CompletedTask;
            }, row.CanPin && PinSelection.IsEnabled),
            TableInteractions.Item("Add auto capture rule", "CaptureFrame", () => ShowSettings(SettingsSection.AutomaticCaptures, captureTarget), captureTarget.Valid),
            new Separator(),
            Item("Suspend…", "Pause", SuspendSelectedProcess, CanSuspendSelected),
            Item("Resume", "Start", ResumeSelectedProcess, CanResumeSelected),
            new Separator(), Item(Grouped ? "End group…" : "End process…", "Cancel", EndSelectedProcesses, EndProcess.IsEnabled)
        } };
        target.ContextMenu = menu; menu.Open(target); args.Handled = true;
    }
    private UsageProcessTarget? ResolveUsageProcess(AppUsage app)
    {
        if (!_inspection.IsHistorical) return UsageNavigation.Resolve(app, _session.History.Samples, _session.LatestFull);
        var selected = TrailHistory().LastOrDefault();
        return selected is null ? null : UsageNavigation.Resolve(app, _session.History.Samples, null, selected);
    }
    private void NavigateToProcesses(UsageRow row)
    {
        var app = row.App;
        var target = ResolveUsageProcess(app);
        if (target is null)
        {
            _operationStatus = UiText.Get("This app's process sample is no longer retained. Choose another app or return to Live.");
            Update(); return;
        }
        if (target.Historical) InspectSample(target.Sample); else ReturnToLive();
        PinnedOnly.IsChecked = false; ProcessAppsOnly.IsChecked = false; GroupProcesses.IsChecked = true;
        ProcessSearchBox.Text = "";
        _selection.Select(target.Process, true); UpdateRetention();
        DataTabs.SelectedIndex = 0; SetPanelCollapsed(false, false); UpdateProcesses(); RevealSelectedProcess();
    }
    private void OnUsageContextRequested(object? sender, ContextRequestedEventArgs args)
    {
        if (sender is not Control { DataContext: UsageRow row } target) return;
        UsageList.SelectedItem = row;
        MenuItem Item(string label, string icon, Button button) => TableInteractions.Item(label, icon, () =>
        {
            var current = (UsageList.ItemsSource as IEnumerable<UsageRow> ?? []).FirstOrDefault(candidate => candidate.App.Key == row.App.Key);
            if (current is not null)
            { UsageList.SelectedItem = current; button.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); }
            return Task.CompletedTask;
        }, button.IsEnabled);
        UpdateUsageSelection();
        var menu = new ContextMenu { ItemsSource = new[] {
            TableInteractions.Item("Show in Processes", "Process", () =>
            {
                var current = (UsageList.ItemsSource as IEnumerable<UsageRow> ?? []).FirstOrDefault(candidate => candidate.App.Key == row.App.Key);
                if (current is not null) { UsageList.SelectedItem = current; NavigateToProcesses(current); }
                return Task.CompletedTask;
            }, ResolveUsageProcess(row.App) is not null),
            Item("Copy details", "Copy", CopyUsageApp), Item("Reveal in Finder", "Folder", RevealUsageApp),
            Item("Properties", "Info", UsageProperties) } };
        target.ContextMenu = menu; menu.Open(target); args.Handled = true;
    }
}

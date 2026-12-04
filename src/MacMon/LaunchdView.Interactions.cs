using MonCore.MacOS;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;

namespace MacMon;

public sealed partial class LaunchdView
{
    private readonly HashSet<LaunchdJobId> _expandedJobs = [];
    public void SetExpanded(LaunchdJobId id, bool expanded)
    {
        if (expanded)
        {
            if (_expandedJobs.Count >= LaunchdInlineWorkers.MaximumExpandedJobs && !_expandedJobs.Contains(id))
                _expandedJobs.Remove(_expandedJobs.First());
            _expandedJobs.Add(id);
        }
        else _expandedJobs.Remove(id);
        Rebuild();
    }
    private void OnExpandWorkers(object? sender, RoutedEventArgs args)
    {
        if (sender is Control { DataContext: LaunchdRow row } && row.CanExpand) SetExpanded(row.Job.Id, !row.Expanded);
        args.Handled = true;
    }
    private void OnWorkerContextRequested(object? sender, ContextRequestedEventArgs args)
    {
        if (sender is not Control { DataContext: InlineJobWorker worker } target) return;
        var menu = new ContextMenu { ItemsSource = new[] {
            TableInteractions.Item("Properties", "Info", async () => {
                if (TopLevel.GetTopLevel(this) is Window window)
                    await new ProcessDialog("Observed worker · read only", worker.Description).ShowDialog<bool>(window);
            }),
            TableInteractions.Item("Copy details", "Copy", async () => {
                if (TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard)
                    try { await clipboard.SetTextAsync(worker.Description); }
                    catch (Exception ex) when (ex is IOException or InvalidOperationException)
                    { JobStatus.Text = UiText.Interpolate($"Copy failed: {ex.Message}"); }
            }) } };
        target.ContextMenu = menu; menu.Open(target); args.Handled = true;
    }
    private void OnJobPinClick(object? sender, RoutedEventArgs args)
    {
        if (sender is Control { DataContext: LaunchdRow row }) TogglePin(row.Job.Id);
        args.Handled = true;
    }
    private void TogglePin(LaunchdJobId id)
    {
        var pin = SavedLaunchdPin.From(id);
        Pins = _pins.Contains(pin) ? _pins.Where(item => item != pin).ToArray() : _pins.Append(pin).ToArray();
    }
    private bool _ascending = true;
    private bool _changingSort;
    public bool SortAscending { get => _ascending; set { _ascending = value; UpdateHeaders(); Rebuild(); } }
    private void OnJobHeaderClick(object? sender, RoutedEventArgs args)
    {
        if (sender is not Button { Tag: string tag } || !int.TryParse(tag, out var sort)) return;
        _ascending = SortIndex == sort ? !_ascending : sort < 3;
        _changingSort = true;
        try { SortIndex = sort; }
        finally { _changingSort = false; }
        UpdateHeaders(); Rebuild();
    }
    private void UpdateHeaders()
    {
        foreach (var (button, title) in new[] { (JobNameHeader, "Job / process"), (JobStateHeader, "Status"),
            (JobCpuHeader, "CPU"), (JobMemoryHeader, "Memory"), (JobIoHeader, "I/O") })
        {
            var selected = button.Tag?.ToString() == SortIndex.ToString();
            button.Classes.Set("sorted", selected);
            button.Content = UiText.Get(title) + (selected ? _ascending ? " ▴" : " ▾" : "");
            AutomationProperties.SetName(button, UiText.Get("Sort jobs") + ": " + button.Content);
            ToolTip.SetTip(button, UiText.Get("Click to sort; click again to reverse. Unavailable values remain last."));
        }
    }
    private void OnJobContextRequested(object? sender, ContextRequestedEventArgs args)
    {
        if (sender is not Control { DataContext: LaunchdRow row } target) return;
        var job = row.Job; // Row bindings refresh in place; menu targets are snapshots.
        JobList.SelectedItem = row;
        MenuItem Item(string label, string icon, Button button) => TableInteractions.Item(label, icon, () =>
        {
            var current = (JobList.ItemsSource as IEnumerable<LaunchdRow> ?? []).FirstOrDefault(candidate =>
                candidate.Job.Id == job.Id && candidate.Job.ObservedIdentity == job.ObservedIdentity);
            if (current is not null)
            { JobList.SelectedItem = current; button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); }
            return Task.CompletedTask;
        }, button.IsEnabled);
        MenuItem Control(string label, LaunchdAction action) => TableInteractions.Item(label, "Live",
            () => Manage(job, action), CanManage(job, action));
        var menu = new ContextMenu { ItemsSource = new[] { TableInteractions.Item(_pins.Contains(SavedLaunchdPin.From(job.Id)) ? "Unpin" : "Pin", "Pin", () => { TogglePin(job.Id); return Task.CompletedTask; }), Item("Properties", "Info", JobDetails),
            Item("Copy details", "Copy", CopyJob), Item("Workers", "Process", ShowWorkers),
            Control("Start job", LaunchdAction.Start), Control("Stop job", LaunchdAction.Stop),
            Control("Restart job", LaunchdAction.Restart), TableInteractions.Item("Refresh", "Live", Refresh, !_historical) } };
        target.ContextMenu = menu; menu.Open(target); args.Handled = true;
    }
}

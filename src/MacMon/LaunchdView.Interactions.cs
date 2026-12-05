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
    private void ShowProcess(LaunchdJob job)
    {
        if (DisplaySample is { } sample && DisplaySnapshot?.Jobs.FirstOrDefault(item => item.Id == job.Id && item.ObservedIdentity == job.ObservedIdentity) is { } current &&
            LaunchdPresentation.Match(current, sample, DisplayFresh) is { } process)
            ProcessRequested?.Invoke(process, sample, _historical);
    }
    private async Task CopyHistory(string text)
    {
        if (TopLevel.GetTopLevel(this)?.Clipboard is not { } clipboard) return;
        try { await clipboard.SetTextAsync(text); }
        catch (Exception error) when (error is IOException or InvalidOperationException)
        { JobStatus.Text = UiText.Format("Copy failed: {0}", error.Message); }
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
    public bool SortAscending { get => _ascending; set { _ascending = SortIndex < 2 && value; UpdateHeaders(); Rebuild(); } }
    private void OnJobHeaderClick(object? sender, RoutedEventArgs args)
    {
        if (sender is not Button { Tag: string tag } || !int.TryParse(tag, out var sort)) return;
        _ascending = sort < 2 && (SortIndex != sort || !_ascending);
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
            var help = TablePresentation.SortHelp(button.Tag?.ToString() is "0" or "1");
            if (button == JobMemoryHeader) help += "\n" + UiText.Get("Resident memory; grouped totals can count shared pages more than once.");
            ToolTip.SetTip(button, help);
            AutomationProperties.SetHelpText(button, help);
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
        MenuItem Control(string label, LaunchdAction action) => TableInteractions.Item(label,
            action switch { LaunchdAction.Start => "Start", LaunchdAction.Stop => "Stop", _ => "Live" },
            () => Manage(job, action), CanManage(job, action));
        var samples = (_historical ? _inspectionTrail : _history.ToArray()).ToArray();
        var historyText = RowHistoryText.Job(job.Id, samples, _jobHistory.At);
        var canCopyHistory = RowHistoryText.Window(samples).Any(sample => _jobHistory.At(sample.MonotonicTimestamp)?.Jobs.Any(item => item.Id == job.Id) == true);
        var captureTarget = new CaptureRuleTarget(true, job.Id.Label);
        var menu = new ContextMenu { ItemsSource = new Control[]
        {
            TableInteractions.Item("View process", "Process", () => { ShowProcess(job); return Task.CompletedTask; },
                ProcessRequested is not null && DisplaySample is { } sample && LaunchdPresentation.Match(job, sample, DisplayFresh) is not null),
            Item("Properties", "Info", JobDetails), Item("Copy details", "Copy", CopyJob),
            TableInteractions.Item("Copy history", "Copy", () => CopyHistory(historyText), canCopyHistory),
            TableInteractions.Item("Add auto capture rule", "CaptureFrame", () => { CaptureRuleRequested?.Invoke(job.Id.Label); return Task.CompletedTask; },
                captureTarget.Valid && CaptureRuleRequested is not null),
            new Separator(), TableInteractions.Item(_pins.Contains(SavedLaunchdPin.From(job.Id)) ? "Unpin" : "Pin", "Pin", () => { TogglePin(job.Id); return Task.CompletedTask; }),
            TableInteractions.Item("Workers", "Process", () => ShowWorkerTree(job),
                DisplaySample is { } workerSample && LaunchdPresentation.Match(job, workerSample, DisplayFresh) is not null), new Separator(),
            Control("Start job", LaunchdAction.Start), Control("Stop job", LaunchdAction.Stop), Control("Restart job", LaunchdAction.Restart),
            new Separator(), TableInteractions.Item("Refresh", "Live", Refresh, !_historical)
        } };
        target.ContextMenu = menu; menu.Open(target); args.Handled = true;
    }
}

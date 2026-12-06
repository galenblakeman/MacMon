using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using MonCore.MacOS;
using MonCore.Monitoring;

namespace MacMon;

public sealed record HistoryEventRow(IncidentEventMapping Mapping, string Label);
internal readonly record struct HistoryCrashKey(string Kind, string App, string Reason);
public sealed record HistoryCrashRow(IReadOnlyList<IncidentEvent> Events, string Label)
{
    internal HistoryCrashKey Key { get; init; }
}

public sealed partial class HistoryWindow
{
    private Func<DateTimeOffset, DateTimeOffset, CancellationToken, Task<IncidentEventResult>>? _eventReader;
    private CancellationTokenSource? _eventRead;
    private long _eventGeneration;
    private IncidentEventResult _events = IncidentEventResult.Unknown;
    private IReadOnlyList<IncidentEventMapping> _eventMappings = [];
    private IncidentEvent? _selectedEvent;
    private HistoryCrashKey? _selectedCrashGroup;
    private IncidentWorkspace? _eventsWorkspace;
    private ColumnDefinition EventDetailsColumn => EventPanels.ColumnDefinitions[0];
    private ColumnDefinition EventsDividerColumn => EventPanels.ColumnDefinitions[1];
    private ColumnDefinition EventsColumn => EventPanels.ColumnDefinitions[2];
    private bool _updatingEvents, _eventsPending, _eventsCollapsed = true;
    private double _eventsRatio = .5;
    internal Task EventsTask { get; private set; } = Task.CompletedTask;
    internal event Action<bool, double>? EventsSidebarChanged;

    internal void ConfigureEventsSidebar(bool collapsed, double ratio)
    {
        _eventsCollapsed = collapsed;
        _eventsRatio = double.IsFinite(ratio) ? Math.Clamp(ratio, .25, .6) : .5;
        EventDetailsColumn.Width = new(1 - _eventsRatio, GridUnitType.Star);
        EventsColumn.MinWidth = collapsed ? 44 : 180;
        EventsColumn.Width = collapsed ? new(44) : new(_eventsRatio, GridUnitType.Star);
        EventsDividerColumn.Width = new(collapsed ? 0 : 8);
        EventsDivider.IsVisible = !collapsed; EventsBody.IsVisible = !collapsed;
        EventsHeading.IsVisible = EventsCount.IsVisible = !collapsed; EventsRailCount.IsVisible = collapsed;
        EventsToggle.Content = collapsed ? "‹" : "›";
        Avalonia.Automation.AutomationProperties.SetName(EventsToggle, UiText.Get(collapsed ? "Expand events" : "Collapse events"));
    }
    private void InitializeEvents(Func<DateTimeOffset, DateTimeOffset, CancellationToken, Task<IncidentEventResult>>? reader)
    {
        _eventReader = reader;
        EventsToggle.Click += (_, _) =>
        {
            ConfigureEventsSidebar(!_eventsCollapsed, _eventsRatio);
            EventsSidebarChanged?.Invoke(_eventsCollapsed, _eventsRatio);
        };
        EventsDivider.AddHandler(PointerReleasedEvent, (_, _) =>
        {
            if (!_eventsCollapsed && EventPanels.Bounds.Width > 0)
            {
                var available = EventDetailsColumn.ActualWidth + EventsColumn.ActualWidth;
                if (available <= 0) return;
                _eventsRatio = Math.Clamp(EventsColumn.ActualWidth / available, .25, .6);
                ConfigureEventsSidebar(false, _eventsRatio);
                EventsSidebarChanged?.Invoke(false, _eventsRatio);
            }
        }, RoutingStrategies.Bubble, handledEventsToo: true);
        EventsList.SelectionChanged += (_, _) =>
        {
            if (!_updatingEvents && EventsList.SelectedItem is HistoryEventRow row) SelectHistoryEvent(row.Mapping);
        };
        CrashList.SelectionChanged += (_, _) =>
        {
            if (_updatingEvents) return;
            if (CrashList.SelectedItem is not HistoryCrashRow row)
            {
                _selectedCrashGroup = null; _selectedEvent = null; Refresh();
                return;
            }
            _selectedCrashGroup = row.Key;
            var selected = row.Events.MaxBy(item => item.Timestamp)!;
            if (_eventMappings.FirstOrDefault(item => item.Event == selected) is { } mapping) SelectHistoryEvent(mapping);
            else RefreshEvents();
        };
        Timeline.HistoryEventSelected += SelectHistoryEvent;
        Closed += (_, _) => CancelEventRead();
        ConfigureEventsSidebar(true, .5);
        ApplyEvents(_workspace.Recording.WindowsEvents);
        if (!_openedRecording && reader is not null) EventsTask = ReadEvents();
    }
    private void CancelEventRead()
    { _eventGeneration++; _eventRead?.Cancel(); _eventsPending = false; }
    private async Task ReadEvents()
    {
        CancelEventRead();
        if (_closed || _openedRecording || _eventReader is null || _workspace.Samples.Count == 0) return;
        var generation = _eventGeneration;
        var workspace = _workspace;
        using var cancellation = new CancellationTokenSource(); _eventRead = cancellation;
        _eventsPending = true; ApplyEvents(IncidentEventResult.Unknown);
        Task<IncidentEventResult>? read = null;
        try
        {
            read = _eventReader(workspace.Samples.Min(row => row.Timestamp), workspace.Samples.Max(row => row.Timestamp), cancellation.Token);
            var result = await read.WaitAsync(TimeSpan.FromSeconds(6), cancellation.Token);
            if (ReferenceEquals(workspace, _workspace)) CompleteEventRead(generation, result);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        catch (TimeoutException)
        {
            cancellation.Cancel();
            CompleteEventFailure(generation, IncidentEventCoverageStatus.TimedOut);
        }
        catch (Exception ex) when (HistoryTrendNavigation.IsReadError(ex))
        {
            CompleteEventFailure(generation, IncidentEventCoverageStatus.Unreadable);
        }
        finally
        {
            FinishEventRead(read, cancellation);
        }
    }
    private void CompleteEventRead(long generation, IncidentEventResult result)
    {
        if (_closed || generation != _eventGeneration) return;
        _eventsPending = false; ApplyEvents(result);
    }
    private void CompleteEventFailure(long generation, IncidentEventCoverageStatus status) =>
        CompleteEventRead(generation, new([], [new("Application", status), new("System", status)], false));
    private void FinishEventRead(Task<IncidentEventResult>? read, CancellationTokenSource cancellation)
    {
        if (ReferenceEquals(_eventRead, cancellation)) _eventRead = null;
        if (read is { IsCompleted: false }) _ = read.ContinueWith(task => _ = task.Exception, TaskContinuationOptions.OnlyOnFaulted);
    }

    private IncidentRecording SnapshotWithEvents(IncidentWorkspace workspace, IncidentRecording snapshot) =>
        ReferenceEquals(workspace, _workspace) && !_eventsPending
            ? snapshot with { WindowsEvents = _events } : snapshot;

    private void ApplyEvents(IncidentEventResult result)
    {
        if (!ReferenceEquals(_eventsWorkspace, _workspace))
        { _selectedEvent = null; _selectedCrashGroup = null; _eventsWorkspace = _workspace; }
        _events = result;
        _workspace.SetEvents(result);
        _eventMappings = IncidentEventMapper.Map(result, _workspace.Samples,
            _workspace.Recording.Observations.SelectMany(row => row.Owners.Concat(row.Network?.Owners ?? [])));
        if (!_eventMappings.Any(row => row.Event == _selectedEvent)) _selectedEvent = null;
        Refresh();
    }
    private static string EventLabel(IncidentEvent item) => item.Timestamp.ToLocalTime().ToString("T") + " · " +
        (MacDiagnosticReports.Summary(item) is { } crash ? crash.App + " · " + UiText.Get(crash.Kind switch { "Crash" => "Crash", "Hang" => "Hang", _ => "Diagnostic" }) : item.Provider == "macOS Unified log" ? UiText.Get("Unified log") : item.Provider);
    private static string EventMessage(IncidentEvent item) => MacDiagnosticReports.Summary(item) is { } crash
        ? string.Join(" · ", new[] { crash.App, crash.Version, UiText.Get(crash.Kind switch { "Crash" => "Crash", "Hang" => "Hang", _ => "Diagnostic" }), crash.Kind == "Hang" ? UiText.Get("Not responding") : crash.Reason }.Where(text => text.Length > 0))
        : item.Message;
    private void SelectHistoryEvent(IncidentEventMapping mapping)
    {
        _selectedEvent = mapping.Event;
        if (mapping.LinkedProcess is not null) DetailViews.SelectedItem = MomentTab;
        if (mapping.ObservationIndex is { } index) _workspace.Select(index);
        Refresh();
    }
    private void RefreshEvents()
    {
        if (EventsList is null) return;
        _updatingEvents = true;
        try
        {
            var rows = RefreshNearbyEvents();
            var selectedGroup = RefreshCrashGroups();
            RefreshEventCoverage(rows.Length);
            var mapping = _eventMappings.FirstOrDefault(row => row.Event == _selectedEvent);
            SelectedEventDetails.Text = mapping is null ? "" : EventLabel(mapping.Event) + "\n" + EventMessage(mapping.Event) +
                (mapping.ObservationIndex is null ? "\n" + UiText.Get("Between retained observations") : mapping.Approximate ? "\n" + UiText.Get("Approximate time match") : "");
            Timeline.HistoryEvents = _eventMappings; Timeline.SelectedHistoryEvent = _selectedEvent;
            Timeline.HighlightedHistoryEvents = selectedGroup?.Events.ToHashSet() ?? [];
            Timeline.InvalidateVisual();
            SelectEventProcess(mapping);
        }
        finally { _updatingEvents = false; }
    }

    private HistoryEventRow[] RefreshNearbyEvents()
    {
        var moment = _workspace.Selected is { } selected ? ProcessRanking.Moment(selected) : double.NaN;
        var rows = _eventMappings.Where(row => row.Moment >= moment - 15 && row.Moment < moment + 15)
            .Select(row => new HistoryEventRow(row, EventLabel(row.Event))).ToArray();
        EventsList.ItemsSource = rows;
        EventsList.SelectedItem = rows.FirstOrDefault(row => row.Mapping.Event == _selectedEvent);
        EventsCount.Text = EventsRailCount.Text = rows.Length.ToString(System.Globalization.CultureInfo.CurrentCulture);
        return rows;
    }

    private HistoryCrashRow? RefreshCrashGroups()
    {
        var groups = _events.Events.Select(item => (Event: item, Crash: MacDiagnosticReports.Summary(item)))
            .Where(item => item.Crash is { Kind: "Crash" or "Hang" })
            .GroupBy(item => new HistoryCrashKey(item.Crash!.Kind, item.Crash.App, item.Crash.Reason))
            .Select(group => new HistoryCrashRow(group.Select(item => item.Event).ToArray(),
                UiText.Format("{0} · {1} · {2} reports · Last: {3:g}", group.Key.App, UiText.Get(group.Key.Kind == "Hang" ? "Hang" : "Crash"), group.Count(), group.Max(item => item.Event.Timestamp).ToLocalTime()) + "\n" +
                (group.Key.Kind == "Hang" ? UiText.Get("Not responding") : group.Key.Reason)) { Key = group.Key })
            .OrderByDescending(row => row.Events.Count).ToArray();
        CrashList.ItemsSource = groups;
        var selectedGroup = groups.FirstOrDefault(row => row.Key == _selectedCrashGroup);
        if (selectedGroup is null) _selectedCrashGroup = null;
        CrashList.SelectedItem = selectedGroup;
        CrashHeading.IsVisible = CrashList.IsVisible = groups.Length > 0;
        return selectedGroup;
    }

    private void RefreshEventCoverage(int count)
    {
        EventsEmpty.IsVisible = count == 0;
        EventsEmpty.Text = UiText.Get(_eventsPending ? "Reading macOS events…" : "No available events near this observation.");
        EventCoverage.Text = _eventsPending ? UiText.Get("Reading macOS events…") : string.Join("\n", _events.Coverage.Select(coverage =>
            UiText.Get(coverage.Log == "Application" ? "Diagnostic reports" : "Unified log") + ": " + UiText.Get(coverage.Status switch
            { IncidentEventCoverageStatus.Complete => "Available records read", IncidentEventCoverageStatus.TimedOut => "Timed out", IncidentEventCoverageStatus.Unreadable => "Unavailable or incomplete", _ => "Not collected" }))) +
            (_events.LimitReached ? "\n" + UiText.Get("Event collection limit reached.") : "");
    }

    private void SelectEventProcess(IncidentEventMapping? mapping)
    {
        var linked = mapping?.LinkedProcess;
        var processRow = linked is null ? null : _momentRows.FirstOrDefault(row =>
            row.Process?.Identity == linked.Identity && row.Path == linked.ImagePath);
        MomentProcesses.SelectedItem = processRow;
        if (processRow is not null && DetailViews.SelectedItem == MomentTab)
        {
            // The tab may have just become visible; wait for its layout before scrolling a virtualized row.
            Dispatcher.UIThread.Post(() =>
            {
                if (_closed || DetailViews.SelectedItem != MomentTab || !ReferenceEquals(MomentProcesses.SelectedItem, processRow)) return;
                MomentProcesses.UpdateLayout();
                MomentProcesses.ScrollIntoView(processRow);
            }, DispatcherPriority.Loaded);
        }
    }
}

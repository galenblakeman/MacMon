using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using MonCore.MacOS;
using MonCore.Monitoring;

namespace MacMon;

public sealed partial class ConnectionsView : UserControl
{
    private ConnectionCapture? _capture;
    private MonitorSample? _live;
    private bool _historical, _rebuilding, _restoring;
    private string? _selected;
    private string[] _pins = [];
    private bool _ascending;
    private ConnectionRow[] _all = [];
    private IReadOnlyList<ConnectionCapture> _trafficHistory = [];
    public int TrafficDisplayIndex { get => Math.Clamp(ConnectionTrafficDisplay.SelectedIndex, 0, 3); set => ConnectionTrafficDisplay.SelectedIndex = Math.Clamp(value, 0, 3); }
    private int TrafficSeconds => TrafficDisplayIndex switch { 0 => 60, 1 => 300, 2 => 1800, _ => -1 };
    public event Action<ProcessUsage>? ProcessRequested;
    public event Action? TrafficSettingsRequested;
    public event Action<string>? SummaryChanged;
    public ToggleButton ActionToggle => ShowConnectionActions;
    public int RowLimit { get => TablePresentation.Limits[Math.Clamp(ConnectionLimit.SelectedIndex, 0, TablePresentation.Limits.Length - 1)]; set => ConnectionLimit.SelectedIndex = Array.IndexOf(TablePresentation.Limits, TablePresentation.NormalizeLimit(value)); }
    public int SortIndex { get => Math.Clamp(ConnectionSort.SelectedIndex, 0, 6); set => ConnectionSort.SelectedIndex = Math.Clamp(value, 0, 6); }
    public bool SortAscending { get => _ascending; set { _ascending = value; Rebuild(); } }
    public bool AppsOnly { get => ConnectionAppsOnly.IsChecked == true; set => ConnectionAppsOnly.IsChecked = value; }
    public bool PinnedOnly { get => ConnectionPinnedOnly.IsChecked == true; set => ConnectionPinnedOnly.IsChecked = value; }
    public string[] Pins => _pins.ToArray();
    private ConnectionRow? Selection => _all.FirstOrDefault(row => row.Key == _selected);
    private bool Fresh => !_historical && (_capture?.Connections is { ObservedMonotonicTimestamp: > 0 } frame &&
        Stopwatch.GetElapsedTime(frame.ObservedMonotonicTimestamp).TotalSeconds is >= 0 and <= 2.5 ||
        _capture?.Network is { TimestampQpc: > 0 } network && network.Frequency == Stopwatch.Frequency &&
        Stopwatch.GetElapsedTime(network.TimestampQpc).TotalSeconds is >= 0 and <= 2.5);
    public string SummaryDetails => ConnectionsPresentation.Coverage(_capture);
    public ConnectionsView()
    {
        InitializeComponent();
        RowLimitChoice.Populate(ConnectionLimit);
        ConnectionLimit.SelectedIndex = Array.IndexOf(TablePresentation.Limits, 10);
        ConnectionSort.ItemsSource = new[] { "TCP count", "UDP count", "Name", "Receive/s", "Send/s", "Received", "Sent" };
        ConnectionSort.ItemTemplate = new FuncDataTemplate<string>((text, _) => text is null ? null : UiText.Label(text));
        ConnectionSort.SelectedIndex = 3;
        ConnectionTrafficSettings.Click += (_, _) => TrafficSettingsRequested?.Invoke();
        ConnectionTrafficDisplay.ItemsSource = new[] { "Last 1 min", "Last 5 min", "Last 30 min", "Since start" };
        ConnectionTrafficDisplay.ItemTemplate = new FuncDataTemplate<string>((text, _) => text is null ? null : UiText.Label(text));
        ConnectionTrafficDisplay.SelectedIndex = 1;
        ConnectionTrafficDisplay.SelectionChanged += (_, _) => Rebuild();
        ConnectionSort.SelectionChanged += (_, _) => { if (!_restoring) _ascending = SortIndex == 2; Rebuild(); };
        ConnectionLimit.SelectionChanged += (_, _) => Rebuild();
        ConnectionSearch.TextChanged += (_, _) => Rebuild(); TableInteractions.AddSearchClear(ConnectionSearch);
        ConnectionAppsOnly.IsCheckedChanged += (_, _) => Rebuild();
        ConnectionPinnedOnly.IsCheckedChanged += (_, _) => Rebuild();
        ShowConnectionActions.IsCheckedChanged += (_, _) => ButtonIcon.SetKind(ShowConnectionActions, ShowConnectionActions.IsChecked == true ? "ChevronDown" : "ChevronUp");
        ConnectionList.SelectionChanged += (_, _) =>
        {
            if (!_rebuilding) { _selected = (ConnectionList.SelectedItem as ConnectionRow)?.Key; UpdateSelection(); }
        };
        ConnectionProperties.Click += async (_, _) => { if (Selection is { } row && _capture is { } capture) await Properties(row, capture, _historical); };
        CopyConnection.Click += async (_, _) => { if (Selection is { } row && _capture is { } capture) await Copy(row, capture, _historical); };
        ConnectionShowProcesses.Click += (_, _) => { if (Selection is { } row) Navigate(row); };
    }
    public void Restore(MacPreferences preferences)
    {
        preferences = preferences.Normalized(preferences.BootId);
        _restoring = true;
        try
        {
            _pins = MacPreferences.NormalizeConnectionPins(preferences.ConnectionPins);
            RowLimit = preferences.ConnectionLimit; SortIndex = preferences.ConnectionSort; TrafficDisplayIndex = preferences.ConnectionTrafficDisplay;
            AppsOnly = preferences.ConnectionAppsOnly; PinnedOnly = preferences.ConnectionPinnedOnly; _ascending = preferences.ConnectionAscending;
        }
        finally { _restoring = false; }
        Rebuild();
    }
    public void Update(ConnectionCapture? capture, MonitorSample? live, bool historical, IReadOnlyList<ConnectionCapture>? history = null)
    {
        _capture = capture; _live = live; _historical = historical;
        _trafficHistory = history ?? (capture is null ? [] : [capture]); Rebuild();
    }
    public void SelectProcess(ProcessUsage process)
    {
        _selected = ConnectionsPresentation.Key(process);
        AppsOnly = false; PinnedOnly = false;
        ConnectionSearch.Text = "path:" + process.ImagePath;
        Rebuild(); ConnectionList.Focus();
    }
    private async Task CopyHistory(string text)
    {
        if (TopLevel.GetTopLevel(this)?.Clipboard is not { } clipboard) return;
        try { await clipboard.SetTextAsync(text); }
        catch (Exception error) when (error is IOException or InvalidOperationException)
        { ConnectionStatus.Text = UiText.Format("Copy failed: {0}", error.Message); }
    }

    private void Rebuild()
    {
        if (_restoring || ConnectionList is null) return;
        _all = ConnectionsPresentation.All(_capture, _pins, _trafficHistory, TrafficSeconds);
        var rows = ConnectionsPresentation.Rows(_all, _pins, ConnectionSearch.Text ?? "", AppsOnly, PinnedOnly, SortIndex, _ascending, RowLimit);
        rows = ConnectionTrafficPresentation.Trails(rows, _trafficHistory, _capture, SortIndex is 4 or 6);
        _rebuilding = true;
        try
        {
            ConnectionList.ItemsSource = rows;
            ConnectionList.SelectedItem = rows.FirstOrDefault(row => row.Key == _selected);
        }
        finally { _rebuilding = false; }
        var frame = _capture?.Connections;
        var available = frame?.Available == true;
        var prefix = frame?.PartiallyAvailable == true ? "≈ " : "";
        SummaryChanged?.Invoke(available ? UiText.Format("{0}TCP {1} · UDP {2}", prefix,
            frame!.Connections.Count(endpoint => endpoint.Protocol == TransportProtocol.Tcp), frame.Connections.Count(endpoint => endpoint.Protocol == TransportProtocol.Udp)) : "TCP — · UDP —");
        var trafficStatus = _capture?.Network is not { } network ? UiText.Get("Per-app traffic is off or was not observed for this capture.") :
            network.Quality.HasFlag(ProcessNetworkQuality.Unavailable) ? UiText.Get("Traffic collection is unavailable; retained totals are partial. Retrying…") :
            network.Quality.HasFlag(ProcessNetworkQuality.WarmingUp) ? UiText.Get("Traffic rates are warming up. Observed totals may be incomplete.") :
            UiText.Get("Observed TCP/UDP/QUIC traffic, including loopback; coverage is incomplete.");
        ConnectionStatus.Text = trafficStatus + " " +
            (!available ? UiText.Get(_historical ? "No connection observation is retained for this moment." : "Connection enumeration unavailable; retrying…")
            : !_historical && !Fresh ? UiText.Get("Connection readings are stale; waiting for a fresh sample.")
            : frame!.PartiallyAvailable ? UiText.Get("Partial coverage: some process descriptors or sockets could not be read.") : "");
        ToolTip.SetTip(ConnectionStatus, SummaryDetails);
        if (TrafficSeconds > 0 && _all.Select(row => row.TrafficRetainedSeconds).FirstOrDefault(span => span is not null) is { } retained)
            ConnectionStatus.Text += " " + UiText.Format("Retained span: {0:F0}s / {1}s requested.", retained, TrafficSeconds);
        ConnectionEmpty.IsVisible = rows.Length == 0;
        ConnectionEmpty.Text = UiText.Get(!available ? "Connection observations unavailable" : _all.Length == 0 ? "No observed TCP/UDP endpoints" : "No matching connections");
        foreach (var (header, label, index) in new[] { (ConnectionNameHeader, "App / process", 2), (ConnectionTcpHeader, "TCP", 0), (ConnectionUdpHeader, "UDP", 1),
            (ConnectionReceiveHeader, "Receive/s", 3), (ConnectionSendHeader, "Send/s", 4),
            (ConnectionReceivedHeader, "Received", 5), (ConnectionSentHeader, "Sent", 6) })
        {
            header.Content = UiText.Get(label) + (SortIndex == index ? _ascending ? " ▴" : " ▾" : "");
            header.Classes.Set("sorted", SortIndex == index);
            Avalonia.Automation.AutomationProperties.SetName(header, UiText.Get("Sort connections") + ": " + header.Content);
        }
        ConnectionHistoryHeader.Text = UiText.Get(SortIndex is 4 or 6 ? "Send history" : "Receive history");
        ToolTip.SetTip(ConnectionHistoryHeader, UiText.Get("Last 30 seconds of observed traffic rates. Missing intervals remain gaps."));
        UpdateSelection();
    }
    private void UpdateSelection()
    {
        var row = Selection;
        ConnectionSelectionName.Text = row?.Name ?? UiText.Get("Select an app");
        ConnectionSelectionPath.Text = row?.Description ?? "";
        ToolTip.SetTip(ConnectionSelectionPath, row?.Description);
        ConnectionProperties.IsEnabled = CopyConnection.IsEnabled = row is not null;
        ConnectionShowProcesses.IsEnabled = Fresh && row is not null && ConnectionsPresentation.NavigationTarget(row, _live) is not null;
    }
    private void OnHeaderClick(object? sender, RoutedEventArgs args)
    {
        if (sender is not Button { Tag: string tag } || !int.TryParse(tag, out var sort)) return;
        var ascending = SortIndex == sort ? !_ascending : sort == 2;
        _restoring = true;
        try { SortIndex = sort; _ascending = ascending; }
        finally { _restoring = false; }
        Rebuild();
    }
    private void OnPinClick(object? sender, RoutedEventArgs args)
    {
        if (sender is not Button { DataContext: ConnectionRow row } || !row.CanPin) return;
        _pins = _pins.Contains(row.Path, StringComparer.Ordinal) ? _pins.Where(path => path != row.Path).ToArray()
            : _pins.Length < 256 ? [.. _pins, row.Path] : _pins;
        Rebuild(); args.Handled = true;
    }
    private async Task Properties(ConnectionRow row, ConnectionCapture capture, bool historical)
    {
        if (TopLevel.GetTopLevel(this) is Window window)
            await new ProcessDialog("Connection properties", ConnectionsPresentation.Details(row, capture, historical)).ShowDialog<bool>(window);
    }
    private async Task Copy(ConnectionRow row, ConnectionCapture capture, bool historical)
    {
        if (TopLevel.GetTopLevel(this)?.Clipboard is not { } clipboard) return;
        try { await clipboard.SetTextAsync(ConnectionsPresentation.Details(row, capture, historical)); }
        catch (Exception ex) when (ex is IOException or InvalidOperationException) { ConnectionStatus.Text = UiText.Format("Copy failed: {0}", ex.Message); }
    }
    private void Navigate(ConnectionRow row)
    {
        if (Fresh && ConnectionsPresentation.NavigationTarget(row, _live) is { } process) ProcessRequested?.Invoke(process);
        else ConnectionStatus.Text = UiText.Get("This process is no longer current. Wait for a fresh connection observation.");
    }
    private void OnContextRequested(object? sender, ContextRequestedEventArgs args)
    {
        if (sender is not Control { DataContext: ConnectionRow row } target || _capture is not { } capture) return;
        _selected = row.Key; Rebuild();
        var historical = _historical;
        var history = _trafficHistory.ToArray();
        var menu = new ContextMenu { ItemsSource = new[]
        {
            TableInteractions.Item("Properties", "Info", () => Properties(row, capture, historical)),
            TableInteractions.Item("Copy details", "Copy", () => Copy(row, capture, historical)),
            TableInteractions.Item("Copy traffic history", "Copy", () => CopyHistory(RowHistoryText.Traffic(row, capture, history)),
                capture.Network is not null && history.Any(item => item.Network?.ObservationSessionId == capture.Network.ObservationSessionId)),
            TableInteractions.Item("Show in Processes", "Process", () => { Navigate(row); return Task.CompletedTask; }, Fresh && ConnectionsPresentation.NavigationTarget(row, _live) is not null)
        } };
        target.ContextMenu = menu; menu.Open(target); args.Handled = true;
    }
}

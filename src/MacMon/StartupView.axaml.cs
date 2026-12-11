using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Input.Platform;

namespace MacMon;

public sealed partial class StartupView : UserControl
{
    private readonly Func<Task<StartupSnapshot>> _read;
    private StartupSnapshot? _snapshot;
    private Task? _refresh;
    private int _sort;
    private bool _ascending = true;
    private bool _stopped;
    public event Action<string>? SummaryChanged;
    public StartupView() : this(() => Task.Run(StartupInventory.Read)) { }
    public StartupView(Func<Task<StartupSnapshot>> read)
    {
        _read = read;
        InitializeComponent();
        RowLimitChoice.Populate(StartupLimit);
        StartupLimit.SelectedIndex = Array.IndexOf(TablePresentation.Limits, 0);
        TableInteractions.AddSearchClear(StartupSearch);
        StartupSearch.TextChanged += (_, _) => Rebuild();
        StartupFilter.SelectionChanged += (_, _) => Rebuild();
        StartupLimit.SelectionChanged += (_, _) => Rebuild();
        StartupApple.IsCheckedChanged += (_, _) => Rebuild();
        StartupList.SelectionChanged += (_, _) => UpdateSelection();
        RefreshStartup.Click += async (_, _) => await Refresh();
        LoginSettings.Click += (_, _) => MacDesktopIntegration.OpenLoginSettings();
        StartupProperties.Click += async (_, _) =>
        {
            if (StartupList.SelectedItem is StartupItem item && TopLevel.GetTopLevel(this) is Window owner)
                await new ProcessDialog("Startup item details", item.Details + "\n\n" + StartupCoverage.Text).ShowDialog<bool>(owner);
        };
        CopyStartup.Click += async (_, _) =>
        {
            if (StartupList.SelectedItem is not StartupItem item || TopLevel.GetTopLevel(this)?.Clipboard is not { } clipboard) return;
            try { await clipboard.SetTextAsync(item.Details); }
            catch (Exception ex) when (ex is IOException or InvalidOperationException)
            { StartupStatus.Text = UiText.Interpolate($"Copy failed: {ex.Message}"); }
        };
        RevealStartup.Click += (_, _) => RevealSelected();
    }
    private void RevealSelected()
    {
        if (StartupList.SelectedItem is not StartupItem { Path: { Length: > 0 } path }) return;
        if (!File.Exists(path) && !Directory.Exists(path)) return;
        RevealPath(path);
    }
    private void RevealPath(string path)
    {
        try
        {
            var start = new ProcessStartInfo("/usr/bin/open") { UseShellExecute = false };
            start.ArgumentList.Add("-R"); start.ArgumentList.Add(path);
            using var process = Process.Start(start);
        }
        catch (Exception ex) when (ex is IOException or System.ComponentModel.Win32Exception)
        { StartupStatus.Text = UiText.Get("Could not reveal this item in Finder."); }
    }

    public void SetActive(bool active)
    {
        if (active && !_stopped && (_snapshot is null || DateTimeOffset.Now - _snapshot.ObservedAt > TimeSpan.FromSeconds(30))) _ = Refresh();
        else if (active) Rebuild();
    }
    public Task Refresh() => _stopped ? Task.CompletedTask : _refresh is { IsCompleted: false } ? _refresh : _refresh = Read();
    private async Task Read()
    {
        RefreshStartup.IsEnabled = false;
        StartupStatus.Text = UiText.Get("Reading startup items…");
        try
        {
            var snapshot = await _read();
            if (_stopped) return;
            // Do not keep a previous successful list looking current after a failed read.
            _snapshot = snapshot;
            Rebuild();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        { _snapshot = new([], [], DateTimeOffset.Now, "Startup inventory unavailable."); Rebuild(); }
        finally { RefreshStartup.IsEnabled = true; }
    }
    public async Task Stop() { _stopped = true; if (_refresh is { } task) await task; }
    public void RefreshPresentation() => Rebuild();
    private void Rebuild()
    {
        Button[] headers = [StartupNameHeader, StartupTypeHeader, StartupScopeHeader, StartupStateHeader];
        string[] labels = ["Name", "Type", "Scope", "Configuration"];
        for (var index = 0; index < headers.Length; index++)
        {
            headers[index].Content = UiText.Get(labels[index]) + (_sort == index ? _ascending ? " ▴" : " ▾" : "");
            headers[index].Classes.Set("sorted", _sort == index);
        }
        var selected = StartupList.SelectedItem as StartupItem;
        var all = StartupInventory.Filter(_snapshot, StartupSearch.Text ?? "", StartupFilter.SelectedIndex,
            StartupApple.IsChecked == true, _sort, _ascending, 0);
        var limit = (StartupLimit.SelectedItem as RowLimitChoice)?.Count ?? 0;
        var rows = limit > 0 ? all.Take(limit).ToArray() : all;
        StartupList.ItemsSource = rows;
        StartupList.SelectedItem = rows.FirstOrDefault(row => row == selected);
        StartupEmpty.Text = _snapshot?.Error is { } error ? UiText.Get(error) : UiText.Get("No matching startup items.");
        StartupEmpty.IsVisible = rows.Length == 0;
        StartupStatus.Text = _snapshot is null ? "" : _snapshot.Error is { } failure ? UiText.Get(failure) :
            UiText.Interpolate($"Read at {_snapshot.ObservedAt.LocalDateTime:t} · {_snapshot.Warnings.Length} unreadable or limited sources");
        ToolTip.SetTip(StartupStatus, _snapshot is null ? null : string.Join("\n", _snapshot.Warnings));
        SummaryChanged?.Invoke(UiText.Interpolate($"{rows.Length} of {all.Length} startup items"));
        UpdateSelection();
    }
    private void UpdateSelection()
    {
        var item = StartupList.SelectedItem as StartupItem;
        StartupSelection.Text = item?.DisplayName ?? UiText.Get("Select a startup item");
        ToolTip.SetTip(StartupSelection, item?.Details);
        StartupProperties.IsEnabled = CopyStartup.IsEnabled = item is not null;
        RevealStartup.IsEnabled = item is { Path.Length: > 0 } && (File.Exists(item.Path) || Directory.Exists(item.Path));
    }
    private void OnHeaderClick(object? sender, RoutedEventArgs args)
    {
        if (sender is not Button { Tag: string text } || !int.TryParse(text, out var index)) return;
        _ascending = _sort != index || !_ascending; _sort = index;
        Rebuild();
    }
}

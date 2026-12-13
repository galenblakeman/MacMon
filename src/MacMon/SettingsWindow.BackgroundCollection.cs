using Avalonia.Threading;
using MacMon.Runtime;

namespace MacMon;

public sealed partial class SettingsWindow
{
    private IBackgroundCollectionService _background = null!;
    private bool _backgroundEnabled, _backgroundBusy;
    private DispatcherTimer? _backgroundPoll;
    private string? _backgroundOperationError;
    private int _backgroundRevision;
    private void InitializeBackground(IBackgroundCollectionService? service)
    {
        _background = service ?? new BackgroundCollectionService();
        _backgroundEnabled = _background.Status is LoginItemStatus.Enabled or LoginItemStatus.RequiresApproval;
        BackgroundEnabled.IsChecked = _backgroundEnabled;
        BackgroundSystemSettings.Click += (_, _) => _background.OpenSettings();
        BackgroundRetry.Click += async (_, _) => await BackgroundOperation(async () =>
        {
            var error = await _background.SetEnabledAsync(false);
            return error ?? await _background.SetEnabledAsync(true);
        });
        BackgroundClear.Click += async (_, _) =>
        {
            if (await ConfirmChange("Clear background history…", "Delete all saved background history? This cannot be undone."))
                await BackgroundOperation(_background.ClearAsync);
        };
        BackgroundRemove.Click += async (_, _) =>
        {
            if (!await ConfirmChange("Remove background collection…", "Stop and unregister background collection? Saved history is retained.")) return;
            await BackgroundOperation(_background.RemoveAsync, preservePending: false);
            if (_background.Status == LoginItemStatus.NotRegistered &&
                await ConfirmChange("Clear background history…", "Delete all saved background history? This cannot be undone."))
                await BackgroundOperation(_background.ClearAsync);
        };
        Opened += async (_, _) =>
        {
            await RefreshBackground();
            _backgroundPoll = new DispatcherTimer(TimeSpan.FromSeconds(4), DispatcherPriority.Background,
                async (_, _) => { if (!_backgroundBusy) await RefreshBackground(); });
            _backgroundPoll.Start();
        };
        Closed += (_, _) => _backgroundPoll?.Stop();
        _ = RefreshBackground();
    }
    private async Task RefreshBackground()
    {
        var revision = ++_backgroundRevision;
        var registration = _background.Status;
        var health = await _background.ReadHealthAsync();
        if (revision != _backgroundRevision) return;
        var enabled = registration == LoginItemStatus.Enabled;
        var fresh = health is not null && DateTimeOffset.UtcNow - health.HeartbeatUtc is { TotalSeconds: >= -5 and <= 20 } &&
            health.LastReadingUtc is { } reading && DateTimeOffset.UtcNow - reading is { TotalSeconds: >= -5 and <= 20 };
        BackgroundNavigationStatus.Text = UiText.Get(registration == LoginItemStatus.NotRegistered ? "Off" : enabled && fresh ? "On" : "Unavailable");
        BackgroundStatus.Text = UiText.Get(registration switch
        {
            LoginItemStatus.NotRegistered => "Off",
            LoginItemStatus.RequiresApproval => "Approval required. Allow MacMon in Login Items in System Settings.",
            LoginItemStatus.Enabled => fresh ? "Collecting" : health is null ? "Starting or unavailable" : "Background readings are stale.",
            LoginItemStatus.NotFound => "Background collector not found. Repair the installed MacMon app.",
            _ => "Available in the packaged MacMon app."
        });
        BackgroundReading.Text = health?.LastReadingUtc?.ToLocalTime().ToString("G") ?? UiText.Get("No retained observations");
        BackgroundCheckpoint.Text = health?.RecentCommitUtc?.ToLocalTime().ToString("G") ?? UiText.Get("No retained observations");
        BackgroundMetrics.Text = health is null ? "" : string.Join(" · ", health.AvailableMetrics.Select(metric => UiText.Get(metric switch
            { "cpu" => "CPU", "memory" => "Memory", "disk" => "Disk", "network" => "Network", "gpu" => "GPU", _ => "Unavailable" })));
        BackgroundError.Text = health is { RecentFailed: true } or { TrendFailed: true }
            ? UiText.Get("Background history could not be saved. Check available disk space and permissions.")
            : _backgroundOperationError is { } operationError ? UiText.Get(operationError) : "";
        BackgroundSystemSettings.IsVisible = registration is LoginItemStatus.RequiresApproval or LoginItemStatus.NotFound;
        BackgroundEnabled.IsEnabled = !_backgroundBusy && registration != LoginItemStatus.Unavailable;
        BackgroundRetry.IsVisible = !fresh && registration is LoginItemStatus.Enabled or LoginItemStatus.NotFound;
        BackgroundRetry.IsEnabled = !_backgroundBusy;
        BackgroundClear.IsEnabled = BackgroundRemove.IsEnabled = !_backgroundBusy && registration != LoginItemStatus.Unavailable;
    }
    private async Task BackgroundOperation(Func<Task<string?>> operation, bool preservePending = true)
    {
        if (_backgroundBusy || _saving) return;
        var pending = BackgroundEnabled.IsChecked == true;
        var changed = pending != _backgroundEnabled;
        _backgroundBusy = true;
        try
        {
            var error = await operation();
            _backgroundOperationError = error;
            _backgroundEnabled = _background.Status is LoginItemStatus.Enabled or LoginItemStatus.RequiresApproval;
            BackgroundEnabled.IsChecked = preservePending && changed ? pending : _backgroundEnabled;
            await RefreshBackground();
            if (error is not null) BackgroundError.Text = UiText.Get(error);
        }
        finally { _backgroundBusy = false; await RefreshBackground(); }
    }
    private async Task<bool> SaveBackground()
    {
        if (BackgroundEnabled.IsChecked == _backgroundEnabled) return true;
        var error = await _background.SetEnabledAsync(BackgroundEnabled.IsChecked == true);
        _backgroundOperationError = error;
        _backgroundEnabled = _background.Status is LoginItemStatus.Enabled or LoginItemStatus.RequiresApproval;
        await RefreshBackground();
        if (error is null && _background.Status != LoginItemStatus.RequiresApproval) return true;
        Sections.SelectedIndex = SettingsSection.BackgroundCollection;
        BackgroundError.Text = UiText.Get(error ?? "Approval required. Allow MacMon in Login Items in System Settings.");
        return false;
    }
}

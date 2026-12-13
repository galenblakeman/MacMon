using MacMon.Runtime;

namespace MacMon;

public sealed partial class HistoryWindow
{
    private readonly MacBackgroundHistory _backgroundHistory = new();
    private int _trendSourceRevision;
    private void InitializeBackgroundTrends()
    {
        TrendSource.ItemsSource = new[] { UiText.Get("MacMon session history"), UiText.Get("Background history") };
        TrendSource.SelectedIndex = 0;
        TrendSource.SelectionChanged += async (_, _) =>
        {
            _trendSourceRevision++;
            if (TrendSource.SelectedIndex == 1) await RefreshBackgroundTrends();
            else
            {
                var current = _reload?.Invoke();
                Trends.Update(current?.Trends, current?.Notice, _fahrenheit);
                TrendSourceNotice.Text = UiText.Get("MacMon session history");
            }
        };
        if (new BackgroundCollectionService().Status == LoginItemStatus.Enabled) TrendSource.SelectedIndex = 1;
    }
    private async Task RefreshBackgroundTrends()
    {
        var revision = _trendSourceRevision;
        var generation = _backgroundHistory.Generation;
        var snapshot = await _backgroundHistory.ReadTrendsAsync();
        var health = await _backgroundHistory.ReadHealthAsync();
        if (_closed || TrendSource.SelectedIndex != 1 || revision != _trendSourceRevision || generation != _backgroundHistory.Generation) return;
        Trends.Update(snapshot, snapshot is null ? UiText.Get("Background history unavailable.") : null, _fahrenheit);
        TrendSourceNotice.Text = UiText.Get("This account · resources for this Mac") +
            (health?.TrendCommitUtc is { } time ? " · " + time.ToLocalTime().ToString("G") : "");
    }
}

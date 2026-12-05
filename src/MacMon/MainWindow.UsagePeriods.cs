using MonCore.Monitoring;
using Avalonia.Controls.Templates;

namespace MacMon;

public sealed partial class MainWindow
{
    private readonly LongTermHistory _archives;
    private UsagePeriod? _usagePeriod;

    private void InitializeUsagePeriods()
    {
        UsageScope.ItemsSource = new[] { "Session", "Day", "7 days" };
        UsageScope.ItemTemplate = new FuncDataTemplate<string>((text, _) => text is null ? null : UiText.Label(text));
        UsageScope.SelectedIndex = 0;
        UsageDate.SelectedDate = DateTime.Today;
        UsageScope.SelectionChanged += (_, _) => { UsageDate.IsVisible = UsageScope.SelectedIndex > 0; UpdateUsage(); };
        UsageDate.SelectedDateChanged += (_, _) => UpdateUsage();
    }

    private UsagePeriod? SelectedUsagePeriod()
    {
        if (UsageScope.SelectedIndex > 0)
        {
            if (_archives.Usage is not { } archive) { UsageCoverage.Text = _archives.UsageNotice; return null; }
            var last = UsageDate.SelectedDate is { } date ? DateOnly.FromDateTime(date) : archive.CalendarDate(DateTimeOffset.Now);
            // Calendar boundary years cannot represent a full local day in every time zone.
            if (last.Year is < 2 or > 9998)
            { UsageCoverage.Text = UiText.Get("Usage unavailable for this historical range."); return null; }
            var first = UsageScope.SelectedIndex == 2 ? last.AddDays(-6) : last;
            var result = archive.Query(first, last);
            UsageCoverage.Text = UiText.Format("{0:N0} seconds observed · {1}", result.ObservedSeconds, archive.TimeZoneId);
            return result.Period;
        }
        if (_inspection.IsHistorical)
        {
            var end = TrailHistory().LastOrDefault();
            var period = end is null ? null : _session.UsageHistory?.Query(end, RangeSeconds);
            UsageCoverage.Text = period is null ? UiText.Get("Usage unavailable for this historical range.") :
                UiText.Get(period.Complete ? "Selected range · observed intervals" : "Selected range · incomplete coverage");
            return period;
        }
        UsageCoverage.Text = UiText.Get("Live session · observed intervals");
        var ledger = _session.Usage;
        return new(ledger.Apps.ToArray(), ledger.MachineBusyTicks, ledger.NotAttributedCpuTicks, ledger.Since,
            _session.Latest?.Timestamp ?? ledger.Since, false);
    }
}

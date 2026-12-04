using System.Globalization;
using MonCore.Monitoring;

namespace MacMon;

public enum UsageSort { Cpu, DiskIo, LastActive, Name, BusyShare, Processes }

public sealed record UsageRow(AppUsage App, long MachineBusyTicks)
{
    public Avalonia.Media.IImage Icon => ApplicationIcons.For(App.ImagePath);
    public DateTimeOffset? LatestObservation { get; init; }
    public string Name => App.Name;
    public string Cpu => UsageAttribution.Duration(App.CpuTicks);
    public string Share => MachineBusyTicks > 0 ? $"{100d * App.CpuTicks / MachineBusyTicks:F1}%" : "—";
    public string DiskIo => TableUnits.IoTotal(App.IoBytes);
    public string Processes => $"{App.Lifetimes} ({App.Running})";
    public string LastActive
    {
        get
        {
            if (App.LastActive is not { } active) return "—";
            if (LatestObservation is { } now && (now - active.Timestamp).TotalSeconds is >= 0 and <= 5) return UiText.Get("now");
            var local = active.Timestamp.ToLocalTime();
            return local.ToString(local.Date == DateTimeOffset.Now.Date ? "T" : "g", CultureInfo.CurrentCulture);
        }
    }
    public string Path => App.ImagePath;
    public override string ToString() => UiText.Interpolate($"{Name}, CPU {Cpu}, I/O {DiskIo}, running/seen {Processes}");
}

public sealed record UsageAttribution(long CpuTicks, long MachineBusyTicks)
{
    public string Cpu => Duration(CpuTicks);
    public string Share => MachineBusyTicks > 0 ? $"{100d * CpuTicks / MachineBusyTicks:F1}%" : "—";
    public static string Duration(long ticks)
    {
        var span = TimeSpan.FromTicks(Math.Max(0, ticks));
        return $"{(long)span.TotalHours}:{span.Minutes:00}:{span.Seconds:00}";
    }
}

public static class UsagePresentation
{
    public static string Report(IEnumerable<UsageRow> rows, DateTimeOffset since, UsageAttribution? attribution = null)
    {
        static string Cell(string value) => value.Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ');
        return UiText.Interpolate($"MacMon session usage since {since:O}\n") +
            UiText.Get("App\tCPU time\tBusy share\tI/O\tSeen (running)\tLast active\tExecutable\n") +
            string.Join("\n", rows.Select(r => string.Join('\t', new[] { r.Name, r.Cpu, r.Share, r.DiskIo, r.Processes, r.LastActive, r.Path }.Select(Cell)))) + (attribution is null ? "" : $"\n{UiText.Get("Not attributed")}\t{attribution.Cpu}\t{attribution.Share}\t—\t—\t—\t—");
    }
    public static UsageRow[] Rows(UsageLedger ledger, string search, UsageSort sort, int limit = 0, bool appsOnly = false, bool ascending = false, DateTimeOffset? latest = null)
    {
        var matching = ledger.Apps.Where(app => (!appsOnly || TablePresentation.ApplicationBundle(app.ImagePath) is not null) &&
            (app.Name.Contains(search.Trim(), StringComparison.OrdinalIgnoreCase) || app.ImagePath.Contains(search.Trim(), StringComparison.OrdinalIgnoreCase)));
        var comparer = Comparer<AppUsage>.Create((a, b) =>
        {
            var compare = sort switch
            {
                UsageSort.Name => StringComparer.OrdinalIgnoreCase.Compare(a.Name, b.Name),
                UsageSort.DiskIo => a.IoBytes.CompareTo(b.IoBytes),
                UsageSort.LastActive => Nullable.Compare(a.LastActive?.Timestamp, b.LastActive?.Timestamp),
                UsageSort.Processes => a.Running != b.Running ? a.Running.CompareTo(b.Running) : a.Lifetimes.CompareTo(b.Lifetimes),
                _ => a.CpuTicks.CompareTo(b.CpuTicks)
            };
            return ascending ? compare : -compare;
        });
        var apps = matching.OrderBy(app => sort == UsageSort.LastActive && app.LastActive is null)
            .ThenBy(app => app, comparer).ThenBy(app => app.Key, StringComparer.Ordinal);
        var maximum = TablePresentation.NormalizeLimit(limit);
        return (maximum == 0 ? apps.AsEnumerable() : apps.Take(maximum)).Select(app => new UsageRow(app, ledger.MachineBusyTicks) { LatestObservation = latest }).ToArray();
    }
}

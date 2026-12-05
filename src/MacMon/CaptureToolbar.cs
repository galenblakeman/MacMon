using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Markup.Xaml.MarkupExtensions;
using MonCore.Monitoring;

namespace MacMon;

public static class CaptureToolbar
{
    public static void Update(Button button, bool enabled, int count)
    {
        button.IsVisible = enabled || count > 0;
        button.Content = UiText.Get("Auto captures");
        var status = count == 0 ? UiText.Get("No automatic captures") : UiText.Format("Automatic captures: {0}", count);
        ToolTip.SetTip(button, status);
        AutomationProperties.SetName(button, status);
    }

    public static ContextMenu CreateMenu(MacCaptureOptions options, IReadOnlyList<MacCaptureRecord> captures,
        DateTimeOffset latest, Action<MacCaptureRecord> select, Func<Task> openFolder, Func<Task> settings,
        Func<CaptureMetric, IBrush> brush)
    {
        var menu = new ContextMenu { Placement = PlacementMode.Bottom };
        menu.Bind(ContextMenu.BackgroundProperty, new DynamicResourceExtension("MacCardBrush"));
        menu.Bind(ContextMenu.ForegroundProperty, new DynamicResourceExtension("MacTextBrush"));
        var watching = options.Enabled
            ? string.Join(", ", options.Rules.Where(rule => rule.Enabled).Select(rule => MacCaptureReports.MetricLabel(rule.Metric)))
            : UiText.Get("off");
        menu.Items.Add(new MenuItem { Header = UiText.Format("Watching: {0}", watching), IsEnabled = false,
            FontWeight = FontWeight.SemiBold });
        if (captures.Count == 0)
            menu.Items.Add(new MenuItem { Header = UiText.Get("No captures in history yet"), IsEnabled = false });
        foreach (var record in captures.Reverse())
        {
            var timestamp = record.FiredAt ?? record.Peak.Timestamp;
            var age = latest - timestamp;
            if (age < TimeSpan.Zero) age = TimeSpan.Zero;
            var title = record.RuleLabel ?? (record.PeakValue is null ? record.Label : MacCaptureReports.MetricLabel(record.Metric));
            // Older report metadata has only a preformatted label; retain it without inventing a peak value.
            var detail = record.PeakValue is { } peak
                ? UiText.Format("{0:T} · peak {1} · {2} ago", timestamp.ToLocalTime(), PeakText(record.Metric, peak), UsageAttribution.Duration(age.Ticks))
                : UiText.Format("{0} · {1:F0} seconds ago", timestamp.ToLocalTime().ToString("T"), age.TotalSeconds);
            var line = new TextBlock { Text = detail, FontSize = 11 };
            line.Bind(TextBlock.ForegroundProperty, new DynamicResourceExtension("MacMutedBrush"));
            var item = new MenuItem
            {
                Header = new StackPanel { Children = { new TextBlock { Text = title }, line } },
                Icon = new Avalonia.Controls.Shapes.Path { Data = Geometry.Parse("M 0,0 L 10,0 L 5,8 Z"), Width = 10, Height = 8,
                    Stretch = Stretch.Fill, Fill = brush(record.Metric) }
            };
            AutomationProperties.SetName(item, $"{title}, {detail}");
            item.Click += (_, _) => select(record);
            menu.Items.Add(item);
        }
        menu.Items.Add(new Separator());
        menu.Items.Add(TableInteractions.Item(UiText.Format("Open reports folder ({0})", "…"), "Folder", openFolder));
        menu.Items.Add(TableInteractions.Item("Automatic capture settings…", "Settings", settings));
        return menu;
    }

    private static string PeakText(CaptureMetric metric, double peak)
    {
        var rule = new CaptureRuleSetting(metric, true, 1, 1);
        var unit = MacCaptureReports.Unit(metric);
        return $"{(rule.IsNetwork ? peak / 8 : peak):F1} {UiText.Get(unit)}";
    }
}

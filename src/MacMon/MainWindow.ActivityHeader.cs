using Avalonia.Controls;

namespace MacMon;

public sealed partial class MainWindow
{
    private (ComboBox Limit, TextBox Search)[] _activityControls = [];
    private TableToolbarLayout[] _activityToolbars = [];
    private void InitializeActivityHeader()
    {
        _activityControls = [(ProcessLimitBox, ProcessSearchBox),
            (JobsView.FindControl<ComboBox>("JobLimit")!, JobsView.FindControl<TextBox>("JobSearch")!),
            (ConnectionsPanel.FindControl<ComboBox>("ConnectionLimit")!, ConnectionsPanel.FindControl<TextBox>("ConnectionSearch")!),
            (UsageLimitBox, UsageSearch)];
        _activityToolbars = _activityControls.Select(pair => (TableToolbarLayout)pair.Search.Parent!).ToArray();
        if (ActivitySummary.Parent is Panel summaryParent) summaryParent.Children.Remove(ActivitySummary);
        foreach (var (limit, search) in _activityControls)
        {
            if (search.Parent is TableToolbarLayout toolbar) toolbar.ExtractHeader(limit, search);
            limit.Width = double.NaN; limit.MinWidth = 84; limit.Margin = new(0);
            search.Margin = new(0); search.MinWidth = 100;
        }
        DataTabs.SelectionChanged += (_, args) => { if (args.Source == DataTabs) UpdateActivityHeader(); };
        UpdateActivityHeader();
    }
    private void UpdateActivityHeader()
    {
        if (_activityControls.Length != 4) return;
        foreach (var toolbar in _activityToolbars) toolbar.SummaryHost.Content = null;
        ActivityLimitHost.Content = null; ActivitySearchHost.Content = null;
        var index = Math.Clamp(DataTabs.SelectedIndex, 0, 3);
        _activityToolbars[index].SummaryHost.Content = ActivitySummary;
        var controls = _activityControls[index];
        ActivityLimitHost.Content = controls.Limit; ActivitySearchHost.Content = controls.Search;
    }
}

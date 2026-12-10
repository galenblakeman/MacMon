using Avalonia.Controls;

namespace MacMon;

public sealed partial class MainWindow
{
    private (ComboBox Limit, TextBox Search)[] _activityControls = [];
    private TableToolbarLayout[] _activityToolbars = [];
    private bool _sharingActivityFilters;
    private void InitializeActivityHeader()
    {
        _activityControls = [(ProcessLimitBox, ProcessSearchBox),
            (JobsView.FindControl<ComboBox>("JobLimit")!, JobsView.FindControl<TextBox>("JobSearch")!),
            (ConnectionsPanel.FindControl<ComboBox>("ConnectionLimit")!, ConnectionsPanel.FindControl<TextBox>("ConnectionSearch")!),
            (UsageLimitBox, UsageSearch),
            (StartupPanel.FindControl<ComboBox>("StartupLimit")!, StartupPanel.FindControl<TextBox>("StartupSearch")!)];
        _activityToolbars = _activityControls.Select(pair => (TableToolbarLayout)pair.Search.Parent!).ToArray();
        if (ActivitySummary.Parent is Panel summaryParent) summaryParent.Children.Remove(ActivitySummary);
        foreach (var (limit, search) in _activityControls)
        {
            if (search.Parent is TableToolbarLayout toolbar) toolbar.ExtractHeader(limit, search);
            limit.Width = double.NaN; limit.MinWidth = 84; limit.Margin = new(0);
            search.Margin = new(0); search.MinWidth = 100;
            limit.SelectionChanged += (_, args) =>
            {
                if (args.Source == limit && limit.SelectedItem is RowLimitChoice choice) ShareActivityLimit(choice.Count);
            };
            search.PropertyChanged += (_, args) =>
            {
                if (args.Property == TextBox.TextProperty) ShareActivitySearch(search.Text ?? "");
            };
        }
        DataTabs.SelectionChanged += (_, args) => { if (args.Source == DataTabs) UpdateActivityHeader(); };
        ShareActivityLimit(SelectedLimit(ProcessLimitBox));
        ShareActivitySearch(ProcessSearchBox.Text ?? "");
        UpdateActivityHeader();
    }
    private void ShareActivityLimit(int count)
    {
        if (_sharingActivityFilters) return;
        _sharingActivityFilters = true;
        try
        {
            foreach (var (limit, _) in _activityControls)
                if (SelectedLimit(limit) != count || limit.SelectedIndex < 0)
                    limit.SelectedIndex = Array.IndexOf(TablePresentation.Limits, TablePresentation.NormalizeLimit(count));
        }
        finally { _sharingActivityFilters = false; }
    }
    private void ShareActivitySearch(string query)
    {
        if (_sharingActivityFilters) return;
        _sharingActivityFilters = true;
        try
        {
            foreach (var (_, search) in _activityControls)
                if ((search.Text ?? "") != query) search.Text = query;
        }
        finally { _sharingActivityFilters = false; }
    }

    private void UpdateActivityHeader()
    {
        if (_activityControls.Length != 5) return;
        foreach (var toolbar in _activityToolbars) toolbar.SummaryHost.Content = null;
        ActivityLimitHost.Content = null; ActivitySearchHost.Content = null;
        var index = Math.Clamp(DataTabs.SelectedIndex, 0, _activityControls.Length - 1);
        _activityToolbars[index].SummaryHost.MaxWidth = index == 2 ? 400 : 220;
        _activityToolbars[index].SummaryHost.Content = ActivitySummary;
        var controls = _activityControls[index];
        ActivityLimitHost.Content = controls.Limit; ActivitySearchHost.Content = controls.Search;
    }
}

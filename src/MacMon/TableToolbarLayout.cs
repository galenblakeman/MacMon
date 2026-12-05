using Avalonia;
using Avalonia.Controls;

namespace MacMon;

/// <summary>Ranking choices, expanding search, and right-anchored filters/actions.</summary>
public sealed class TableToolbarLayout : Grid
{
    private bool? _wide;
    private bool _headerExtracted;
    public ContentControl SummaryHost { get; } = new() { MaxWidth = 220, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center };
    public void ExtractHeader(ComboBox limit, TextBox search)
    {
        if (_headerExtracted) return;
        _headerExtracted = true;
        if (limit.Parent is Panel ranking)
        {
            ranking.Children.Remove(limit);
            if (ranking.Children.FirstOrDefault() is TextBlock sort) sort.Bind(TextBlock.TextProperty, UiText.Bind("Sort by"));
        }
        Children.Remove(search);
        ColumnDefinitions = new("Auto,Auto,*,Auto");
        Children.Add(SummaryHost);
        _wide = null;
    }
    public TableToolbarLayout()
    {
        ColumnDefinitions = new("Auto,*,Auto"); RowDefinitions = new("Auto,Auto");
    }
    protected override Size MeasureOverride(Size availableSize)
    {
        if (_headerExtracted)
        {
            Children[0].Measure(new(double.PositiveInfinity, double.PositiveInfinity));
            Children[1].Measure(new(double.PositiveInfinity, double.PositiveInfinity));
            SummaryHost.Measure(new(double.PositiveInfinity, double.PositiveInfinity));
            var wide = availableSize.Width >= Children[0].DesiredSize.Width + Children[1].DesiredSize.Width + Math.Max(180, SummaryHost.DesiredSize.Width);
            SetRow(Children[0], 0); SetColumn(Children[0], 0); SetColumnSpan(Children[0], 1);
            SetRow(Children[1], wide ? 0 : 1); SetColumn(Children[1], wide ? 1 : 0); SetColumnSpan(Children[1], wide ? 1 : 4);
            SetRow(SummaryHost, 0); SetColumn(SummaryHost, 3);
            return base.MeasureOverride(availableSize);
        }
        if (Children.Count == 3 && double.IsFinite(availableSize.Width))
        {
            var ranking = Children[0]; var search = Children[1]; var actions = Children[2];
            ranking.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            actions.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            var wide = availableSize.Width >= ranking.DesiredSize.Width + actions.DesiredSize.Width + search.MinWidth + search.Margin.Left + search.Margin.Right;
            if (_wide != wide)
            {
                _wide = wide;
                SetColumnSpan(ranking, wide ? 1 : 3);
                SetColumn(search, wide ? 1 : 0); SetColumnSpan(search, wide ? 1 : 2);
                SetRow(search, wide ? 0 : 1); SetColumn(actions, 2); SetRow(actions, wide ? 0 : 1);
            }
        }
        return base.MeasureOverride(availableSize);
    }
}

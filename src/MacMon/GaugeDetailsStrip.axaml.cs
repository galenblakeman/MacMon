using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;

namespace MacMon;

/// <summary>Three aligned live readings per gauge, with a draggable, snapping divider.</summary>
public sealed partial class GaugeDetailsStrip : UserControl
{
    public const double DividerHeight = 14;
    public const double ExpandedHeight = 72;
    public event Action<double, bool>? DetailsHeightRequested;
    private readonly List<(TextBlock Label, TextBlock Value)> _cells = [];
    private bool _secondDisk;
    private IPointer? _pointer;
    private double _startY, _startHeight;
    public double DetailsHeight
    {
        get => RowsViewport.Height;
        set
        {
            RowsViewport.Height = double.IsFinite(value) ? Math.Clamp(value, 0, ExpandedHeight) : 0;
            RowsViewport.IsVisible = RowsViewport.Height > 0;
        }
    }
    public GaugeDetailsStrip()
    {
        InitializeComponent();
        BuildColumns();
        Divider.PointerPressed += (_, e) =>
        {
            if (!e.GetCurrentPoint(Divider).Properties.IsLeftButtonPressed) return;
            Divider.Focus();
            _startHeight = DetailsHeight;
            _startY = e.GetPosition(TopLevel.GetTopLevel(this)).Y;
            _pointer = e.Pointer;
            e.Pointer.Capture(Divider);
            e.Handled = true;
        };
        Divider.PointerMoved += (_, e) =>
        {
            if (_pointer != e.Pointer) return;
            RequestHeight(_startHeight + e.GetPosition(TopLevel.GetTopLevel(this)).Y - _startY, false);
            e.Handled = true;
        };
        Divider.PointerReleased += (_, e) =>
        {
            if (_pointer != e.Pointer) return;
            _pointer = null;
            e.Pointer.Capture(null);
            Snap(DetailsHeight);
            e.Handled = true;
        };
        Divider.PointerCaptureLost += (_, _) =>
        {
            if (_pointer is null) return;
            _pointer = null;
            Snap(_startHeight);
        };
        Divider.KeyDown += (_, e) =>
        {
            var height = e.Key switch
            {
                Key.Up or Key.Home => 0,
                Key.Down or Key.End => ExpandedHeight,
                Key.Enter or Key.Space => DetailsHeight > 0 ? 0 : ExpandedHeight,
                _ => -1
            };
            if (height < 0) return;
            RequestHeight(height, true);
            e.Handled = true;
        };
    }
    internal void RequestHeight(double height, bool settled) => DetailsHeightRequested?.Invoke(Math.Clamp(height, 0, ExpandedHeight), settled);
    internal void Snap(double height) => RequestHeight(height >= ExpandedHeight / 2 ? ExpandedHeight : 0, true);
    public void SetSecondDiskVisible(bool visible)
    {
        if (_secondDisk == visible) return;
        _secondDisk = visible;
        BuildColumns();
    }
    private void BuildColumns()
    {
        Columns.Children.Clear(); _cells.Clear();
        Columns.Columns = _secondDisk ? 6 : 5;
        for (var column = 0; column < Columns.Columns; column++)
        {
            var rows = new StackPanel();
            for (var row = 0; row < 3; row++)
            {
                var label = new TextBlock { FontSize = 11, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center };
                label.MaxWidth = 76;
                label.Classes.Add("label");
                var value = new TextBlock { FontSize = 11, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right };
                var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 4, Height = 24 };
                Grid.SetColumn(value, 1); grid.Children.Add(label); grid.Children.Add(value); rows.Children.Add(grid);
                _cells.Add((label, value));
            }
            var border = new Border { Padding = new Thickness(5, 0), Child = rows, BorderThickness = new Thickness(0, 0, column == Columns.Columns - 1 ? 0 : 1, 0) };
            border.Bind(Border.BorderBrushProperty, this.GetResourceObservable("MacGridBrush"));
            Columns.Children.Add(border);
        }
    }
    public void Update(IReadOnlyList<ResourceDetailRow> readings)
    {
        for (var i = 0; i < _cells.Count; i++)
        {
            var reading = readings[i];
            var (label, value) = _cells[i];
            label.Text = UiText.Get(reading.Label); value.Text = reading.Value;
            ToolTip.SetTip(label, reading.Help ?? UiText.Get(reading.Label switch
            {
                "Processes" => "Enumerated processes", "System" => "System CPU", "Clock est." => "Clock estimate",
                "Capacity" => "Device capacity",
                "Shared" => "Used Memory", "Temp" => "Temperature", _ => reading.Label
            })); ToolTip.SetTip(value, reading.Help ?? value.Text);
            AutomationProperties.SetHelpText(value, reading.Help);
            AutomationProperties.SetName(value, $"{label.Text}: {value.Text}");
        }
    }
}

using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;
using MonCore.Monitoring;

namespace MacMon;

public sealed partial class PaletteEditor : Window
{
    private readonly List<TextBox> _fields = [];
    private readonly List<Border> _swatches = [];
    private readonly string _theme;
    private readonly bool _dark;
    private readonly string _temperature;
    private readonly Guid _id;
    public PaletteEditor() : this(new(Guid.NewGuid(), UiText.Get("Custom palette"), CustomChartPalette.From(["#73FF35", "#4285FF", "#FF773D", "#9B4DCA", "#00F0C8", "#FFD044", "#A18CFF"])), "Dark", true) { }
    internal PaletteEditor(NamedChartPalette entry, string theme, bool dark)
    {
        InitializeComponent(); _id = entry.Id; _temperature = entry.Colors.Temperature; _theme = theme; _dark = dark;
        PaletteName.Text = entry.Name;
        var labels = new[] { "CPU", "Memory", "Disk", "Network", "GPU", "Disk 2" };
        for (var i = 0; i < labels.Length; i++)
        {
            var row = new Grid { ColumnDefinitions = new("120,*,32"), ColumnSpacing = 10 };
            var label = new TextBlock { Text = UiText.Get(labels[i]), TextWrapping = TextWrapping.Wrap, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center };
            var field = new TextBox { Text = entry.Colors.Resources[i], MaxLength = 7, Name = "PaletteColor" + i };
            Avalonia.Automation.AutomationProperties.SetName(field, UiText.Get(labels[i]));
            var swatch = new Border { Width = 28, Height = 28, CornerRadius = new(3) };
            _fields.Add(field); _swatches.Add(swatch); Grid.SetColumn(field, 1); Grid.SetColumn(swatch, 2);
            row.Children.Add(label); row.Children.Add(field); row.Children.Add(swatch); ColorFields.Children.Add(row);
            field.TextChanged += (_, _) => Refresh();
        }
        PaletteName.TextChanged += (_, _) => Refresh();
        EditorScope.RequestedThemeVariant = dark ? ThemeVariant.Dark : ThemeVariant.Light;
        Appearance.SetThemeResources(EditorScope.Resources, theme, dark);
        var samples = Enumerable.Range(0, 60).Select(i => new MonitorSample(DateTimeOffset.Now.AddSeconds(i), 20 + i % 25, [], 0,
            MonotonicTimestamp: (i + 1L) * System.Diagnostics.Stopwatch.Frequency)
        { Resources = new() { TotalMemoryBytes = 100, UsedMemoryBytes = 45, ReceiveBytesPerSecond = 2048 + i * 100, SendBytesPerSecond = 1000,
            DiskReadBytesPerSecond = 4096, DiskWriteBytesPerSecond = i * 100, SecondaryDiskReadBytesPerSecond = 1024, GpuPercent = 30 } }).ToArray();
        EditorChart.Update(samples);
        UsePalette.Click += (_, _) => { if (Value is { } value) Close(value); };
        CancelPalette.Click += (_, _) => Close(); Refresh();
    }
    internal NamedChartPalette? Value => NamedChartPalette.NormalizeName(PaletteName.Text) is { } name && _fields.Count == 6 &&
        CustomChartPalette.From(_fields.Select(f => f.Text ?? "").Append(_temperature).ToArray()).Normalize() is { } colors ? new(_id, name, colors) : null;
    private void Refresh()
    {
        for (var i = 0; i < _fields.Count; i++) _swatches[i].Background = CustomChartPalette.IsHex(_fields[i].Text) ? new SolidColorBrush(Color.Parse(_fields[i].Text!)) : Brushes.Transparent;
        var value = Value; UsePalette.IsEnabled = value is not null;
        EditorStatus.Text = value is null ? UiText.Get("Enter a name and six valid #RRGGBB colors.") : UiText.Get("Palette changes apply when you save Preferences.");
        if (value is not null) Appearance.SetPaletteResources(EditorScope.Resources, value.Selection, _dark, _theme, value.Colors);
    }
}

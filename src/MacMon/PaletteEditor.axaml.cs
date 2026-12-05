using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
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
    private readonly Guid _id;
    private string[]? _beforeCopy;
    private readonly HashSet<string> _existingNames;
    private readonly List<TextBlock> _effectiveColors = [];
    public PaletteEditor() : this(new(Guid.NewGuid(), UiText.Get("Custom palette"), CustomChartPalette.From(["#73FF35", "#4285FF", "#FF773D", "#9B4DCA", "#00F0C8", "#FFD044", "#A18CFF"])), "Dark", true) { }
    internal PaletteEditor(NamedChartPalette entry, string theme, bool dark, IReadOnlyList<NamedChartPalette>? palettes = null)
    {
        InitializeComponent(); _id = entry.Id; _theme = theme; _dark = dark;
        _existingNames = (palettes ?? []).Where(p => p.Id != entry.Id).Select(p => p.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        PaletteName.Text = entry.Name;
        var labels = new[] { "CPU", "Memory", "Disk", "Network", "GPU", "Disk 2", "Temperature" };
        foreach (var i in new[] { 0, 1, 2, 5, 3, 4, 6 })
        {
            var row = new Grid { ColumnDefinitions = new("120,*,32"), ColumnSpacing = 10, RowDefinitions = new("Auto,Auto") };
            var label = new TextBlock { Text = UiText.Get(labels[i]), TextWrapping = TextWrapping.Wrap, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center };
            var field = new TextBox { Text = entry.Colors.Resources.Append(entry.Colors.Temperature).ToArray()[i], MaxLength = 7, Name = "PaletteColor" + i };
            Avalonia.Automation.AutomationProperties.SetName(field, UiText.Get(labels[i]));
            var swatch = new Border { Width = 28, Height = 28, CornerRadius = new(3) };
            field.Tag = i; _fields.Add(field); _swatches.Add(swatch); Grid.SetColumn(field, 1); Grid.SetColumn(swatch, 2);
            var picker = new Button { Content = swatch, Padding = new(2) };
            Avalonia.Automation.AutomationProperties.SetName(picker, UiText.Format("Choose {0} color", UiText.Get(labels[i])));
            Grid.SetColumn(picker, 2);
            picker.Click += (_, _) => OpenColorPicker(field, picker);
            row.Children.Add(label); row.Children.Add(field); row.Children.Add(picker);
            var effective = new TextBlock { Classes = { "label" }, TextWrapping = TextWrapping.Wrap, FontSize = 11 };
            Grid.SetRow(effective, 1); Grid.SetColumnSpan(effective, 3);
            row.Children.Add(effective); _effectiveColors.Add(effective); ColorFields.Children.Add(row);
            field.TextChanged += (_, _) => Refresh();
        }
        CopySource.ItemsSource = PaletteChoices.Create(palettes);
        CopySource.ItemTemplate = new FuncDataTemplate<string>((name, _) => name is null ? null : new TextBlock { Text = NamedChartPalette.Find(palettes, name)?.Name ?? UiText.Get(Appearance.PaletteLabel(name)) });
        CopySource.SelectedItem = "Classic";
        CopyPalette.Click += (_, _) =>
        {
            _beforeCopy = _fields.Select(f => f.Text ?? "").ToArray();
            var colors = NamedChartPalette.Find(palettes, CopySource.SelectedItem as string)?.Colors ?? WinMonAppearanceCatalog.Copy(CopySource.SelectedItem as string, !dark);
            var values = colors.Resources.Append(colors.Temperature).ToArray();
            foreach (var field in _fields) field.Text = values[(int)field.Tag!];
            UndoCopy.IsVisible = true;
        };
        UndoCopy.Click += (_, _) =>
        {
            if (_beforeCopy is null) return;
            for (var i = 0; i < _fields.Count; i++) _fields[i].Text = _beforeCopy[i];
            _beforeCopy = null; UndoCopy.IsVisible = false;
        };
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
    private static void OpenColorPicker(TextBox field, Button button)
    {
        var color = CustomChartPalette.IsHex(field.Text) ? Color.Parse(field.Text!) : Colors.White;
        var panel = new StackPanel { Spacing = 8, Width = 220 };
        Slider Channel(string label, byte value)
        {
            panel.Children.Add(new TextBlock { Text = label });
            var slider = new Slider { Minimum = 0, Maximum = 255, Value = value, TickFrequency = 1, IsSnapToTickEnabled = true };
            Avalonia.Automation.AutomationProperties.SetName(slider, label);
            panel.Children.Add(slider); return slider;
        }
        var red = Channel(UiText.Get("Red"), color.R);
        var green = Channel(UiText.Get("Green"), color.G);
        var blue = Channel(UiText.Get("Blue"), color.B);
        void Update() => field.Text = $"#{(byte)red.Value:X2}{(byte)green.Value:X2}{(byte)blue.Value:X2}";
        red.ValueChanged += (_, _) => Update(); green.ValueChanged += (_, _) => Update(); blue.ValueChanged += (_, _) => Update();
        var flyout = new Flyout { Content = panel };
        flyout.ShowAt(button);
    }

    internal NamedChartPalette? Value => NamedChartPalette.NormalizeName(PaletteName.Text) is { } name && !_existingNames.Contains(name) && _fields.Count == 7 &&
        CustomChartPalette.From(_fields.OrderBy(f => (int)f.Tag!).Select(f => f.Text ?? "").ToArray()).Normalize() is { } colors ? new(_id, name, colors) : null;
    private void Refresh()
    {
        for (var i = 0; i < _fields.Count; i++) _swatches[i].Background = CustomChartPalette.IsHex(_fields[i].Text) ? new SolidColorBrush(Color.Parse(_fields[i].Text!)) : Brushes.Transparent;
        var value = Value; UsePalette.IsEnabled = value is not null;
        EditorStatus.Text = _existingNames.Contains(PaletteName.Text?.Trim() ?? "") ? UiText.Get("A custom palette already has this name.") : value is null ? UiText.Get("Enter a name and seven valid #RRGGBB colors.") : UiText.Get("Palette changes apply when you save Preferences.");
        if (value is not null)
        {
            Appearance.SetPaletteResources(EditorScope.Resources, value.Selection, _dark, _theme, value.Colors);
            var strokes = Appearance.Colors(value.Selection, _dark, false, _theme, value.Colors).All;
            var labels = Appearance.Colors(value.Selection, _dark, true, _theme, value.Colors).All;
            int[] indices = [0, 1, 3, 2, 4, 5];
            for (var i = 0; i < _fields.Count; i++)
            {
                var channel = (int)_fields[i].Tag!;
                var original = Color.Parse(_fields[i].Text!);
                var stroke = channel == 6 ? Appearance.TemperatureColor(value.Selection, _dark, _theme, value.Colors) : strokes[indices[channel]];
                var label = channel == 6 ? stroke : labels[indices[channel]];
                _effectiveColors[i].Text = UiText.Format("Chart: {0} · Readout: {1}", stroke.ToString(), label.ToString());
                _effectiveColors[i].IsVisible = stroke != original || label != original;
            }
        }
        else foreach (var note in _effectiveColors) note.IsVisible = false;
    }
}

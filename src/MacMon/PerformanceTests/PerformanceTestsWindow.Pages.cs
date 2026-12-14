using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace MacMon.PerformanceTests;

public sealed partial class PerformanceTestsWindow
{
    private Panel _fieldTarget = null!;
    private TextBlock? _serverUsed;
    private TextBlock? _diskFreeSpace;

    private static TextBlock SectionHeading(string text) => new()
    { Text = UiText.Get(text), FontSize = 16, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap };
    private static TextBlock WrappedText(string text) => new() { Text = UiText.Get(text), TextWrapping = TextWrapping.Wrap };

    private void ConfigurePageLayout()
    {
        var cpu = _selected == PerformanceTestKind.CpuGpu;
        var stacked = Bounds.Width < 780;
        FooterLayout.ColumnDefinitions = new ColumnDefinitions(stacked ? "*" : "*,Auto");
        FooterLayout.RowDefinitions = new RowDefinitions(stacked ? "Auto,Auto" : "Auto");
        Grid.SetColumn(FooterActions, stacked ? 0 : 1); Grid.SetRow(FooterActions, stacked ? 1 : 0);
        FooterActions.MaxWidth = Math.Max(200, Bounds.Width - 40);
        RunTest.MaxWidth = CopyResult.MaxWidth = Math.Max(180, Bounds.Width - 48);
        ConfigurationLayout.ColumnDefinitions = new ColumnDefinitions(cpu && !stacked ? "280,*" : "*");
        ConfigurationLayout.RowDefinitions = new RowDefinitions(cpu && stacked ? "Auto,Auto" : "Auto");
        Grid.SetColumn(PreviewSection, cpu && !stacked ? 1 : 0);
        Grid.SetRow(PreviewSection, cpu && stacked ? 1 : 0);
        PreviewSection.Margin = new Thickness(0, stacked ? 12 : 0, 0, 0);
        PreviewSection.IsVisible = cpu;
        ConfigurationLayout.IsVisible = _selected != PerformanceTestKind.Memory;
        TargetContext.IsVisible = _selected == PerformanceTestKind.Disk;
        Context.IsVisible = _selected != PerformanceTestKind.Network;
        ChartHeading.Text = UiText.Get(_selected switch
        {
            PerformanceTestKind.Memory => "Bandwidth by pass",
            PerformanceTestKind.Disk or PerformanceTestKind.Network => "Throughput over time",
            _ => "Performance over time"
        });

    }

    private void AddWorkloadSegments(bool gpu, string selected)
    {
        _fieldTarget.Children.Add(UiText.Label("Workload"));
        var modes = new WrapPanel();
        foreach (var mode in gpu ? new[] { "Both", "CPU", "GPU" } : new[] { "CPU" })
        {
            var button = new RadioButton { Content = PerformancePresentation.Mode(mode), IsChecked = mode == selected,
                GroupName = "PerformanceWorkload", Margin = new Thickness(0, 0, 4, 4), Padding = new Thickness(10, 5) };
            button.Classes.Add("chip");
            button.IsCheckedChanged += (_, _) =>
            {
                if (button.IsChecked != true) return;
                Save(config => config with { Mode = mode }); BuildFields(); UpdateFooter(); ShowMeasurements();
            };
            modes.Children.Add(button);
        }
        _fieldTarget.Children.Add(modes);
    }

    private void ShowPageResults(PerformanceReading[] readings)
    {
        Results.Children.Clear();
        string Value(string name) => readings.FirstOrDefault(r => r.Name == name) is { } value ? $"{value.Value:G4} {value.Unit}" : "—";
        switch (_selected)
        {
            case PerformanceTestKind.CpuGpu:
                var grid = ResultGrid("*,*,*,*,1.4*");
                AddRow(grid, 0, ["", UiText.Get("Utilization"), UiText.Get("Temperature"), UiText.Get("Peak temperature"), UiText.Get("Throughput")], true);
                var config = _coordinator.Active?.Kind == _selected ? _coordinator.Active : _reports.GetValueOrDefault(_selected)?.Configuration ?? _configurations[_selected];
                var row = 1;
                if (config.Mode != "GPU") AddRow(grid, row++, ["CPU", Value("CPU utilization"), Value("CPU temperature"), Peak("CPU"), Value("CPU iterations")]);
                if (config.Mode != "CPU")
                {
                    var phase = _coordinator.Active?.Kind == _selected
                        ? _updates[_selected].LastOrDefault(update => update.Phase is "Shader" or "Geometry" or "Texture")?.Phase : null;
                    var throughput = readings.Where(r => r.Name.StartsWith("GPU ", StringComparison.Ordinal) && r.Unit.StartsWith("M ", StringComparison.Ordinal))
                        .Where(r => phase is null || r.Name == GpuWorkloadPlan.Metric(Array.IndexOf(GpuWorkloadPlan.Names, phase))).ToArray();
                    var display = throughput.Length == 0 ? "—" : string.Join("\n", throughput.Select(r =>
                        (throughput.Length > 1 ? UiText.Get(r.Name) + ": " : "") + $"{r.Value:G4} {r.Unit}"));
                    AddRow(grid, row, ["GPU", Value("GPU utilization"), Value("GPU temperature"), Peak("GPU"), display]);
                }
                Results.Children.Add(ResultFrame(grid));
                break;
            case PerformanceTestKind.Memory:
                var memory = ResultGrid("*,Auto");
                var median = _updates[_selected].Count == 0 || _updates[_selected].Any(u => u.Phase == "Median");
                AddRow(memory, 0, [UiText.Get("Measurement"), UiText.Get(median ? "Median" : "Latest pass")], true);
                var labels = new[] { "Read", "Write", "Copy", "Latency" };
                for (var i = 0; i < labels.Length; i++) AddRow(memory, i + 1, [UiText.Get(labels[i]), Value(labels[i])]);
                Results.Children.Add(ResultFrame(memory));
                break;
            case PerformanceTestKind.Disk:
                Results.Children.Add(ResultBand([("Read", Value("Read")), ("Write", Value("Write"))]));
                break;
            case PerformanceTestKind.Network:
                var latency = readings.FirstOrDefault(r => r.Name is "HTTP latency" or "Transport RTT");
                Results.Children.Add(ResultBand([("Download", Value("Download")), ("Upload", Value("Upload")),
                    (latency?.Name ?? "Latency", latency is null ? "—" : $"{latency.Value:G4} {latency.Unit}")]));
                break;
        }
        string Peak(string device)
        {
            if (readings.Any(r => r.Name == "Peak " + device + " temperature")) return Value("Peak " + device + " temperature");
            var values = _updates[_selected].SelectMany(u => u.Readings).Where(r => r.Name == device + " temperature").Select(r => r.Value).ToArray();
            if (values.Length == 0) return "—";
            var max = values.Max(); return _fahrenheit() ? $"{max * 9 / 5 + 32:G4} °F" : $"{max:G4} °C";
        }
    }

    private static Grid ResultGrid(string columns) => new() { ColumnDefinitions = new ColumnDefinitions(columns) };
    private static Border ResultFrame(Control content)
    {
        var border = new Border { BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4), Child = content };
        border.Bind(Border.BorderBrushProperty, border.GetResourceObservable("MacGridBrush"));
        border.Bind(Border.BackgroundProperty, border.GetResourceObservable("MacCardBrush"));
        return border;
    }
    private static void AddRow(Grid grid, int row, string[] values, bool heading = false)
    {
        grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        for (var column = 0; column < values.Length; column++)
        {
            var text = new TextBlock { Text = values[column], TextWrapping = TextWrapping.Wrap,
                FontWeight = heading || column == 0 ? FontWeight.SemiBold : FontWeight.Normal,
                Margin = new Thickness(12, 9), HorizontalAlignment = column == 0 ? HorizontalAlignment.Left : HorizontalAlignment.Right };
            if (column == 0 && values[column] is "CPU" or "GPU")
                text.Bind(TextBlock.ForegroundProperty, text.GetResourceObservable(values[column] == "CPU" ? "CpuText" : "GpuText"));
            Grid.SetRow(text, row); Grid.SetColumn(text, column); grid.Children.Add(text);
        }
    }
    private static Border ResultBand((string Label, string Value)[] readings)
    {
        var grid = ResultGrid(string.Join(',', readings.Select(_ => "*")));
        for (var i = 0; i < readings.Length; i++)
        {
            var stack = new StackPanel { Spacing = 3, Margin = new Thickness(12, 10) };
            stack.Children.Add(WrappedText(readings[i].Label));
            stack.Children.Add(new TextBlock { Text = readings[i].Value, FontSize = 28, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap });
            var cell = new Border { BorderThickness = new Thickness(i == 0 ? 0 : 1, 0, 0, 0), Child = stack };
            cell.Bind(Border.BorderBrushProperty, cell.GetResourceObservable("MacGridBrush"));
            Grid.SetColumn(cell, i); grid.Children.Add(cell);
        }
        return ResultFrame(grid);
    }
}

using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using System.Runtime.InteropServices;

namespace MacMon.PerformanceTests;

public sealed partial class PerformanceTestsWindow
{
    private PerformancePreview? _preview;
    private PerformancePreview? _drawnPreview;
    private WriteableBitmap? _previewBitmap;
    private double?[]? _drawnCores;

    private void RefreshPreview()
    {
        if (_selected != PerformanceTestKind.CpuGpu) return;
        var config = _coordinator.Active?.Kind == _selected ? _coordinator.Active :
            _reports.GetValueOrDefault(_selected)?.Configuration ?? _configurations[_selected];
        var gpu = config.Mode != "CPU";
        PreviewHeading.Text = UiText.Get(gpu ? "GPU workload preview" : "Logical processors");
        var hasImage = gpu && _preview?.Rgba is not null;
        var cores = _preview?.CpuCores;
        var hasCores = !gpu && cores is { Length: > 0 };
        GpuPreview.IsVisible = hasImage;
        CorePreviewScroll.IsVisible = hasCores;
        PreviewEmpty.IsVisible = !hasImage && !hasCores;
        PreviewEmpty.Text = _coordinator.Active?.Kind == _selected && _updates[_selected].Any(update => update.Seconds >= 1) ? UiText.Get("Unavailable") : UiText.Get(gpu ? "The preview starts with the GPU test." : "Processor activity appears during the CPU test.");
        PreviewPhase.Text = gpu && _preview is { } frame ? UiText.Get(frame.Phase) + " · " +
            UiText.Get(frame.Phase == "Geometry" ? "Completed Metal render output" : "Completed Metal scalar output · false color") : "";
        if (hasImage && !ReferenceEquals(_drawnPreview, _preview))
        {
            var bytes = Convert.FromBase64String(_preview!.Rgba!);
            _previewBitmap ??= new WriteableBitmap(new PixelSize(PerformancePreview.Width, PerformancePreview.Height),
                new Vector(96, 96), PixelFormat.Rgba8888, AlphaFormat.Opaque);
            using (var buffer = _previewBitmap.Lock())
                for (var row = 0; row < PerformancePreview.Height; row++)
                    Marshal.Copy(bytes, row * PerformancePreview.Width * 4, buffer.Address + row * buffer.RowBytes, PerformancePreview.Width * 4);
            GpuPreview.Source = _previewBitmap; GpuPreview.InvalidateVisual();
            _drawnPreview = _preview;
            AutomationProperties.SetHelpText(GpuPreview, PreviewPhase.Text);
        }
        if (hasCores && !ReferenceEquals(_drawnCores, cores))
        {
            CorePreview.Children.Clear();
            for (var index = 0; index < cores!.Length; index++)
            {
                var name = UiText.Format("CPU {0}", index + 1);
                var value = cores[index] is { } percent ? $"{percent:F0}%" : "—";
                var tile = new StackPanel { Width = 96, Spacing = 4, Margin = new Thickness(0, 0, 8, 8) };
                tile.Children.Add(new TextBlock { Text = name + "  " + value, FontSize = 12 });
                var bar = new ProgressBar { Minimum = 0, Maximum = 100, Value = cores[index] ?? 0, Height = 3 };
                bar.Bind(ProgressBar.ForegroundProperty, bar.GetResourceObservable("CpuStroke"));
                AutomationProperties.SetName(bar, name + " " + value);
                tile.Children.Add(bar); CorePreview.Children.Add(tile);
            }
            _drawnCores = cores;
        }
    }
}

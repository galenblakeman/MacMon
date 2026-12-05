using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.NUnit;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using MacMon;
using MonCore.MacOS;
using MonCore.Monitoring;
using NUnit.Framework;

namespace MonCore.MacOS.Tests;

public sealed class GaugeDetailsStripTests
{
    private static MonitorSample Sample() => new(DateTimeOffset.UtcNow, 24, [], 0, false, 1)
    {
        Resources = new()
        {
            CpuKernelPercent = 4, ProcessCount = 231, CpuClockMhz = 3200, CachedBytes = 2UL << 30,
            DiskName = "disk0", DiskReadBytesPerSecond = 1024, DiskWriteBytesPerSecond = 2048,
            DiskTotalBytes = 500UL << 30, SecondaryDiskName = "disk2", SecondaryDiskReadBytesPerSecond = 4096,
            SecondaryDiskTotalBytes = 1000UL << 30, NetworkName = "Wi-Fi adapter with a very long name",
            ReceiveBytesPerSecond = 512, SendBytesPerSecond = 256, GpuName = "Apple GPU with a very long device name",
            GpuSharedMemoryUsedBytes = 1UL << 30
        }
    };

    [Test]
    public void RowsUseMacMetricsAndSuppressMetadataUntilLive()
    {
        var memory = new MacMemorySnapshot(10UL << 30, 2UL << 30, 1UL << 30, "Normal");
        var rows = GaugeDetailReadings.Create(Sample(), memory, true, false, false);
        Assert.That(rows.Count, Is.EqualTo(18));
        Assert.That(rows[0].Value, Is.EqualTo("231"));
        Assert.That(rows[3].Value, Is.EqualTo(UiText.Get("Normal")));
        Assert.That(rows[6].Value, Is.EqualTo(ResourceGaugeHistory.Rate(1024)));
        Assert.That(rows[9].Value, Is.EqualTo(ResourceGaugeHistory.Rate(4096)));
        Assert.That(rows[15].Value, Is.EqualTo(ResourceDetails.Bytes(1UL << 30)));
        Assert.That(rows[16].Value, Is.EqualTo("—"));
        Assert.That(GaugeDetailReadings.Create(null, memory, true, true, false).All(row => row.Value == "—"), Is.True);
    }

    [Test]
    public void LegacyDiskAndInvalidReadingsDoNotInventDeviceValues()
    {
        var sample = Sample();
        sample = sample with { Resources = sample.Resources with {
            DiskName = "/System/Volumes/Data", DiskReadBytesPerSecond = null, DiskWriteBytesPerSecond = null,
            SecondaryDiskReadBytesPerSecond = 4096, SecondaryDiskWriteBytesPerSecond = 2048,
            CpuClockMhz = double.PositiveInfinity, CpuKernelPercent = double.NaN, ReceiveBytesPerSecond = -1 } };
        var rows = GaugeDetailReadings.Create(sample, null, true, false, false);
        Assert.That(rows[1].Value, Is.EqualTo("—"));
        Assert.That(rows[2].Value, Is.EqualTo("—"));
        Assert.That(rows[6].Value, Is.EqualTo(ResourceGaugeHistory.Rate(4096)));
        Assert.That(rows[7].Value, Is.EqualTo(ResourceGaugeHistory.Rate(2048)));
        Assert.That(rows.Skip(8).Take(5).All(row => row.Value == "—"), Is.True);
    }

    [Test]
    public void GpuTemperatureRespectsSensorPreferenceAndUnit()
    {
        const string json = """{"Status":"Monitoring","Cpu":{"Id":"cpu","Name":"CPU","Celsius":58},"Gpu":{"Id":"gpu","Name":"GPU","Celsius":52},"FanCount":0,"Fans":[]}""";
        var sample = Sample();
        sample = sample with { Resources = MacSensorReader.Parse(json, Guid.NewGuid(), System.Diagnostics.Stopwatch.GetTimestamp())
            .Apply(sample.Resources with { GpuId = "apple-gpu" }) };
        Assert.That(GaugeDetailReadings.Create(sample, null, false, true, false)[13].Value, Is.EqualTo("52 °C"));
        Assert.That(GaugeDetailReadings.Create(sample, null, false, true, true)[13].Value, Is.EqualTo("126 °F"));
        Assert.That(GaugeDetailReadings.Create(sample, null, false, false, false)[13].Value, Is.EqualTo("—"));
    }

    [Test]
    public void ExpandedCompactPlacementAccountsForExtraHeightAtScreenBottom()
    {
        var area = new DisplayArea(new(0, 25, 1920, 1055), 1, true);
        var placement = WindowPlacement.Recover(new(100, 950), new(800, 272), [area], true, 72)!;
        Assert.That(placement.ClientSize.Height, Is.EqualTo(WindowViewState.CompactHeight + 72));
        Assert.That(placement.Position.Y + placement.ClientSize.Height + 30, Is.LessThanOrEqualTo(area.WorkArea.Bottom));
    }

    [AvaloniaTest]
    public void PointerDragFollowsAndSnapsAndKeyboardToggles()
    {
        var strip = new GaugeDetailsStrip();
        strip.DetailsHeightRequested += (height, _) => strip.DetailsHeight = height;
        var window = new Window { Width = 800, Height = 200, Content = strip };
        try
        {
            window.Show(); Dispatcher.UIThread.RunJobs();
            Drag(24, 0); Drag(50, 72); Drag(-20, 72); Drag(-50, 0);
            var divider = strip.FindControl<Border>("Divider")!;
            divider.Focus();
            foreach (var (key, height) in new[] { (Key.Down, 72), (Key.Up, 0), (Key.End, 72), (Key.Home, 0), (Key.Enter, 72), (Key.Space, 0) })
            {
                window.KeyPress(key, RawInputModifiers.None, PhysicalKey.None, null);
                window.KeyRelease(key, RawInputModifiers.None, PhysicalKey.None, null);
                Dispatcher.UIThread.RunJobs();
                Assert.That(strip.DetailsHeight, Is.EqualTo(height));
            }
        }
        finally { window.Close(); }
        void Drag(double delta, double expected)
        {
            var divider = strip.FindControl<Border>("Divider")!;
            var start = divider.TranslatePoint(new Point(200, 7), window)!.Value;
            window.MouseDown(start, MouseButton.Left);
            window.MouseMove(start + new Vector(0, delta)); Dispatcher.UIThread.RunJobs();
            Assert.That(strip.DetailsHeight, Is.EqualTo(Math.Clamp((delta < 0 ? 72 : 0) + delta, 0, 72)));
            window.MouseUp(start + new Vector(0, delta), MouseButton.Left); Dispatcher.UIThread.RunJobs();
            Assert.That(strip.DetailsHeight, Is.EqualTo(expected));
        }
    }

    [AvaloniaTest]
    public void FullAndCompactShareHeightAndKeepFullDimensions()
    {
        var main = new MainWindow();
        foreach (var name in new[] { "_preferencesWritable", "_historyWritable" })
            typeof(MainWindow).GetField(name, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.SetValue(main, false);
        try
        {
            main.Show(); Dispatcher.UIThread.RunJobs();
            main.ExecuteDesktopMenu(DesktopMenuAction.Full, false); Dispatcher.UIThread.RunJobs();
            main.Width = 1000; main.Height = 900; Dispatcher.UIThread.RunJobs();
            var full = main.FindControl<GaugeDetailsStrip>("FullGaugeDetails")!;
            var compact = main.FindControl<CompactView>("CompactPanel")!.DetailsStrip;
            Assert.That(full.DetailsHeight, Is.Zero);
            full.RequestHeight(72, true); Dispatcher.UIThread.RunJobs();
            main.ExecuteDesktopMenu(DesktopMenuAction.Compact, false); Dispatcher.UIThread.RunJobs();
            Assert.That(compact.DetailsHeight, Is.EqualTo(72));
            Assert.That(main.ClientSize.Height, Is.EqualTo(WindowViewState.CompactHeight + 72));
            compact.RequestHeight(25, false); Dispatcher.UIThread.RunJobs();
            Assert.That(main.ClientSize.Height, Is.EqualTo(WindowViewState.CompactHeight + 25));
            compact.Snap(25); Dispatcher.UIThread.RunJobs();
            Assert.That(full.DetailsHeight, Is.Zero);
            Assert.That(main.ClientSize.Height, Is.EqualTo(WindowViewState.CompactHeight));
            main.ExecuteDesktopMenu(DesktopMenuAction.Full, false); Dispatcher.UIThread.RunJobs();
            Assert.That(main.ClientSize, Is.EqualTo(new Size(1000, 900)));
        }
        finally { main.Close(); }
    }

    [AvaloniaTest]
    public void ExpandedFullLayoutFitsAtMinimumSizeInBothThemes()
    {
        var app = (App)Application.Current!;
        var output = Environment.GetEnvironmentVariable("MACMON_RENDER_OUTPUT");
        var main = new MainWindow();
        foreach (var name in new[] { "_preferencesWritable", "_historyWritable" })
            typeof(MainWindow).GetField(name, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.SetValue(main, false);
        try
        {
            main.Show(); Dispatcher.UIThread.RunJobs();
            main.ExecuteDesktopMenu(DesktopMenuAction.Full, false); Dispatcher.UIThread.RunJobs();
            var strip = main.FindControl<GaugeDetailsStrip>("FullGaugeDetails")!;
            strip.RequestHeight(72, true);
            main.Width = 800; main.Height = 832;
            foreach (var theme in new[] { "Dark", "Light" })
            foreach (var second in new[] { false, true })
            {
                app.ApplyAppearance(theme, "Classic", "Bowl");
                main.FindControl<Border>("SecondDiskCard")!.IsVisible = second;
                main.FindControl<Avalonia.Controls.Primitives.UniformGrid>("ResourceCards")!.Columns = second ? 6 : 5;
                strip.SetSecondDiskVisible(second);
                strip.Update(GaugeDetailReadings.Create(Sample(), new(null, null, 1UL << 30, "Normal"), second, false, false));
                Dispatcher.UIThread.RunJobs();
                Assert.That(strip.Bounds.Height, Is.EqualTo(86));
                var chart = main.FindControl<CpuChart>("Chart")!;
                var tabs = main.FindControl<ActivityTabs>("DataTabs")!;
                Assert.That(strip.TranslatePoint(default, main)!.Value.Y + strip.Bounds.Height, Is.LessThanOrEqualTo(chart.TranslatePoint(default, main)!.Value.Y));
                Assert.That(chart.TranslatePoint(default, main)!.Value.Y + chart.Bounds.Height, Is.LessThanOrEqualTo(tabs.TranslatePoint(default, main)!.Value.Y));
                using var frame = main.CaptureRenderedFrame(); Assert.That(frame, Is.Not.Null);
                if (output is not null) frame!.Save(Path.Combine(output, $"pullout-full-{theme}-{second}.png"), PngBitmapEncoderOptions.Default);
            }
        }
        finally { main.Close(); app.ApplyAppearance("Dark", "Classic", "Bowl"); }
    }

    [AvaloniaTest]
    public void ExpandedLayoutsFitBothThemesAndOptionalDisk()
    {
        var app = (App)Application.Current!;
        var output = Environment.GetEnvironmentVariable("MACMON_RENDER_OUTPUT");
        if (output is not null) Directory.CreateDirectory(output);
        try
        {
            foreach (var theme in new[] { "Dark", "Light" })
            foreach (var second in new[] { false, true })
            {
                app.ApplyAppearance(theme, "Classic", "Bowl");
                var view = new CompactView(); view.SetSecondDiskVisible(second);
                var strip = view.DetailsStrip;
                strip.SetSecondDiskVisible(second); strip.DetailsHeight = 72;
                strip.Update(GaugeDetailReadings.Create(Sample(), new(null, null, 1UL << 30, "Normal"), second, false, false));
                var window = new Window { Width = 720, Height = WindowViewState.CompactHeight + 72, Content = view };
                try
                {
                    window.Show(); Dispatcher.UIThread.RunJobs();
                    Assert.That(strip.Bounds.Height, Is.EqualTo(86));
                    foreach (var gauge in view.Gauges.Where(g => g.IsEffectivelyVisible)) Assert.That(gauge.Bounds.Height, Is.EqualTo(98));
                    Assert.That(strip.GetVisualDescendants().OfType<TextBlock>().Count(), Is.EqualTo(second ? 36 : 30));
                    var footer = view.FindControl<Button>("ExpandView")!;
                    Assert.That(footer.TranslatePoint(default, window)!.Value.Y + footer.Bounds.Height, Is.LessThanOrEqualTo(window.ClientSize.Height));
                    using var frame = window.CaptureRenderedFrame(); Assert.That(frame, Is.Not.Null);
                    if (output is not null) frame!.Save(Path.Combine(output, $"pullout-compact-{theme}-{second}.png"), PngBitmapEncoderOptions.Default);
                }
                finally { window.Close(); }
            }
        }
        finally { app.ApplyAppearance("Dark", "Classic", "Bowl"); }
    }
}

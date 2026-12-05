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
            CpuTemperature = new(Guid.NewGuid(), "AppleSMC/CPU", "CPU", "cpu", "CPU", 58, "AppleSMC"),
            HardwareFans = [new("Left fan", 1200, false), new("Right fan", 2200, false)],
            DiskName = "disk0", DiskReadBytesPerSecond = 1024, DiskWriteBytesPerSecond = 2048,
            DiskTotalBytes = 500UL << 30, SecondaryDiskName = "disk2", SecondaryDiskReadBytesPerSecond = 4096,
            SecondaryDiskTotalBytes = 1000UL << 30, SecondaryDiskWriteBytesPerSecond = 0, NetworkName = "Wi-Fi adapter with a very long name",
            ReceiveBytesPerSecond = 512, SendBytesPerSecond = 256, ReceivedBytesSinceStart = 20UL << 20, LinkBitsPerSecond = 1_000_000_000, GpuName = "Apple GPU with a very long device name",
            GpuSharedMemoryUsedBytes = 1UL << 30, GpuId = "apple-gpu", DiskResponseSeconds = .00125, SecondaryDiskResponseSeconds = .0025
        }
    };

    [Test]
    public void RowsUseMacMetricsAndSuppressMetadataUntilLive()
    {
        var memory = new MacMemorySnapshot(10UL << 30, 2UL << 30, 1UL << 30, "Normal");
        var rows = GaugeDetailReadings.Create(Sample(), memory, true, false, false);
        Assert.That(rows.Count, Is.EqualTo(18));
        Assert.That(rows.Take(3).Select(r => r.Label), Is.EqualTo(new[] { "Processes", "Threads", "System" }));
        Assert.That(rows[0].Value, Is.EqualTo("231"));
        Assert.That(rows[1].Value, Is.EqualTo("—"));
        Assert.That(rows[3].Value, Is.EqualTo(UiText.Get("Normal")));
        Assert.That(rows[6].Value, Is.EqualTo(ResourceGaugeHistory.Rate(3072)));
        Assert.That(rows[9].Value, Is.EqualTo(ResourceGaugeHistory.Rate(4096)));
        Assert.That(rows[16].Value, Is.EqualTo(ResourceDetails.Bytes(1UL << 30)));
        Assert.That(rows[17].Value, Is.EqualTo(Sample().Resources.GpuName));
        Assert.That(rows[15].Value, Is.EqualTo("—"));
        Assert.That(GaugeDetailReadings.Create(null, memory, true, true, false).All(row => row.Value == "—"), Is.True);
    }

    [Test]
    public void PulloutRowsFollowTheRequestedOrderAndNetworkUnits()
    {
        var rows = GaugeDetailReadings.Create(Sample(), null, true, true, false);
        Assert.That(rows.Take(3).Select(r => r.Label), Is.EqualTo(new[] { "Fan", "User", "System" }));
        Assert.That(rows.Skip(6).Take(3).Select(r => r.Label), Is.EqualTo(new[] { "I/O", "Latency", "Free" }));
        Assert.That(rows.Skip(12).Take(3).Select(r => r.Label), Is.EqualTo(new[] { "Session", "Link", "Interface" }));
        Assert.That(rows[12].Value, Is.EqualTo(ResourceDetails.Bytes(20UL << 20)));
        Assert.That(rows[13].Value, Is.EqualTo("1.0 Gbps"));
        Assert.That(rows.Skip(15).Select(r => r.Label), Is.EqualTo(new[] { "Fan", "Power", "Shared" }));
    }

    [Test]
    public void LegacyDiskAndInvalidReadingsDoNotInventDeviceValues()
    {
        var sample = Sample();
        sample = sample with { Resources = sample.Resources with {
            DiskName = "/System/Volumes/Data", DiskResponseSeconds = null, SecondaryDiskResponseSeconds = null, DiskReadBytesPerSecond = null, DiskWriteBytesPerSecond = null,
            SecondaryDiskReadBytesPerSecond = 4096, SecondaryDiskWriteBytesPerSecond = 2048,
            CpuClockMhz = double.PositiveInfinity, CpuKernelPercent = double.NaN, ReceiveBytesPerSecond = -1, ReceivedBytesSinceStart = null, LinkBitsPerSecond = null } };
        var rows = GaugeDetailReadings.Create(sample, null, true, false, false);
        Assert.That(rows[1].Value, Is.EqualTo("—"));
        Assert.That(rows[2].Value, Is.EqualTo("—"));
        Assert.That(rows[6].Value, Is.EqualTo(ResourceGaugeHistory.Rate(6144)));
        Assert.That(rows[7].Value, Is.EqualTo("—"));
        Assert.That(rows.Skip(8).Take(5).All(row => row.Value == "—"), Is.True);
    }

    [Test]
    public void DiskAvailableRowsUseFreeSpaceAndIdentifyTheFallbackVolume()
    {
        var sample = Sample();
        var volume = new MacVolumeSnapshot("/System/Volumes/Data", 30UL << 30, 500UL << 30);
        var rows = GaugeDetailReadings.Create(sample, null, true, false, false, volume: volume);
        Assert.That(rows[8].Label, Is.EqualTo("Free"));
        Assert.That(rows[8].Value, Is.EqualTo(ResourceDetails.Bytes(30UL << 30)));
        Assert.That(rows[8].Help, Does.Contain(volume.Path));
        Assert.That(rows[11].Label, Is.EqualTo("Free"));
        Assert.That(rows[11].Value, Is.EqualTo("—"));
        sample = sample with { Resources = sample.Resources with { DiskFreeBytes = 0, SecondaryDiskFreeBytes = 12UL << 30 } };
        rows = GaugeDetailReadings.Create(sample, null, true, false, false, volume: volume);
        Assert.That(rows[8].Value, Is.EqualTo(ResourceDetails.Bytes(0)));
        Assert.That(rows[11].Value, Is.EqualTo(ResourceDetails.Bytes(12UL << 30)));
        rows = GaugeDetailReadings.Create(null, null, true, false, false, volume: volume);
        Assert.That(rows[8].Value, Is.EqualTo("—"));
        Assert.That(rows[11].Value, Is.EqualTo("—"));
    }

    [Test]
    public void GpuPowerRequiresMatchingLiveMetadataAndIsIndependentOfTemperaturePreference()
    {
        var sample = Sample();
        var power = new MacGpuPowerSnapshot(sample.MonotonicTimestamp, sample.Resources.GpuId, 1.25);
        foreach (var sensors in new[] { false, true })
        foreach (var fahrenheit in new[] { false, true })
            Assert.That(GaugeDetailReadings.Create(sample, null, false, sensors, fahrenheit, gpuPower: power).Single(row => row.Label == "Power").Value, Is.EqualTo("1.25 W"));
        foreach (var unavailable in new[] { power with { AdapterId = "other" }, power with { SampleTimestamp = 999 }, power with { Watts = double.NaN }, power with { Watts = -1 } })
            Assert.That(GaugeDetailReadings.Create(sample, null, false, true, false, gpuPower: unavailable).Single(row => row.Label == "Power").Value, Is.EqualTo("—"));
        Assert.That(SensorPresentation.GpuPowerText(sample with { IsGap = true }, power), Is.EqualTo("—"));
        Assert.That(SensorPresentation.GpuPowerText(null, power), Is.EqualTo("—"));
        var rows = GaugeDetailReadings.Create(sample, null, true, false, false);
        Assert.That(rows[7].Value, Is.EqualTo("1.25 ms"));
        Assert.That(rows[10].Value, Is.EqualTo("2.50 ms"));
    }

    [Test]
    public void CpuUserShareRequiresConsistentMachineTotals()
    {
        var sample = Sample();
        foreach (var total in new double?[] { null, double.NaN, double.PositiveInfinity, -1, 101, 3 })
            Assert.That(GaugeDetailReadings.Create(sample with { TotalCpuPercent = total }, null, false, true, false)[1].Value, Is.EqualTo("—"));
        Assert.That(GaugeDetailReadings.Create(sample with { TotalCpuPercent = 4 }, null, false, true, false)[1].Value, Is.EqualTo("0.0%"));
    }

    [Test]
    public void FanRowShowsMaximumNamedSpeedsAndExplicitAvailability()
    {
        var sample = Sample();
        var snapshot = new MacSensorSnapshot(MacSensorStatus.Monitoring, Guid.NewGuid(), System.Diagnostics.Stopwatch.GetTimestamp(), null, null, 2, []);
        ResourceDetailRow Fan(MonitorSample? value, bool enabled = true, MacSensorSnapshot? metadata = null) =>
            GaugeDetailReadings.Create(value, null, false, enabled, false, metadata ?? snapshot)[0];
        var reading = Fan(sample);
        Assert.That(reading.Value, Is.EqualTo("2,200 RPM"));
        Assert.That(reading.Help, Does.Contain("Left fan: 1,200 RPM").And.Contain("Right fan: 2,200 RPM"));
        Assert.That(Fan(sample, false).Label, Is.EqualTo("Processes"));
        Assert.That(Fan(null).Value, Is.EqualTo("—"));
        Assert.That(Fan(sample with { IsGap = true }).Value, Is.EqualTo("—"));
        Assert.That(Fan(sample, metadata: snapshot with { ObservedAt = 1 }).Value, Is.EqualTo("—"));
        sample = sample with { Resources = sample.Resources with { HardwareFans = [] } };
        Assert.That(Fan(sample).Value, Is.EqualTo("—"));
        Assert.That(Fan(sample, metadata: snapshot with { FanCount = 0 }).Value, Is.EqualTo(UiText.Get("Fanless")));
        sample = sample with { Resources = sample.Resources with { HardwareFans = [new("Fan 1", 0, false)] } };
        Assert.That(Fan(sample).Value, Is.EqualTo("0 RPM"));
        sample = sample with { Resources = sample.Resources with { HardwareFans = [new("Bad", double.NaN, false), new("Bad", -1, false)] } };
        Assert.That(Fan(sample).Value, Is.EqualTo("—"));
    }

    [Test]
    public void CpuSubtitleKeepsFrequencyAndTemperatureAndHandlesMissingReadings()
    {
        var sample = Sample();
        Assert.That(SensorPresentation.CpuSubtitle(sample, true, false), Is.EqualTo("3.2 GHz · 58 °C"));
        Assert.That(SensorPresentation.CpuSubtitle(sample, true, true), Is.EqualTo("3.2 GHz · 136 °F"));
        Assert.That(SensorPresentation.CpuSubtitle(sample, false, false), Is.EqualTo("3.2 GHz"));
        sample = sample with { Resources = sample.Resources with { CpuClockMhz = double.PositiveInfinity } };
        Assert.That(SensorPresentation.CpuSubtitle(sample, true, false), Is.EqualTo("— · 58 °C"));
        Assert.That(SensorPresentation.CpuSubtitle(sample with { IsGap = true }, true, false), Is.EqualTo("— · —"));
    }

    [AvaloniaTest, TestCase("CPU"), TestCase("GPU")]
    public void ResourceSubtitleFitsEveryStyleInBothViewsAtMinimumWidth(string resource)
    {
        var output = Environment.GetEnvironmentVariable("MACMON_RENDER_OUTPUT");
        foreach (var compact in new[] { false, true })
        foreach (var style in ResourceGauge.GaugeStyles)
        {
            var gauge = new ResourceGauge { Title = resource, IsCompact = compact, GaugeStyle = style };
            var window = new Window { Width = compact ? 105 : 119, Height = 98, Content = gauge };
            try
            {
                window.Show();
                foreach (var fahrenheit in new[] { false, true })
                {
                    var text = resource == "CPU" ? SensorPresentation.CpuSubtitle(Sample(), true, fahrenheit) : SensorPresentation.Temperature(58, fahrenheit);
                    gauge.Update(new(24, 67, 100, "24.0%", "0–100%"), text);
                    Dispatcher.UIThread.RunJobs();
                    var subtitle = gauge.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Name == "GaugeDetail");
                    Assert.That(subtitle.Text, Is.EqualTo(text));
                    Assert.That(subtitle.TextLayout.WidthIncludingTrailingWhitespace, Is.LessThanOrEqualTo(subtitle.Bounds.Width + .1), $"{compact}/{style}");
                    var top = subtitle.TranslatePoint(default, window)!.Value.Y;
                    Assert.That(top, Is.GreaterThanOrEqualTo(0));
                    Assert.That(top + subtitle.Bounds.Height, Is.LessThanOrEqualTo(98));
                    using var frame = window.CaptureRenderedFrame(); Assert.That(frame, Is.Not.Null);
                    if (output is not null) frame!.Save(Path.Combine(output, $"{resource}-subtitle-{compact}-{style}-{fahrenheit}.png"), PngBitmapEncoderOptions.Default);
                }
            }
            finally { window.Close(); }
        }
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
                strip.Update(GaugeDetailReadings.Create(Sample(), new(null, null, 1UL << 30, "Normal"), second, true, false, volume: new("/System/Volumes/Data", 30UL << 30, 500UL << 30), gpuPower: new(1, "apple-gpu", 1.25)));
                main.FindControl<ResourceGauge>("CpuGauge")!.Update(new(24, 67, 100, "24.0%", "0–100%"), SensorPresentation.CpuSubtitle(Sample(), true, false));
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
                view.Gauges[0].Update(new(24, 67, 100, "24.0%", "0–100%"), SensorPresentation.CpuSubtitle(Sample(), true, false));
                var strip = view.DetailsStrip;
                strip.SetSecondDiskVisible(second); strip.DetailsHeight = 72;
                strip.Update(GaugeDetailReadings.Create(Sample(), new(null, null, 1UL << 30, "Normal"), second, true, false, volume: new("/System/Volumes/Data", 30UL << 30, 500UL << 30), gpuPower: new(1, "apple-gpu", 1.25)));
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

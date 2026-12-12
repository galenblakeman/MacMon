using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.NUnit;
using Avalonia.Media.Imaging;
using Avalonia.Interactivity;
using Avalonia.Threading;
using MacMon;
using NUnit.Framework;
using MonCore.Monitoring;

namespace MonCore.MacOS.Tests;

public sealed class CaptureCardTests
{
    [AvaloniaTest]
    public void CardKeepsCopyOpenAndBindsActionsToItsDisplayedSnapshot()
    {
        var file = Path.GetTempFileName();
        var anchor = new Button { Content = "Capture" };
        var host = new Window { Width = 800, Height = 500, Content = anchor };
        var card = new CaptureCard();
        try
        {
            var original = TablePresentationTests.Sample();
            var sample = original with { IsGap = false, Resources = original.Resources with
            {
                CpuClockMhz = 2400,
                CpuTemperature = new(Guid.NewGuid(), "CPU", "CPU", "sensor", "CPU", 70, "fixture"),
                UsedMemoryBytes = 8UL * 1073741824, TotalMemoryBytes = 16UL * 1073741824,
                DiskName = "disk0 · Internal SSD", SecondaryDiskName = "disk1 · External SSD",
                DiskReadBytesPerSecond = 2000000, DiskWriteBytesPerSecond = 300000,
                SecondaryDiskReadBytesPerSecond = 500000, SecondaryDiskWriteBytesPerSecond = 700000,
                NetworkName = "Wi-Fi · en0", GpuSharedMemoryUsedBytes = 512UL * 1048576,
                GpuPercent = 18, DiskActivePercent = 24, SecondaryDiskActivePercent = 12,
                ReceiveBytesPerSecond = 2400000, SendBytesPerSecond = 300000, DiskResponseSeconds = .004
            } };
            var record = new MacCaptureRecord(Guid.NewGuid(), SampleKey.Of(sample), CaptureMetric.Cpu, "CPU", file, "Saved");
            string? copied = null; MacCaptureRecord? opened = null; var live = 0;
            card.CopyRequested += text => copied = text; card.ReportRequested += report => opened = report; card.LiveRequested += () => live++;
            host.Show();
            foreach (var theme in new[] { "Light", "Dark" })
            foreach (var language in LocalizationTests.SupportedLanguages)
            {
                ((App)Application.Current!).ApplyAppearance(theme, "Classic", "Bowl");
                UiText.Apply(language);
                card.Update(sample, "exact displayed sample", record); card.ShowAt(anchor); Dispatcher.UIThread.RunJobs();
                Assert.That(card.IsOpen, Is.True);
                Assert.That(card.Bounds.Width, Is.LessThanOrEqualTo(440));
                Assert.That(card.Bounds.Height, Is.LessThanOrEqualTo(480));
                var cpuSecondary = card.FindControl<TextBlock>("SnapshotCpuSecondary")!;
                Assert.That(cpuSecondary.Text, Does.Contain("2.4 GHz").And.Contain("70 °C"));
                var valueOrigin = card.FindControl<TextBlock>("SnapshotCpu")!.TranslatePoint(default, card)!.Value;
                Assert.That(cpuSecondary.TranslatePoint(default, card)!.Value.Y, Is.GreaterThan(valueOrigin.Y));
                using var frame = TopLevel.GetTopLevel(card)!.CaptureRenderedFrame();
                Assert.That(frame, Is.Not.Null);
                if (Environment.GetEnvironmentVariable("MACMON_RENDER_OUTPUT") is { } output)
                {
                    Directory.CreateDirectory(output);
                    frame!.Save(Path.Combine(output, $"capture-card-{theme}-{language}.png"), PngBitmapEncoderOptions.Default);
                }
                Assert.That(card.FindControl<TextBlock>("SnapshotCpu")!.Text, Is.EqualTo(ResourceCharts.Reading(sample, 0)));
                Assert.That(card.FindControl<TextBlock>("SnapshotMemory")!.Text, Is.EqualTo(ResourceCharts.Reading(sample, 1)));
                Assert.That(card.FindControl<TextBlock>("CaptureTitle")!.Text, Does.Contain(sample.Timestamp.ToString("HH:mm:ss")));
                Assert.That(card.FindControl<TextBlock>("SnapshotNetwork")!.Text, Does.Contain("↓").And.Not.Contain("↑"));
                var networkSecondary = card.FindControl<TextBlock>("SnapshotNetworkSecondary")!;
                Assert.That(networkSecondary.Text, Does.StartWith("↑ ").And.Contain("Wi-Fi"));
                Assert.That(networkSecondary.FontSize, Is.EqualTo(cpuSecondary.FontSize));
                Assert.That(networkSecondary.FontWeight, Is.EqualTo(Avalonia.Media.FontWeight.Normal));
                Assert.That(card.FindControl<StackPanel>("SnapshotSecondaryDisk")!.IsVisible,
                    Is.EqualTo(!string.IsNullOrEmpty(sample.Resources.SecondaryDiskName)));
                var copy = card.FindControl<Button>("CopyReading")!;
                copy.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.That(copied, Is.EqualTo("exact displayed sample")); Assert.That(card.IsOpen, Is.True);
                var report = card.FindControl<Button>("ViewReport")!;
                Assert.That(report.IsVisible, Is.True); report.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.That(opened, Is.SameAs(record));
                foreach (var name in new[] { "CopyReading", "ResumeLive", "ViewReport" })
                    Assert.That(ButtonIcon.GetKind(card.FindControl<Button>(name)!), Is.Not.Null);
                card.Update(sample, "new displayed sample", record with { State = "Saving" });
                Assert.That(report.IsVisible, Is.False);
                card.Update(null, null, record);
                Assert.That(card.FindControl<Avalonia.Controls.Primitives.UniformGrid>("SnapshotReadings")!.IsVisible, Is.False);
                Assert.That(copy.IsEnabled, Is.False); Assert.That(report.IsVisible, Is.True);
                card.FindControl<Button>("ResumeLive")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.That(card.IsOpen, Is.False);
            }
            Assert.That(live, Is.EqualTo(2 * LocalizationTests.SupportedLanguages.Count()));
            File.Delete(file); card.Update(sample, "sample", record);
            Assert.That(card.FindControl<Button>("ViewReport")!.IsVisible, Is.False);
        }
        finally { card.Hide(); host.Close(); File.Delete(file); UiText.Apply("en"); }
    }
    [AvaloniaTest]
    public void SecondaryReadingsUseTheCapturedSampleAndRespectUnitsGapsAndLegacyDisks()
    {
        UiText.Apply("en");
        var original = TablePresentationTests.Sample();
        var sample = original with { IsGap = false, Resources = original.Resources with
        {
            CpuClockMhz = 2400,
            CpuTemperature = new(Guid.NewGuid(), "CPU", "CPU", "sensor", "CPU", 70, "fixture"),
            UsedMemoryBytes = 8UL * 1073741824, TotalMemoryBytes = 16UL * 1073741824,
            GpuSharedMemoryUsedBytes = 512UL * 1048576,
            DiskName = "disk0", SecondaryDiskName = "disk1", NetworkName = "Wi-Fi",
            DiskReadBytesPerSecond = 2000000, DiskWriteBytesPerSecond = null, DiskResponseSeconds = .004,
            SecondaryDiskReadBytesPerSecond = 3000000, SecondaryDiskWriteBytesPerSecond = 4000000
        } };
        var card = new CaptureCard();
        string? Text(string name) => card.FindControl<TextBlock>("Snapshot" + name + "Secondary")!.Text;
        card.Update(sample, "captured", null);
        Assert.That(Text("Cpu"), Is.EqualTo("2.4 GHz · 70 °C"));
        Assert.That(Text("Memory"), Is.EqualTo("8.0 GiB / 16.0 GiB"));
        Assert.That(Text("Gpu"), Does.Contain("512.0 MiB"));
        Assert.That(Text("Network"), Does.EndWith("\nWi-Fi"));
        Assert.That(Text("Disk"), Is.EqualTo("Read: 2.0 MB/s\nWrite: —\n4.00 ms · —"));
        Assert.That(Text("Disk2"), Does.Contain("Read: 3.0 MB/s").And.Contain("Write: 4.0 MB/s"));
        // Updating units reformats the same retained observation, without live sensor metadata.
        card.Update(sample, "captured", null, fahrenheit: true);
        Assert.That(Text("Cpu"), Is.EqualTo("2.4 GHz · 158 °F"));
        card.Update(sample with { IsGap = true }, "gap", null);
        Assert.That(Text("Cpu"), Is.EqualTo("— · —"));
        Assert.That(Text("Disk"), Is.EqualTo("Read: —\nWrite: —\n— · —"));
        Assert.That(Text("Memory"), Is.EqualTo("8.0 GiB / 16.0 GiB"), "Memory remains a point observation across interval gaps");
        var legacy = sample with { Resources = sample.Resources with
        { DiskName = "/System/Volumes/Data", DiskReadBytesPerSecond = null, DiskWriteBytesPerSecond = null } };
        card.Update(legacy, "legacy", null);
        Assert.That(Text("Disk"), Does.Contain("Read: 3.0 MB/s").And.Contain("Write: 4.0 MB/s"));
        Assert.That(Text("Disk2"), Is.EqualTo("Read: —\nWrite: —\n— · —"));
        card.Update(sample with { Resources = new() }, "missing", null);
        Assert.That(Text("Cpu"), Is.EqualTo("— · —"));
        Assert.That(Text("Memory"), Is.EqualTo("— / —"));
        Assert.That(Text("Network"), Is.EqualTo("↑ —\n—"));
        Assert.That(card.FindControl<StackPanel>("SnapshotSecondaryDisk")!.IsVisible, Is.False);
    }

    [Test]
    public void AutomaticCaptureNavigationUsesExactRecordsAndWallTimeAcrossBoots()
    {
        var sample = TablePresentationTests.Sample();
        var past = new MacCaptureRecord(Guid.NewGuid(), new(long.MaxValue, sample.Timestamp.AddMinutes(-1)), CaptureMetric.Cpu, "past", "past", "Saved");
        var next = past with { Id = Guid.NewGuid(), Peak = new(1, sample.Timestamp.AddMinutes(1)), Label = "next" };
        Assert.That(CaptureNavigation.Next([next, past], [sample], null, false), Is.SameAs(past));
        Assert.That(CaptureNavigation.Next([next, past], [sample], sample.MonotonicTimestamp, true), Is.SameAs(next));
        Assert.That(CaptureNavigation.Next([], [sample], null, false), Is.Null);
        Assert.That(CaptureNavigation.Next([past], [], null, false), Is.Null);
    }
}

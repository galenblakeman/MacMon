using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.NUnit;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using MacMon;
using MacMon.PerformanceTests;
using MonCore.MacOS;
using NUnit.Framework;

namespace MonCore.MacOS.Tests;

public sealed class PerformanceTestsTests
{
    [Test]
    public void PreviewRejectsMalformedPixelsAndInvalidCoreCounters()
    {
        Assert.That(new PerformancePreview("Geometry", Convert.ToBase64String(new byte[PerformancePreview.Bytes])).Valid, Is.True);
        Assert.That(new PerformancePreview("Geometry", new string('!', 32768)).Valid, Is.False);
        Assert.That(new PerformancePreview("CPU", CpuCores: [0, null, 100]).Valid, Is.True);
        Assert.That(new PerformancePreview("CPU", CpuCores: [double.NaN]).Valid, Is.False);
        Assert.That(new PerformancePreview("CPU", CpuCores: [101]).Valid, Is.False);
        Assert.That(new PerformancePreview("CPU", CpuCores: new double?[257]).Valid, Is.False);
    }

    [Test]
    public async Task DensePreviewPixelsStayWithinTheBoundedWireProtocol()
    {
        using var owner = new CancellationTokenSource();
        using var output = new StringWriter();
        var pixels = Enumerable.Repeat((byte)251, PerformancePreview.Bytes).ToArray();
        PerformanceWorker.Publish(output, new("update", new("Shader", 1, [], Preview: new("Shader", Convert.ToBase64String(pixels)))), owner);
        var wire = output.ToString();
        Assert.That(wire.Length, Is.LessThan(65536));
        using var reader = new StringReader(wire);
        var message = await PerformanceRunCoordinator.ReadMessage(reader, CancellationToken.None);
        Assert.That(message!.Update!.Preview!.Valid, Is.True);
    }

    [AvaloniaTest]
    public async Task PreviewKeepsRealCoreAvailabilityAndDoesNotEnterCopiedHistory()
    {
        var runner = new ControlledRunner();
        var window = new PerformanceTestsWindow(() => MacSensorSnapshot.Off, () => false, () => false, runner,
            settings: new() { Mode = "CPU" });
        window.Show(); Dispatcher.UIThread.RunJobs();
        try
        {
            var start = window.FindControl<Button>("RunTest")!;
            start.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var run = window.ActionTask!;
            runner.Publish(new("Workload", 1, [new("CPU utilization", 50, "%")], Preview: new("CPU", CpuCores: [20, 80, null])));
            Dispatcher.UIThread.RunJobs();
            // Navigating rebuilds the page from the latest bounded frame.
            window.FindControl<ListBox>("Navigation")!.SelectedIndex = 1;
            window.FindControl<ListBox>("Navigation")!.SelectedIndex = 0;
            Dispatcher.UIThread.RunJobs();
            var preview = window.FindControl<WrapPanel>("CorePreview")!;
            Assert.That(preview.GetLogicalDescendants().OfType<ProgressBar>().Select(bar => bar.Value), Is.EqualTo(new[] { 20d, 80d, 0d }));
            Assert.That(preview.GetLogicalDescendants().OfType<TextBlock>().Select(text => text.Text), Does.Contain("CPU 3  —"));
            Assert.That(window.CopySnapshot()!.Updates.All(update => update.Preview is null), Is.True);
            var navigation = window.FindControl<ListBox>("Navigation")!;
            var item = (PerformanceNavigationItem)navigation.Items[0]!;
            Assert.That(item.Label, Is.EqualTo("CPU/GPU"));
            Assert.That(item.Title, Is.EqualTo("CPU/GPU Stress Test"));
            Assert.That(item.State, Is.EqualTo("Running"));
            Assert.That(ButtonIcon.GetKind(start), Is.EqualTo("Stop"));
            Assert.That(start.GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Path>().Any(path => path.Data == ButtonIcon.GeometryFor("Stop")), Is.True);
            await runner.Stop(); await run;
            Assert.That(ButtonIcon.GetKind(start), Is.EqualTo("Start"));
            Assert.That(start.GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Path>().Any(path => path.Data == ButtonIcon.GeometryFor("Start")), Is.True);
        }
        finally { window.Close(); }
    }

    [AvaloniaTest, TestCase("CPU", true, false), TestCase("GPU", false, true), TestCase("Both", true, true)]
    public void OnlyActiveWorkloadTemperatureLimitsAreShown(string mode, bool cpu, bool gpu)
    {
        var snapshot = new MacSensorSnapshot(MacSensorStatus.Monitoring, Guid.NewGuid(), System.Diagnostics.Stopwatch.GetTimestamp(),
            new("cpu", "CPU", 60), new("gpu", "GPU", 55), 0, []);
        var window = new PerformanceTestsWindow(() => snapshot, () => true, () => false,
            settings: new() { Mode = mode }, devices: () => [new("1", "Test GPU")]);
        window.Show(); Dispatcher.UIThread.RunJobs();
        try
        {
            var labels = window.FindControl<WrapPanel>("ConfigurationFields")!.GetLogicalDescendants().OfType<CheckBox>().Select(box => box.Content).ToArray();
            Assert.That(labels.Contains(UiText.Get("CPU temperature limit")), Is.EqualTo(cpu));
            Assert.That(labels.Contains(UiText.Get("GPU temperature limit")), Is.EqualTo(gpu));
        }
        finally { window.Close(); }
    }

    [Test]
    public void LostOutputPipeCancelsTheWorkerWithoutTryingToReportAnotherPipeFailure()
    {
        using var owner = new CancellationTokenSource();
        using var output = new BrokenPipeWriter();
        Assert.DoesNotThrow(() => PerformanceWorker.Publish(output, new("update"), owner));
        Assert.That(owner.IsCancellationRequested, Is.True);
        Assert.DoesNotThrow(() => PerformanceWorker.Publish(output, new("result"), owner));
    }
    private sealed class BrokenPipeWriter : StringWriter
    { public override void WriteLine(string? value) => throw new IOException("Broken pipe"); }

    [AvaloniaTest, TestCase("de", 20), TestCase("fr", 20), TestCase("ru", 20), TestCase("ja", 20)]
    public async Task TranslatedActiveRunKeepsNamedStopInsideTheNarrowFooter(string language, double fontSize)
    {
        UiText.Apply(language);
        var runner = new ControlledRunner();
        var window = new PerformanceTestsWindow(() => MacSensorSnapshot.Off, () => false, () => false, runner)
        { Width = 680, Height = 520, FontSize = fontSize };
        window.Show(); Dispatcher.UIThread.RunJobs();
        try
        {
            window.FindControl<Button>("RunTest")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            runner.Publish(new("Workload", 1, [new("CPU utilization", 90, "%")]));
            window.FindControl<ListBox>("Navigation")!.SelectedIndex = 1;
            Dispatcher.UIThread.RunJobs();
            foreach (var name in new[] { "CopyResult", "RunTest" })
            {
                var button = window.FindControl<Button>(name)!;
                var point = button.TranslatePoint(default, window)!.Value;
                Assert.That(point.X, Is.GreaterThanOrEqualTo(0));
                Assert.That(point.X + button.Bounds.Width, Is.LessThanOrEqualTo(window.Bounds.Width));
                Assert.That(point.Y + button.Bounds.Height, Is.LessThanOrEqualTo(window.Bounds.Height));
            }
            Assert.That(window.FindControl<Button>("RunTest")!.IsEnabled, Is.True);
            var output = Environment.GetEnvironmentVariable("MACMON_PERFORMANCE_RENDER_OUTPUT");
            if (output is not null)
            {
                using var frame = window.CaptureRenderedFrame();
                frame!.Save(Path.Combine(output, $"active-footer-{language}-large.png"), PngBitmapEncoderOptions.Default);
            }
        }
        finally { if (runner.Active is not null) await runner.Stop(); window.Close(); UiText.Apply("en"); }
    }

    [AvaloniaTest, TestCase("en"), TestCase("de"), TestCase("es"), TestCase("fr"), TestCase("pt-BR"), TestCase("pl"), TestCase("ru"), TestCase("ja"), TestCase("ko"), TestCase("zh-Hans"), TestCase("de", 20), TestCase("fr", 20), TestCase("ru", 20), TestCase("ja", 20)]
    public void TranslatedPagesFitAtMinimumSizeAndKeepFooterActions(string language, double fontSize = 14)
    {
        UiText.Apply(language);
        var output = Environment.GetEnvironmentVariable("MACMON_PERFORMANCE_RENDER_OUTPUT");
        if (output is not null) Directory.CreateDirectory(output);
        var window = new PerformanceTestsWindow { Width = 680, Height = 520, FontSize = fontSize };
        try
        {
            window.Show();
            for (var page = 0; page < 4; page++)
            {
                window.FindControl<ListBox>("Navigation")!.SelectedIndex = page;
                Dispatcher.UIThread.RunJobs();
                foreach (var name in new[] { "Purpose", "Context", "RunStatus" })
                {
                    var text = window.FindControl<TextBlock>(name)!;
                    if (!text.IsEffectivelyVisible) continue;
                    Assert.That(text.TextLayout.Width, Is.LessThanOrEqualTo(text.Bounds.Width + 1), language + " " + name);
                }
                foreach (var name in new[] { "RunTest", "CopyResult" })
                {
                    var button = window.FindControl<Button>(name)!;
                    var point = button.TranslatePoint(default, window)!.Value;
                    Assert.That(point.X + button.Bounds.Width, Is.LessThanOrEqualTo(window.Bounds.Width), language + " " + name);
                    Assert.That(point.Y + button.Bounds.Height, Is.LessThanOrEqualTo(window.Bounds.Height), language + " " + name);
                }
                if (output is not null)
                {
                    using var frame = window.CaptureRenderedFrame();
                    frame!.Save(Path.Combine(output, $"performance-{language}-680-{page}" + (fontSize > 14 ? "-large" : "") + ".png"), PngBitmapEncoderOptions.Default);
                }
            }
            Assert.That(window.FindControl<Button>("RunTest")!.Content, Is.EqualTo(UiText.Get("Start test")));
            Assert.That(window.FindControl<WrapPanel>("ConfigurationFields")!.GetLogicalDescendants().OfType<CheckBox>().Single().IsChecked, Is.False);
        }
        finally { window.Close(); UiText.Apply("en"); }
    }

    [AvaloniaTest]
    public async Task ClosingCanKeepTheRunOrStopAndRetireBeforeClosing()
    {
        var runner = new ControlledRunner();
        var window = new PerformanceTestsWindow(() => MacSensorSnapshot.Off, () => false, () => false, runner);
        window.Show();
        window.FindControl<Button>("RunTest")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var run = window.ActionTask!;
        window.ConfirmStopAndClose = () => Task.FromResult(false);
        window.Close(); await window.ClosingTask!;
        Assert.That(window.IsVisible, Is.True); Assert.That(runner.Stops, Is.Zero);
        window.ConfirmStopAndClose = () => Task.FromResult(true);
        window.Close(); await window.ClosingTask!; await run;
        Assert.That(window.IsVisible, Is.False); Assert.That(runner.Stops, Is.EqualTo(1));
    }

    [Test]
    public void SavedTestChoicesNormalizeWithoutPersistingConsentOrTargets()
    {
        var settings = new PerformanceTestSettings { Mode = "GPU", GpuWorkload = "Texture", Provider = "Cloudflare",
            Device = "12345", Minutes = 5, Passes = 5, Page = 3 }.Normalized();
        var json = JsonSerializer.Serialize(new MacPreferences { PerformanceTests = settings });
        var restored = JsonSerializer.Deserialize<MacPreferences>(json)!.Normalized(null).PerformanceTests;
        Assert.That(restored, Is.EqualTo(settings));
        Assert.That(JsonSerializer.Serialize(settings), Does.Not.Contain("Consent").And.Not.Contain("Directory"));
        var bad = new PerformanceTestSettings { Mode = "invalid", GpuWorkload = "invalid", Provider = "invalid",
            Device = "not a registry ID", Minutes = 2, Passes = 9, FileBytes = -1, Width = double.NaN, Height = -1 }.Normalized();
        Assert.That(bad.Mode, Is.EqualTo("Both")); Assert.That(bad.Device, Is.Null);
        Assert.That(bad.Minutes, Is.EqualTo(1)); Assert.That(bad.Passes, Is.EqualTo(3));
        Assert.That(bad.Width, Is.EqualTo(1120)); Assert.That(bad.Height, Is.EqualTo(520));
    }

    [Test]
    public void SleepAndClockChangesInvalidateAllTestKinds()
    {
        var start = DateTimeOffset.UnixEpoch;
        var guard = new PerformanceClockGuard(start, 100);
        Assert.That(guard.Interrupted(start.AddSeconds(1), 1, 100), Is.False);
        Assert.That(guard.Interrupted(start.AddSeconds(1), 1, 100.1), Is.True);
        Assert.That(guard.Interrupted(start.AddSeconds(10), 1, 100), Is.True);
        Assert.That(guard.Interrupted(start.AddSeconds(-10), 1, 100), Is.True);
    }

    [TestCase(0, 0)]
    [TestCase(9.999, 0)]
    [TestCase(10, 1)]
    [TestCase(20, 2)]
    [TestCase(30, 0)]
    public void AutomaticGpuPhasesHaveDeterministicBoundaries(double seconds, int phase) =>
        Assert.That(GpuWorkloadPlan.PhaseAt("Automatic", seconds), Is.EqualTo(phase));

    [Test]
    public void GpuPhaseIntervalsPartitionMeasuredTimeWithoutMixingWorkUnits()
    {
        foreach (var seconds in new[] { .5, 10, 25, 30, 35, 1795 })
            Assert.That(Enumerable.Range(0, 3).Sum(phase => GpuWorkloadPlan.Duration("Automatic", phase, seconds)), Is.EqualTo(seconds).Within(1e-8));
        Assert.That(GpuWorkloadPlan.Duration("Automatic", 0, 35), Is.EqualTo(15));
        Assert.That(GpuWorkloadPlan.Duration("Texture", 2, 12), Is.EqualTo(12));
        Assert.That(GpuWorkloadPlan.Duration("Texture", 0, 12), Is.Zero);
        Assert.That(GpuWorkloadPlan.ItemsPerBatch(1), Is.EqualTo(1572864));
        Assert.That(GpuWorkloadPlan.ItemsPerBatch(2), Is.EqualTo(65536));
    }

    [AvaloniaTest]
    public void RenderPerformancePages()
    {
        var output = Environment.GetEnvironmentVariable("MACMON_PERFORMANCE_RENDER_OUTPUT");
        if (output is null) Assert.Ignore("Set MACMON_PERFORMANCE_RENDER_OUTPUT for explicit visual review.");
        Directory.CreateDirectory(output!);
        var app = (App)Avalonia.Application.Current!;
        try
        {
            foreach (var theme in new[] { "Dark", "Light" })
            foreach (var width in new[] { 1120, 680 })
            {
                app.ApplyAppearance(theme, "Classic");
                var window = new PerformanceTestsWindow { Width = width, Height = width == 680 ? 520 : 704 };
                window.Show();
                try
                {
                    for (var page = 0; page < 4; page++)
                    {
                        window.FindControl<ListBox>("Navigation")!.SelectedIndex = page;
                        Dispatcher.UIThread.RunJobs();
                        using var frame = window.CaptureRenderedFrame();
                        Assert.That(frame, Is.Not.Null);
                        frame!.Save(Path.Combine(output!, $"performance-{theme}-{width}-{page}.png"), PngBitmapEncoderOptions.Default);
                    }
                }
                finally { window.Close(); }
            }
        }
        finally { app.ApplyAppearance("Dark", "Classic"); }
    }

    [AvaloniaTest]
    public async Task RenderPerformanceOutcomeStates()
    {
        var output = Environment.GetEnvironmentVariable("MACMON_PERFORMANCE_RENDER_OUTPUT");
        if (output is null) Assert.Ignore("Set MACMON_PERFORMANCE_RENDER_OUTPUT for explicit visual review.");
        var app = (App)Application.Current!;
        try
        {
            foreach (var theme in new[] { "Dark", "Light" })
            foreach (var width in new[] { 1120, 680 })
            foreach (var kind in Enum.GetValues<PerformanceTestKind>())
            foreach (var state in new[] { PerformanceRunState.Running, PerformanceRunState.Stopped, PerformanceRunState.Completed })
            {
                app.ApplyAppearance(theme, "Classic");
                var runner = new ControlledRunner();
                var window = new PerformanceTestsWindow(() => MacSensorSnapshot.Off, () => false, () => false, runner,
                    settings: new() { Page = (int)kind, Mode = "CPU", Width = width, Height = width == 680 ? 520 : 704 });
                window.Show(); Dispatcher.UIThread.RunJobs();
                try
                {
                    if (kind == PerformanceTestKind.Network)
                        window.FindControl<WrapPanel>("ConfigurationFields")!.GetLogicalDescendants().OfType<CheckBox>().Single().IsChecked = true;
                    window.FindControl<Button>("RunTest")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    var run = window.ActionTask!;
                    for (var pass = 1; pass <= 3; pass++)
                    {
                        PerformanceReading[] readings = kind switch
                        {
                            PerformanceTestKind.CpuGpu => [new("CPU utilization", 75 + pass, "%"), new("CPU temperature", 55 + pass, "°C"), new("CPU iterations", 15 + pass, "M/s")],
                            PerformanceTestKind.Memory => [new("Read", 15 + pass, "GB/s"), new("Write", 12 + pass, "GB/s"), new("Copy", 10 + pass, "GB/s")],
                            PerformanceTestKind.Disk => [new("Read", 1000 + pass * 100, "MB/s"), new("Write", 900 + pass * 100, "MB/s")],
                            _ => [new("Download", 100 + pass * 10, "Mbps"), new("Upload", 50 + pass * 10, "Mbps")]
                        };
                        runner.Publish(new(kind == PerformanceTestKind.Memory ? "Bandwidth" : kind == PerformanceTestKind.Network ? "Download" : "Workload", pass, readings, pass,
                            Context: kind == PerformanceTestKind.Network ? "Fixture server" : null,
                            Preview: kind == PerformanceTestKind.CpuGpu ? new("CPU", CpuCores: [20, 40, 60, 80]) : null));
                    }
                    if (state == PerformanceRunState.Completed && kind == PerformanceTestKind.Memory)
                        runner.Publish(new("Median", 4, [new("Read", 17, "GB/s"), new("Write", 14, "GB/s"), new("Copy", 12, "GB/s"), new("Latency", 100, "ns")], 10));
                    if (state != PerformanceRunState.Running) { runner.Finish(state); await run; }
                    window.FindControl<ListBox>("Navigation")!.SelectedIndex = ((int)kind + 1) % 4;
                    window.FindControl<ListBox>("Navigation")!.SelectedIndex = (int)kind;
                    Dispatcher.UIThread.RunJobs();
                    foreach (var name in new[] { "CopyResult", "RunTest" })
                    {
                        var button = window.FindControl<Button>(name)!;
                        var position = button.TranslatePoint(default, window)!.Value;
                        Assert.That(position.X + button.Bounds.Width, Is.LessThanOrEqualTo(window.Bounds.Width), theme + kind + state);
                        Assert.That(position.Y + button.Bounds.Height, Is.LessThanOrEqualTo(window.Bounds.Height), theme + kind + state);
                    }
                    using var frame = window.CaptureRenderedFrame();
                    frame!.Save(Path.Combine(output!, $"outcome-{theme}-{width}-{kind}-{state}.png"), PngBitmapEncoderOptions.Default);
                }
                finally { if (runner.Active is not null) await runner.Stop(); window.Close(); }
            }
        }
        finally { app.ApplyAppearance("Dark", "Classic"); }
    }

    [Test]
    public void TemperatureGuardRejectsStaleMissingAndMismatchedRequiredSensors()
    {
        var now = System.Diagnostics.Stopwatch.GetTimestamp();
        var config = new PerformanceConfiguration(PerformanceTestKind.CpuGpu, Sensors: true, CpuTemperatureLimit: 90, GpuTemperatureLimit: 90);
        var snapshot = new MacSensorSnapshot(MacSensorStatus.Monitoring, Guid.NewGuid(), now,
            new("cpu", "CPU", 60), new("gpu", "GPU", 55), 0, []);
        Assert.DoesNotThrow(() => PerformanceTemperatureGuard.Check(config, snapshot, true, now));
        Assert.Throws<PerformanceStoppedException>(() => PerformanceTemperatureGuard.Check(config, snapshot, false, now));
        Assert.Throws<PerformanceStoppedException>(() => PerformanceTemperatureGuard.Check(config, snapshot with { Cpu = null }, true, now));
        Assert.Throws<PerformanceStoppedException>(() => PerformanceTemperatureGuard.Check(config, snapshot, true,
            now + 4 * System.Diagnostics.Stopwatch.Frequency));
        Assert.Throws<PerformanceStoppedException>(() => PerformanceTemperatureGuard.Check(config,
            snapshot with { Gpu = new("gpu", "GPU", 90) }, true, now));
        Assert.DoesNotThrow(() => PerformanceTemperatureGuard.Check(new(PerformanceTestKind.CpuGpu), MacSensorSnapshot.Off, false, now));
    }

    [TestCase(double.NaN)]
    [TestCase(double.PositiveInfinity)]
    [TestCase(19)]
    [TestCase(121)]
    public void InvalidTemperatureLimitsAreRejected(double value) => Assert.Throws<ArgumentException>(() =>
        new PerformanceConfiguration(PerformanceTestKind.CpuGpu, Sensors: true, CpuTemperatureLimit: value).Validate());

    [Test]
    public void NetworkRequiresConsentAndDiskRequiresAbsoluteFolder()
    {
        Assert.Throws<ArgumentException>(() => new PerformanceConfiguration(PerformanceTestKind.Network).Validate());
        Assert.DoesNotThrow(() => new PerformanceConfiguration(PerformanceTestKind.Network, Consent: true).Validate());
        Assert.Throws<ArgumentException>(() => new PerformanceConfiguration(PerformanceTestKind.Disk, Directory: "relative").Validate());
        Assert.Throws<ArgumentException>(() => new PerformanceConfiguration(PerformanceTestKind.CpuGpu, Seconds: 1801).Validate());
        Assert.That(new PerformanceConfiguration(PerformanceTestKind.Disk).DeadlineSeconds, Is.GreaterThan(60));
    }

    [Test]
    public void MedianUsesOnlyFiniteMeasurementsAndDoesNotInventEmptyResults()
    {
        Assert.That(PerformanceStatistics.Median([3, 1, 2, double.NaN]), Is.EqualTo(2));
        Assert.That(PerformanceStatistics.Median([4, 1, 3, 2]), Is.EqualTo(2.5));
        Assert.Throws<InvalidOperationException>(() => PerformanceStatistics.Median([]));
    }

    [Test]
    public async Task WorkerProtocolRejectsTruncationAndOversizedMessages()
    {
        using var packets = new StringReader("one\r\ntwo\n");
        Assert.That(await PerformanceRunCoordinator.ReadBoundedLine(packets, CancellationToken.None), Is.EqualTo("one"));
        Assert.That(await PerformanceRunCoordinator.ReadBoundedLine(packets, CancellationToken.None), Is.EqualTo("two"));
        Assert.That(await PerformanceRunCoordinator.ReadBoundedLine(packets, CancellationToken.None), Is.Null);
        using var valid = new StringReader(JsonSerializer.Serialize(new WorkerMessage("result", State: PerformanceRunState.Stopped)) + "\n");
        Assert.That((await PerformanceRunCoordinator.ReadBoundedLine(valid, CancellationToken.None))!, Does.Contain("result"));
        using var truncated = new StringReader("missing newline");
        Assert.ThrowsAsync<InvalidDataException>(async () => await PerformanceRunCoordinator.ReadBoundedLine(truncated, CancellationToken.None));
        using var oversized = new StringReader(new string('x', 65537) + "\n");
        Assert.ThrowsAsync<InvalidDataException>(async () => await PerformanceRunCoordinator.ReadBoundedLine(oversized, CancellationToken.None));
    }

    [Test]
    public void StoppedReportKeepsConfigurationAndPartialEvidence()
    {
        var config = new PerformanceConfiguration(PerformanceTestKind.Disk, Directory: "/tmp", Passes: 3);
        var report = new PerformanceReport(Guid.NewGuid(), DateTimeOffset.UnixEpoch, config, PerformanceRunState.Stopped,
            "Stopped by user.", [new("Completed pass", 2, [new("Write", 500, "MB/s")], 1)], "test environment");
        var copy = report.CopyText();
        Assert.That(copy, Does.Contain("Stopped").And.Contain("Completed pass").And.Contain("Passes: 3").And.Contain("500 MB/s"));
        Assert.That(report.Configuration.Passes, Is.EqualTo(3));
    }

    [AvaloniaTest]
    public async Task NavigationKeepsActiveTestStopAndRejectsLateUpdatesAfterCompletion()
    {
        var runner = new ControlledRunner();
        var window = new PerformanceTestsWindow(() => MacSensorSnapshot.Off, () => false, () => false, runner);
        window.Show(); Dispatcher.UIThread.RunJobs();
        try
        {
            var start = window.FindControl<Button>("RunTest")!;
            start.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var run = window.ActionTask!;
            Assert.That(runner.Active?.Kind, Is.EqualTo(PerformanceTestKind.CpuGpu));
            var navigation = window.FindControl<ListBox>("Navigation")!;
            navigation.SelectedIndex = 2;
            Assert.That(start.Content, Is.EqualTo("Stop CPU/GPU Stress Test"));
            Assert.That(start.IsEnabled, Is.True, "Stop stays available on an unconfigured disk page.");
            runner.Publish(new("Workload", 1, [new("CPU utilization", 70, "%")]));
            Dispatcher.UIThread.RunJobs();
            Assert.That(window.FindControl<TextBlock>("RunStatus")!.Text, Does.Contain("CPU/GPU Stress Test"));
            Assert.That(window.FindControl<Button>("CopyResult")!.IsEnabled, Is.True);
            var partial = window.CopySnapshot()!;
            Assert.That(partial.Configuration.Kind, Is.EqualTo(PerformanceTestKind.CpuGpu));
            Assert.That(partial.Reason, Does.Contain("still running"));
            Assert.That(partial.Updates, Has.Length.EqualTo(1));
            start.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await window.ActionTask!; await run; Dispatcher.UIThread.RunJobs();
            Assert.That(runner.Stops, Is.EqualTo(1));
            Assert.That(start.Content, Is.EqualTo("Start test"));
            Assert.That(start.IsEnabled, Is.True, "Disk has an app-owned default scratch folder after CPU stop.");
            navigation.SelectedIndex = 0;
            Assert.That(window.FindControl<Button>("CopyResult")!.IsEnabled, Is.True);
            runner.Publish(new("Late stale packet", 2, [])); Dispatcher.UIThread.RunJobs();
            Assert.That(window.FindControl<TextBlock>("RunStatus")!.Text, Does.Not.Contain("Late"));
        }
        finally { window.Close(); }
    }

    private sealed class ControlledRunner : IPerformanceRunCoordinator
    {
        public PerformanceRunState State { get; private set; }
        public PerformanceConfiguration? Active { get; private set; }
        public Guid ActiveRunId { get; private set; }
        public DateTimeOffset StartedAt { get; private set; }
        public event Action<Guid, PerformanceUpdate>? Updated;
        private readonly TaskCompletionSource<PerformanceReport> _completion = new();
        private readonly List<PerformanceUpdate> _published = [];
        public int Stops { get; private set; }
        public Task<PerformanceReport> Start(PerformanceConfiguration configuration)
        {
            Active = configuration; ActiveRunId = Guid.NewGuid(); State = PerformanceRunState.Running; StartedAt = DateTimeOffset.UtcNow;
            return _completion.Task;
        }
        public void Publish(PerformanceUpdate update)
        { _published.Add(update with { Preview = null }); Updated?.Invoke(ActiveRunId, update); }
        public void Finish(PerformanceRunState state)
        {
            var configuration = Active!; Active = null; State = state;
            _completion.SetResult(new(ActiveRunId, DateTimeOffset.UtcNow, configuration, state,
                state == PerformanceRunState.Completed ? "Completed." : "Stopped by user.", _published.ToArray(), "test fixture"));
        }
        public Task Stop()
        {
            Stops++; Finish(PerformanceRunState.Stopped);
            return Task.CompletedTask;
        }
    }

    [AvaloniaTest]
    public void AllPagesOpenAndNetworkConsentResetsWhenProviderChanges()
    {
        var window = new PerformanceTestsWindow();
        window.Show(); Dispatcher.UIThread.RunJobs();
        try
        {
            var navigation = window.FindControl<ListBox>("Navigation")!;
            var fields = window.FindControl<WrapPanel>("ConfigurationFields")!;
            var start = window.FindControl<Button>("RunTest")!;
            for (var page = 0; page < 4; page++) { navigation.SelectedIndex = page; Dispatcher.UIThread.RunJobs(); }
            Assert.That(start.IsEnabled, Is.False);
            fields.GetLogicalDescendants().OfType<CheckBox>().Single().IsChecked = true;
            Assert.That(start.IsEnabled, Is.True);
            var provider = fields.GetLogicalDescendants().OfType<ComboBox>().Single();
            provider.SelectedIndex = 1;
            Assert.That(fields.GetLogicalDescendants().OfType<CheckBox>().Single().IsChecked, Is.False);
            Assert.That(start.IsEnabled, Is.False);
            navigation.SelectedIndex = 2;
            Assert.That(start.IsEnabled, Is.True, "Disk uses an app-owned default scratch folder.");
            Dispatcher.UIThread.RunJobs();
            var folder = fields.GetLogicalDescendants().OfType<Button>().Single(button => ButtonIcon.GetKind(button) == "Folder");
            Assert.That(folder.GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Path>().Any(path => path.Data == ButtonIcon.GeometryFor("Folder")), Is.True);
        }
        finally { window.Close(); }
    }

    [AvaloniaTest]
    [TestCase(1120)]
    [TestCase(680)]
    public async Task NavigationTooltipsOpenOnHoverAndCloseOnExit(int width)
    {
        var window = new PerformanceTestsWindow { Width = width };
        window.Show(); Dispatcher.UIThread.RunJobs();
        try
        {
            var navigation = window.FindControl<ListBox>("Navigation")!;
            var narrow = window.FindControl<ComboBox>("NarrowNavigation")!;
            for (var page = 0; page < 4; page++)
            {
                if (width == 680)
                {
                    narrow.SelectedIndex = page;
                    Dispatcher.UIThread.RunJobs();
                    await CheckHover(narrow, ((PerformanceNavigationItem)narrow.SelectedItem!).Title);
                    narrow.IsDropDownOpen = true;
                    Dispatcher.UIThread.RunJobs();
                }
                var container = width == 680 ? narrow.ContainerFromIndex(page)! : navigation.ContainerFromIndex(page)!;
                await CheckHover(container, ((PerformanceNavigationItem)navigation.Items[page]!).Title);
                narrow.IsDropDownOpen = false;
                Dispatcher.UIThread.RunJobs();
            }
        }
        finally { window.Close(); }

        static async Task CheckHover(Control control, string title)
        {
            var root = TopLevel.GetTopLevel(control)!;
            root.MouseMove(new Point(-10, -10)); Dispatcher.UIThread.RunJobs();
            Assert.That(ToolTip.GetTip(control), Is.EqualTo(title));
            var opened = 0;
            EventHandler<Avalonia.Interactivity.CancelRoutedEventArgs> onOpening = (_, _) => opened++;
            ToolTip.AddToolTipOpeningHandler(control, onOpening);
            try
            {
                var point = control.TranslatePoint(new Rect(control.Bounds.Size).Center, root)!.Value;
                root.MouseMove(point); Dispatcher.UIThread.RunJobs();
                Assert.That(control.IsPointerOver, Is.True);
                await Task.Delay(ToolTip.GetShowDelay(control) + 100);
                Dispatcher.UIThread.RunJobs();
                Assert.That(ToolTip.GetIsOpen(control), Is.True, title);
                Assert.That(opened, Is.EqualTo(1), title);
                root.MouseMove(new Point(-10, -10)); Dispatcher.UIThread.RunJobs();
                Assert.That(ToolTip.GetIsOpen(control), Is.False, title);
            }
            finally { ToolTip.RemoveToolTipOpeningHandler(control, onOpening); }
        }
    }

    [AvaloniaTest]
    public void NavigationSeparatesLabelsFromTitlesInBothLayouts()
    {
        var originalLanguage = UiText.Language;
        try
        {
            foreach (var language in UiText.Languages.Where(choice => choice.Id != "System"))
            foreach (var width in new[] { 1120, 680 })
            {
                UiText.Apply(language.Id);
                var window = new PerformanceTestsWindow { Width = width, Height = 704 };
                window.Show(); Dispatcher.UIThread.RunJobs();
                try
                {
                    var navigation = window.FindControl<ListBox>("Navigation")!;
                    var narrow = window.FindControl<ComboBox>("NarrowNavigation")!;
                    var labels = new[] { "CPU/GPU", "Memory", "Disk", "Network" };
                    var titles = new[] { "CPU/GPU Stress Test", "Memory Speed Test", "Disk Speed Test", "Network Speed Test" };
                    for (var page = 0; page < 4; page++)
                    {
                        if (width == 680) narrow.SelectedIndex = page;
                        else navigation.SelectedIndex = page;
                        Dispatcher.UIThread.RunJobs();
                        var item = (PerformanceNavigationItem)navigation.Items[page]!;
                        Assert.That(item.Label, Is.EqualTo(UiText.Get(labels[page])));
                        Assert.That(item.Title, Is.EqualTo(UiText.Get(titles[page])));
                        Assert.That(window.FindControl<TextBlock>("PageHeading")!.Text, Is.EqualTo(item.Title));
                        Assert.That(narrow.SelectedItem, Is.EqualTo(item));
                        if (width == 680) narrow.IsDropDownOpen = true;
                        Dispatcher.UIThread.RunJobs();
                        var container = width == 680 ? narrow.ContainerFromIndex(page)! : navigation.ContainerFromIndex(page)!;
                        Assert.That(Avalonia.Automation.AutomationProperties.GetName(container), Is.EqualTo(item.Title));
                        Assert.That(ToolTip.GetTip(container), Is.EqualTo(item.Title));
                        Assert.That(item.Icon, Is.EqualTo(ButtonIcon.GeometryFor(new[] { "PerformanceStress", "PerformanceMemory", "PerformanceDisk", "PerformanceNetwork" }[page])));
                        narrow.IsDropDownOpen = false;
                    }
                    Assert.That(window.FindControl<Grid>("PageLayout")!.ColumnDefinitions[0].Width.Value, Is.EqualTo(width == 680 ? 0 : 210));
                }
                finally { window.Close(); }
            }
        }
        finally { UiText.Apply(originalLanguage); }
    }

    [AvaloniaTest]
    public void NarrowWindowKeepsPageSelectionAndFooterAvailable()
    {
        var window = new PerformanceTestsWindow { Width = 680, Height = 520 };
        window.Show(); Dispatcher.UIThread.RunJobs();
        try
        {
            Assert.That(window.FindControl<ComboBox>("NarrowNavigation")!.IsVisible, Is.True);
            Assert.That(window.FindControl<Border>("Sidebar")!.IsVisible, Is.False);
            Assert.That(window.FindControl<Button>("RunTest")!.IsVisible, Is.True);
        }
        finally { window.Close(); }
    }
}

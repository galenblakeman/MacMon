using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.NUnit;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using MacMon;
using MonCore.MacOS;
using MonCore.Monitoring;
using NUnit.Framework;

namespace MonCore.MacOS.Tests;

[NonParallelizable]
public sealed class NextProductHotspotTests
{
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    private static T Field<T>(object target, string name) => (T)target.GetType().GetField(name, Private)!.GetValue(target)!;
    private static void Set(object target, string name, object? value) => target.GetType().GetField(name, Private)!.SetValue(target, value);
    private static object? Call(object target, string name, params object?[] args) => target.GetType().GetMethod(name, Private)!.Invoke(target, args);
    private static Task InvokeAsync(object target, string name, params object?[] args) => (Task)Call(target, name, args)!;

    [Test]
    public void DiagnosticConfigurationRequiresAnIsolatedMarkedProfileAndValidDuration()
    {
        var directory = Directory.CreateTempSubdirectory("macmon-diagnostic-config-");
        var oldPath = MacPaths.DiagnosticAppSupport;
        var active = typeof(DiagnosticSession).GetField("<Active>k__BackingField", BindingFlags.Static | BindingFlags.NonPublic)!;
        var seconds = typeof(DiagnosticSession).GetField("_seconds", BindingFlags.Static | BindingFlags.NonPublic)!;
        var oldActive = active.GetValue(null); var oldSeconds = seconds.GetValue(null);
        try
        {
            foreach (var args in new string[][] { [], ["--diagnostic-profile"], ["--diagnostic-profile", "relative"],
                ["--diagnostic-profile", directory.FullName, "--diagnostic-seconds", "30"] })
                Assert.Throws<ArgumentException>(() => DiagnosticSession.Configure(args));
            File.WriteAllText(Path.Combine(directory.FullName, ".macmon-diagnostic"), "");
            foreach (var duration in new[] { "bad", "29", "3661" })
                Assert.Throws<ArgumentException>(() => DiagnosticSession.Configure(["--diagnostic-profile", directory.FullName, "--diagnostic-seconds", duration]));
            MacPaths.DiagnosticAppSupport = directory.FullName;
            Assert.Throws<ArgumentException>(() => DiagnosticSession.Configure(["--diagnostic-profile", directory.FullName, "--diagnostic-seconds", "30"]));
            MacPaths.DiagnosticAppSupport = oldPath;
            foreach (var duration in new[] { "30", "3600", "3660" })
            {
                DiagnosticSession.Configure(["--diagnostic-profile", directory.FullName + Path.DirectorySeparatorChar, "--diagnostic-seconds", duration]);
                Assert.That(DiagnosticSession.Active, Is.True);
                Assert.That(MacPaths.AppSupport, Is.EqualTo(directory.FullName));
                Assert.That(seconds.GetValue(null), Is.EqualTo(int.Parse(duration)));
                MacPaths.DiagnosticAppSupport = oldPath;
            }
        }
        finally { active.SetValue(null, oldActive); seconds.SetValue(null, oldSeconds); MacPaths.DiagnosticAppSupport = oldPath; directory.Delete(true); }
    }

    [AvaloniaTest]
    public async Task MainUpdatesDistinguishUnavailableRestoredLiveAndOperationStatus()
    {
        await using var harness = new ProductWorkflowTests.MainHarness(); var main = harness.Window;
        var session = Field<MonitorSession>(main, "_session");
        main.ExecuteDesktopMenu(DesktopMenuAction.Compact, false);
        Call(main, "Update");
        Assert.That(main.FindControl<CompactView>("CompactPanel")!.Status, Does.Contain("Readings unavailable"));
        var sample = TablePresentationTests.Sample(); session.Record(sample, sample); Call(main, "Update");
        Assert.That(main.FindControl<CompactView>("CompactPanel")!.Status, Does.Contain("Restored history"));
        Set(session, "<HasLiveSample>k__BackingField", true); Call(main, "Update");
        Assert.That(main.FindControl<CompactView>("CompactPanel")!.Status, Does.StartWith("Live"));
        Set(session, "<Error>k__BackingField", SamplingError.ReadingsUnavailable); Call(main, "Update");
        Assert.That(main.FindControl<CompactView>("CompactPanel")!.Status, Does.Contain("Some readings are unavailable"));
        Set(main, "_operationStatus", "Operation finished"); Call(main, "Update");
        Assert.That(main.FindControl<CompactView>("CompactPanel")!.Status, Is.EqualTo("Operation finished"));
        main.ExecuteDesktopMenu(DesktopMenuAction.Full, false); Call(main, "Update");
        Assert.That(main.FindControl<TextBlock>("StatusLabel")!.Text, Is.EqualTo("Operation finished"));
        Set(main, "_operationStatus", ""); Set(session, "<HasLiveSample>k__BackingField", false); Call(main, "Update");
        Assert.That(main.FindControl<TextBlock>("StatusLabel")!.Text, Does.Contain("Restored history"));
    }

    [AvaloniaTest]
    public async Task DiagnosticEventsDistinguishInitialHealthOutageAndRecovery()
    {
        await using var harness = new ProductWorkflowTests.MainHarness(); var main = harness.Window;
        var session = Field<MonitorSession>(main, "_session");
        var folder = Path.Combine(harness.Directory, "log");
        using (LocalDiagnostics.Start(folder))
        {
            Call(main, "RecordDiagnosticState");
            Set(session, "<HasLiveSample>k__BackingField", true);
            Call(main, "RecordDiagnosticState"); Call(main, "RecordDiagnosticState");
            Set(session, "<Error>k__BackingField", SamplingError.ReadingsUnavailable);
            Call(main, "RecordDiagnosticState");
            Set(session, "<Error>k__BackingField", null); Call(main, "RecordDiagnosticState");
            var sample = TablePresentationTests.Sample(); session.Record(sample, sample);
            var state = main.DiagnosticState();
            Assert.That(state.ResourceSamples, Is.EqualTo(1)); Assert.That(state.WindowVisible, Is.True);
            Assert.That(state.NetworkOwners, Is.Zero); Assert.That(state.TrafficUnavailable, Is.True);
            main.Hide(); Assert.That(main.DiagnosticState().WindowVisible, Is.False); main.Show();
        }
        var events = File.ReadAllLines(Path.Combine(folder, "MacMon.log")).Select(line =>
        {
            using var json = JsonDocument.Parse(line); return json.RootElement.GetProperty("Event").GetString();
        }).ToArray();
        Assert.That(events.Count(e => e == "FirstHealthySample"), Is.EqualTo(1));
        Assert.That(events.Count(e => e == "SamplingRecovered"), Is.EqualTo(1));
        Assert.That(events, Does.Contain("SamplingUnavailable"));
    }

    [AvaloniaTest]
    public async Task HistoryWindowReusesItsWorkspaceAndRecoversFromUnreadableIncidents()
    {
        await using var harness = new ProductWorkflowTests.MainHarness(); var main = harness.Window;
        await InvokeAsync(main, "ShowHistory", new object?[] { null });
        var history = main.OwnedWindows.OfType<HistoryWindow>().Single();
        await InvokeAsync(main, "ShowHistory", new object?[] { null });
        Assert.That(main.OwnedWindows.OfType<HistoryWindow>().Single(), Is.SameAs(history));
        var sample = TablePresentationTests.Sample();
        var path = Path.Combine(harness.Directory, "retained.mmincident");
        IncidentWorkspace.Capture([sample], [], sample).Snapshot().Save(path);
        await InvokeAsync(main, "ShowHistory", path);
        Assert.That(main.OwnedWindows.OfType<HistoryWindow>().Single(), Is.SameAs(history));
        history.Close();
        await InvokeAsync(main, "ShowHistory", Path.Combine(harness.Directory, "missing.mmincident"));
        Assert.That(Field<string>(main, "_operationStatus"), Does.Contain("Could not open or save incident"));
        Assert.That(Field<bool>(main, "_loadingHistory"), Is.False);
        await InvokeAsync(main, "ShowHistory", path);
        Assert.That(main.OwnedWindows.OfType<HistoryWindow>().Count(), Is.EqualTo(1));
    }

    [AvaloniaTest]
    public async Task GuideDestinationsOpenTheExpectedPanelOrDialog()
    {
        await using var harness = new ProductWorkflowTests.MainHarness(); var main = harness.Window;
        foreach (var destination in Enum.GetValues<GuideDestination>())
        {
            var task = InvokeAsync(main, "NavigateGuide", destination);
            var owned = main.OwnedWindows.ToArray();
            if (destination == GuideDestination.History) Assert.That(owned.Single(), Is.TypeOf<HistoryWindow>());
            if (destination is GuideDestination.Appearance or GuideDestination.Monitoring or GuideDestination.Captures)
                Assert.That(owned.Single(), Is.TypeOf<SettingsWindow>());
            if (destination == GuideDestination.Export) Assert.That(owned.Single(), Is.TypeOf<ExportDialog>());
            foreach (var window in owned) window.Close(); await task;
            if (destination == GuideDestination.LogicalProcessors)
                Assert.That(main.FindControl<CpuChart>("Chart")!.Mode, Is.EqualTo(ResourceChartMode.LogicalProcessors));
            var expectedTab = destination switch { GuideDestination.Processes => 0, GuideDestination.Jobs => 1, GuideDestination.Usage => 3, GuideDestination.Connections => 2, _ => -1 };
            if (expectedTab >= 0) Assert.That(main.FindControl<TabControl>("DataTabs")!.SelectedIndex, Is.EqualTo(expectedTab));
        }
    }

    [Test]
    public void NativeApplicationTextHandlesNullEmptyUnicodeAndBoundedStrings()
    {
        if (!OperatingSystem.IsMacOS()) Assert.Ignore("Objective-C string conversion requires macOS.");
        var framework = NativeLibrary.Load("/System/Library/Frameworks/Foundation.framework/Foundation");
        var pool = Send(Class("NSAutoreleasePool"), Selector("new"));
        try
        {
            var method = typeof(DarwinApplicationApi).GetMethod("Text", BindingFlags.Static | BindingFlags.NonPublic)!;
            string Read(nint value) => (string)method.Invoke(null, [value])!;
            Assert.That(Read(0), Is.Empty);
            foreach (var text in new[] { "", "/Applications/MacMon.app", "磁盘/é/🙂", new string('x', 4096), new string('x', 4097) })
            {
                var value = SendString(Class("NSString"), Selector("stringWithUTF8String:"), text);
                Assert.That(value, Is.Not.EqualTo(nint.Zero));
                Assert.That(Read(value), Is.EqualTo(text.Length > 4096 ? "" : text));
            }
        }
        finally { Send(pool, Selector("drain")); NativeLibrary.Free(framework); }
    }
    [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_getClass")] private static extern nint Class([MarshalAs(UnmanagedType.LPUTF8Str)] string name);
    [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "sel_registerName")] private static extern nint Selector([MarshalAs(UnmanagedType.LPUTF8Str)] string name);
    [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")] private static extern nint Send(nint receiver, nint selector);
    [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")] private static extern nint SendString(nint receiver, nint selector, [MarshalAs(UnmanagedType.LPUTF8Str)] string value);

    [Test]
    public void SensorDetailsKeepFanAvailabilityDistinctAndStopPeaksAtGaps()
    {
        foreach (int? count in new int?[] { 0, null, 2, 3 })
        {
            var sensors = new MacSensorSnapshot(MacSensorStatus.Monitoring, Guid.NewGuid(), System.Diagnostics.Stopwatch.GetTimestamp(),
                new("cpu", "CPU sensor", 58), null, count,
                count == 0 ? [] : [new("fan1", "Fan 1", 0), new("fan2", "Exhaust", 1200)]);
            var sample = TablePresentationTests.Sample() with { Resources = sensors.Apply(new()) };
            var prior = sample with { Timestamp = sample.Timestamp.AddSeconds(-1), Resources = sample.Resources with
                { CpuTemperature = sample.Resources.CpuTemperature! with { Celsius = 85 } } };
            var rows = new List<ResourceDetailRow>();
            SensorPresentation.AddDetails(rows, ResourceMetric.Cpu, sample, sensors, false, [prior, sample]);
            Assert.That(rows.Single(r => r.Label == "Temperature peak · last 10 minutes").Value, Is.EqualTo("85 °C"));
            Assert.That(rows.Single(r => r.Label == "Temperature sensor").Value, Is.EqualTo("CPU sensor"));
            Assert.That(rows.Any(r => r.Label == "Sensor observation"), Is.True);
            if (count == 2) Assert.That(rows.Any(r => r.Label == "System fans"), Is.False);
            else Assert.That(rows.Single(r => r.Label == "System fans").Value,
                Is.EqualTo(count == 0 ? "No fans installed" : "Fan information unavailable"));
            if (count != 0)
            {
                Assert.That(rows.Single(r => r.Label == "Fan 1").Value, Is.EqualTo("0 RPM"));
                Assert.That(rows.Single(r => r.Label == "Exhaust").Value, Is.EqualTo("1,200 RPM"));
            }
            rows.Clear();
            SensorPresentation.AddDetails(rows, ResourceMetric.Cpu, sample, sensors, false, [prior, prior with { IsGap = true }, sample]);
            Assert.That(rows.Single(r => r.Label == "Temperature peak · last 10 minutes").Value, Is.EqualTo("58 °C"));
        }
    }

    [AvaloniaTest]
    public void ChartRenderingCoversAllModesWithSelectionAndCaptureMarkers()
    {
        var output = Environment.GetEnvironmentVariable("MACMON_CHART_RENDER_OUTPUT");
        if (output is not null) Directory.CreateDirectory(output);
        var samples = ResourceChartTests.Samples().Select(s => s with { Resources = s.Resources with
        {
            DiskName = "disk0", SecondaryDiskName = "disk1", DiskReadBytesPerSecond = 2048, DiskWriteBytesPerSecond = 4096,
            DiskResponseSeconds = .004, DiskActivePercent = 20, SecondaryDiskActivePercent = 10, SecondaryDiskResponseSeconds = .002,
            CpuTemperature = new(Guid.Parse("12345678-1234-1234-1234-123456789abc"), "CPU", "CPU", "sensor", "CPU", 50 + s.TotalCpuPercent!.Value / 4, "fixture")
        } }).ToArray();
        var selected = samples[90];
        var chart = new CpuChart { VisibleMetrics = 63, SelectedTimestamp = selected.MonotonicTimestamp,
            Captures = [new(Guid.Empty, SampleKey.Of(selected), CaptureMetric.Cpu, "CPU", "unused")] };
        var window = new Window { Width = 800, Height = 480, Content = chart };
        try
        {
            UiText.Apply("en"); ((App)Application.Current!).ApplyAppearance("Dark", "Classic"); window.Show();
            foreach (var width in new[] { 220, 800 })
            foreach (var mode in Enum.GetValues<ResourceChartMode>())
            foreach (var focus in mode == ResourceChartMode.Focus ? new[] { 0, 2, 3, 5 } : new[] { 0 })
            {
                window.Width = width; chart.Mode = mode; chart.FocusMetric = focus; chart.Update(samples);
                Dispatcher.UIThread.RunJobs();
                using var frame = window.CaptureRenderedFrame(); Assert.That(frame, Is.Not.Null);
                Assert.That(chart.Panels.Length, Is.GreaterThan(0));
                if (output is not null) frame!.Save(Path.Combine(output, $"chart-{width}-{mode}-{focus}.png"), PngBitmapEncoderOptions.Default);
            }
        }
        finally { window.Close(); UiText.Apply("en"); }
    }
}

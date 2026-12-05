using System.Diagnostics;
using System.Net;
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

public sealed class DashboardParityTests
{
    private static MonitorSample[] Samples() => ResourceChartTests.Samples().Select(s => s with
    {
        Resources = s.Resources with { CpuKernelPercent = 15, SendBytesPerSecond = 250000,
            DiskName = "disk0", DiskReadBytesPerSecond = 1000000, DiskWriteBytesPerSecond = 250000,
            DiskResponseSeconds = .012, SecondaryDiskName = "disk1", SecondaryDiskResponseSeconds = .003 }
    }).ToArray();

    [Test]
    public void FocusDirectionsAndLatencyKeepNativeUnitsAndUnavailableIntervals()
    {
        var sample = Samples()[0];
        Assert.That(FocusChartData.Kernel(sample), Is.EqualTo(15));
        Assert.That(FocusChartData.Kernel(sample with { TotalCpuPercent = 10 }), Is.Null);
        Assert.That(FocusChartData.NetworkMaximum([sample]), Is.EqualTo(500000), "Upload determines the shared Focus scale when larger");
        Assert.That(ResourceCharts.Maximum([sample], 120, 2), Is.LessThan(250000), "Overlay retains the download scale");
        Assert.That(FocusChartData.Latency(sample, 3), Is.EqualTo(12), "Counter seconds are displayed as milliseconds");
        Assert.That(FocusChartData.Latency(sample, 5), Is.EqualTo(3));
        Assert.That(FocusChartData.Disk(sample, 3, true), Is.EqualTo(250000));
        var gap = sample with { IsGap = true };
        Assert.That(new[] { FocusChartData.Kernel(gap), FocusChartData.Send(gap), FocusChartData.Disk(gap, 3, false), FocusChartData.Latency(gap, 3) }, Is.All.Null);
        var invalid = sample with { Resources = sample.Resources with { SendBytesPerSecond = double.NaN, DiskResponseSeconds = -1 } };
        Assert.That(FocusChartData.Send(invalid), Is.Null);
        Assert.That(FocusChartData.Latency(invalid, 3), Is.Null);
        var legacy = sample with { Resources = sample.Resources with { DiskName = "/System/Volumes/Data", DiskReadBytesPerSecond = null, DiskWriteBytesPerSecond = null } };
        Assert.That(FocusChartData.Latency(legacy, 3), Is.Null, "An old aggregate must not borrow a device's latency");
        Assert.That(FocusChartData.Disk(legacy, 5, false), Is.Null);
    }

    [AvaloniaTest]
    public void FocusDetailsRenderAndKeepEveryLaneInspectable()
    {
        var output = Environment.GetEnvironmentVariable("MACMON_RENDER_OUTPUT");
        if (output is not null) Directory.CreateDirectory(output);
        foreach (var theme in new[] { "Light", "Dark" })
        foreach (var focus in new[] { 0, 1, 2, 3, 4, 5 })
        {
            ((App)Application.Current!).ApplyAppearance(theme, "Classic", "Bowl");
            var chart = new CpuChart { Mode = ResourceChartMode.Focus, FocusMetric = focus, VisibleMetrics = 63 };
            chart.Update(Samples());
            var window = new Window { Width = 800, Height = 460, Content = chart };
            try
            {
                window.Show(); Dispatcher.UIThread.RunJobs();
                var panels = chart.Panels;
                Assert.That(panels.Count(p => p.Detail != ChartDetail.None), Is.EqualTo(focus is 3 or 5 ? 2 : 0));
                Assert.That(panels.Select(ResourceCharts.Plot).All(p => p.Width > 0 && p.Height > 0), Is.True);
                Assert.That(panels.Select(ResourceCharts.Plot).Select(p => p.X).Distinct().Count(), Is.EqualTo(1));
                MonitorSample? selected = null; chart.SampleSelected += s => selected = s;
                foreach (var panel in panels)
                {
                    var point = ResourceCharts.Plot(panel).Center;
                    window.MouseDown(point, Avalonia.Input.MouseButton.Left);
                    window.MouseUp(point, Avalonia.Input.MouseButton.Left);
                    Assert.That(selected?.MonotonicTimestamp, Is.EqualTo(Samples()[60].MonotonicTimestamp));
                }
                using var frame = window.CaptureRenderedFrame(); Assert.That(frame, Is.Not.Null);
                if (output is not null) frame!.Save(Path.Combine(output, $"focus-{focus}-{theme}.png"), PngBitmapEncoderOptions.Default);
            }
            finally { window.Close(); }
        }
        var onlyDisk = ResourceCharts.Panels(new(800, 400), 8, ResourceChartMode.Focus, 3);
        Assert.That(onlyDisk.Select(p => p.Detail), Is.EqualTo(new[] { ChartDetail.None, ChartDetail.DiskIo, ChartDetail.DiskLatency }));
    }

    [Test]
    public void CapturedUsageNavigationCannotJumpToANewerProcess()
    {
        var first = TablePresentationTests.Sample(); var p = first.Processes[1];
        var next = first with { MonotonicTimestamp = first.MonotonicTimestamp + Stopwatch.Frequency,
            Timestamp = first.Timestamp.AddSeconds(1), Processes = [p with { CreationTicks = p.CreationTicks + 1 }] };
        var app = new AppUsage(MacFrameSource.IdentityPolicy.ExecutableKey(p), p.Name, p.ImagePath, p.AppName,
            p.Publisher, 1, 1, null, 1, 1, false, SampleKey.Of(next));
        Assert.That(UsageNavigation.Resolve(app, [first, next], next, first), Is.EqualTo(new UsageProcessTarget(first, p, true)));
        Assert.That(UsageNavigation.Resolve(app, [next], next, first), Is.Null);
    }

    [Test]
    public void CombinedConnectionHistoryDoesNotDependOnSortOrHideMissingSendRates()
    {
        var capture = TrafficIntegrationTests.Capture(1, 100);
        var row = ConnectionsPresentation.All(capture, []).Single();
        Assert.That(ConnectionTrafficPresentation.Trails([row], [capture], capture, false, combined: true).Single().TrafficTrail.Values.Single(), Is.EqualTo(3000));
        var missing = capture with { Network = capture.Network! with { Processes = capture.Network.Processes.Select(p => p with { SendBytesPerSecond = null }).ToArray() } };
        Assert.That(ConnectionTrafficPresentation.Trails([row], [missing], missing, false, combined: true).Single().TrafficTrail.Values.Single(), Is.Null);
    }

    [Test]
    public void CorrelatedRestartHistoryRestoresExactConnectionObservations()
    {
        var folder = Path.Combine(Path.GetTempPath(), "macmon-endpoint-parity-" + Guid.NewGuid()); Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, "history.gz");
        MonitorSession Session() => new(() => throw new NotSupportedException(), () => new(), a => a(), identityPolicy: MacFrameSource.IdentityPolicy,
            retainConnectionProcessSamples: false, retainUsageHistory: true);
        try
        {
            var capture = TrafficIntegrationTests.Capture(1, 100);
            var sample = capture.Sample with { Timestamp = DateTimeOffset.UtcNow.AddSeconds(-1), Processes = capture.Owners };
            var endpoint = new NetworkConnection(capture.Owners[0].ProcessId, capture.Owners[0].CreationTicks,
                TransportProtocol.Udp, new(IPAddress.Loopback, 1234)) { LifetimeDomain = ProcessLifetimeDomain.UnixMicroseconds };
            var source = Session();
            source.Record(sample, sample, connections: new([endpoint], new(true), new(true)), network: capture.Network);
            MacHistoryFiles.Save(path, [new(sample, "boot")], source.CaptureInvestigation());
            var files = MacHistoryFiles.Load(path, 1800, DateTimeOffset.UtcNow, 100 * Stopwatch.Frequency);
            Assert.That(files.History.Error, Is.Null); Assert.That(files.Investigation, Is.Not.Null);
            var restored = Session(); foreach (var entry in files.History.Entries) restored.Record(entry.Sample);
            restored.RestoreInvestigation(files.Investigation!.Rebase(files.History.Entries.Select(e => e.Sample).ToArray(), files.History.RebasedKeys));
            var actual = restored.Connections.Find(restored.Latest!);
            Assert.That(actual?.Connections?.Connections.Single(), Is.EqualTo(endpoint));
            Assert.That(actual?.Network?.Processes.Single().ReceivedBytes, Is.EqualTo(100));
            Assert.That(restored.Connections.Find(sample), Is.Null, "Original clock keys must not select a rebased observation");
        }
        finally { Directory.Delete(folder, true); }
    }

    [AvaloniaTest]
    public void PreferencesKeepSaveReachableAtWinMonMinimumSize()
    {
        var output = Environment.GetEnvironmentVariable("MACMON_RENDER_OUTPUT");
        foreach (var language in new[] { "en", "de", "ja" })
        {
            UiText.Apply(language);
            var window = new SettingsWindow(new(), [], 0, true, _ => Task.FromResult<string?>(null)) { Width = 640, Height = 320 };
            try
            {
                window.Show(); Dispatcher.UIThread.RunJobs();
                var sections = window.FindControl<ListBox>("Sections")!;
                for (var i = 0; i < SettingsSection.Count; i++)
                {
                    sections.SelectedIndex = i; Dispatcher.UIThread.RunJobs();
                    var save = window.FindControl<Button>("SaveSettings")!;
                    var end = save.TranslatePoint(new Point(save.Bounds.Width, save.Bounds.Height), window)!.Value;
                    Assert.That(end.X, Is.LessThanOrEqualTo(640)); Assert.That(end.Y, Is.LessThanOrEqualTo(320));
                    foreach (var name in i switch
                    {
                        SettingsSection.General => new[] { "StartupViewChoice", "ShortcutChoice", "LanguageChoice" },
                        SettingsSection.Appearance => new[] { "ThemeChoice", "PaletteChoice", "TemperatureUnitChoice" },
                        SettingsSection.Devices => new[] { "NetworkChoice", "PrimaryDiskChoice", "SecondaryDiskChoice" },
                        _ => Array.Empty<string>()
                    })
                    {
                        var field = window.FindControl<ComboBox>(name)!;
                        var right = field.TranslatePoint(new Point(field.Bounds.Width, 0), window)!.Value.X;
                        Assert.That(right, Is.LessThanOrEqualTo(640), $"{language}: {name} must fit the narrow page");
                    }
                }
                sections.SelectedIndex = 0; Dispatcher.UIThread.RunJobs();
                using var frame = window.CaptureRenderedFrame();
                if (output is not null) { Directory.CreateDirectory(output); frame!.Save(Path.Combine(output, $"preferences-minimum-{language}.png"), PngBitmapEncoderOptions.Default); }
            }
            finally { window.Close(); }
        }
        UiText.Apply("en");
    }
}

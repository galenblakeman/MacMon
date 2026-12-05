using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.NUnit;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using MacMon;
using MonCore.Monitoring;
using NUnit.Framework;

namespace MonCore.MacOS.Tests;

public sealed class HistoryNetworkIoTests
{
    private static readonly Guid Session = Guid.Parse("3d52775c-9576-4b29-9c49-b22dffb19a17");
    private static readonly DateTimeOffset Start = new(2026, 12, 5, 12, 0, 0, TimeSpan.Zero);
    private static ConnectionCapture Capture(int second)
    {
        var owner = new ProcessUsage(42, 100, "Browser", 0) { LifetimeDomain = ProcessLifetimeDomain.UnixMicroseconds, ImagePath = "/Applications/Browser.app/Contents/MacOS/Browser" };
        var reading = new ProcessNetworkReading(42, 100, second * 100 + 5000, second * 200 + 9000, 100, 200)
        { LifetimeDomain = owner.LifetimeDomain, ImagePath = owner.ImagePath, IntervalReceivedBytes = second * 100, IntervalSentBytes = second * 200, IsCurrent = true };
        var sample = new MonitorSample(Start.AddSeconds(second), 0, [owner], 0, MonotonicTimestamp: (second + 1L) * Stopwatch.Frequency)
        { IntervalSeconds = 1, Resources = new() { NetworkId = "en0", NetworkName = "Wi-Fi", ReceiveBytesPerSecond = 10000, SendBytesPerSecond = 20000 } };
        return new(sample, null, [owner], new(second * Stopwatch.Frequency, Stopwatch.Frequency, ProcessNetworkQuality.Incomplete, [reading])
        { Owners = [owner], ObservationSessionId = Session, IncompleteReasons = ProcessNetworkIncompleteReason.NativeLoss });
    }
    private static IncidentWorkspace Workspace(params ConnectionCapture[] captures) => IncidentWorkspace.Capture(captures.Select(c => c.Sample).ToArray(), captures, captures[captures.Length / 2].Sample);
    private static void Tab(HistoryWindow window) => window.FindControl<TabControl>("DetailViews")!.SelectedItem = window.FindControl<TabItem>("NetworkIoTab");

    [Test]
    public void SelectedSessionBytesAndWindowDeltasHaveDifferentSemanticsAndIndependentInterfaceRates()
    {
        var workspace = Workspace(Enumerable.Range(0, 61).Select(Capture).ToArray());
        var selected = NetworkIoInspection.Inspect(workspace, NetworkIoRange.Selected).Processes.Single();
        Assert.That(selected.Received, Is.EqualTo(8000)); Assert.That(selected.Sent, Is.EqualTo(15000));
        var around = NetworkIoInspection.Inspect(workspace, NetworkIoRange.AroundSelection);
        Assert.That(around.Observations, Is.EqualTo(31)); Assert.That(around.Processes.Single().Received, Is.EqualTo(3000));
        Assert.That(around.Processes.Single().Sent, Is.EqualTo(6000)); Assert.That(around.Processes.Single().Receive, Is.EqualTo(100));
        Assert.That(around.Interfaces.Single().Receive, Is.EqualTo(10000)); Assert.That(around.Partial, Is.EqualTo(31));
        Assert.That(around.Reasons.HasFlag(ProcessNetworkIncompleteReason.NativeLoss), Is.True);
        Assert.That(NetworkIoInspection.Inspect(workspace, NetworkIoRange.Entire).Processes.Single().Received, Is.EqualTo(6000));
    }

    [Test]
    public void GapsMissingTrafficResetsAndCollectorSessionsNeverCreateFalseWindowBytes()
    {
        var first = Capture(0); var second = Capture(1); var third = Capture(2);
        Assert.That(NetworkIoInspection.Inspect(Workspace(first, third), NetworkIoRange.Entire).Processes.Single().Received, Is.EqualTo(200));
        // Over 2.5 seconds is a discontinuity, even when there is no explicit gap marker.
        Assert.That(NetworkIoInspection.Inspect(Workspace(first, Capture(4)), NetworkIoRange.Entire).Processes.Single().Received, Is.Null);
        var gap = second with { Sample = second.Sample with { IsGap = true } };
        var snapshot = NetworkIoInspection.Inspect(Workspace(first, gap, third), NetworkIoRange.Entire);
        Assert.That(snapshot.Gaps, Is.EqualTo(1)); Assert.That(snapshot.Processes.Single().Received, Is.Null);
        snapshot = NetworkIoInspection.Inspect(Workspace(first, second with { Network = null }, third), NetworkIoRange.Entire);
        Assert.That(snapshot.Missing, Is.EqualTo(1)); Assert.That(snapshot.Processes.Single().Received, Is.Null);
        var reset = third with { Network = third.Network! with { Processes = [third.Network!.Processes[0] with { IntervalReceivedBytes = 0 }] } };
        Assert.That(NetworkIoInspection.Inspect(Workspace(Capture(1), reset), NetworkIoRange.Entire).Processes.Single().Received, Is.Null);
        var restarted = second with { Network = second.Network! with { ObservationSessionId = Guid.NewGuid() } };
        snapshot = NetworkIoInspection.Inspect(Workspace(first, restarted), NetworkIoRange.Entire);
        Assert.That(snapshot.Processes, Has.Count.EqualTo(2)); Assert.That(snapshot.Processes.All(row => row.Received is null), Is.True);
        var legacy = second with { Network = second.Network! with { Processes = [second.Network!.Processes[0] with { IntervalReceivedBytes = null, IntervalSentBytes = null }] } };
        Assert.That(NetworkIoInspection.Inspect(Workspace(first, legacy), NetworkIoRange.Entire).Processes.Single().Received, Is.Null);
    }

    [Test]
    public void UnknownZeroRetainedOnlyAndUnavailableRatesStayDistinctAndRowsAreBounded()
    {
        var capture = Capture(0); var reading = capture.Network!.Processes[0];
        ConnectionCapture With(ProcessNetworkReading value, ProcessNetworkQuality quality = ProcessNetworkQuality.None) => capture with { Network = capture.Network with { Processes = [value], Quality = quality } };
        var unknown = NetworkIoInspection.Inspect(Workspace(With(reading with { ReceiveBytesPerSecond = null, SendBytesPerSecond = double.NaN })), NetworkIoRange.Selected).Processes.Single();
        Assert.That(unknown.Receive, Is.Null); Assert.That(unknown.Send, Is.Null);
        var zero = NetworkIoInspection.Inspect(Workspace(With(reading with { ReceiveBytesPerSecond = 0, ReceivedBytes = 0 })), NetworkIoRange.Selected).Processes.Single();
        Assert.That(zero.Receive, Is.Zero); Assert.That(zero.Received, Is.Zero);
        Assert.That(NetworkIoInspection.Inspect(Workspace(With(reading with { IsCurrent = false })), NetworkIoRange.Selected).Processes.Single().Receive, Is.Null);
        Assert.That(NetworkIoInspection.Inspect(Workspace(With(reading, ProcessNetworkQuality.WarmingUp)), NetworkIoRange.Selected).Processes.Single().Receive, Is.Null);
        Assert.That(NetworkIoInspection.Inspect(Workspace(With(reading, ProcessNetworkQuality.Unavailable)), NetworkIoRange.Selected).Processes, Is.Empty);
        var owners = Enumerable.Range(1, 150).Select(pid => capture.Owners[0] with { ProcessId = pid }).ToArray();
        var many = capture with { Owners = owners, Network = capture.Network with { Owners = owners, Processes = owners.Select(owner => reading with { ProcessId = owner.ProcessId }).ToArray() } };
        var snapshot = NetworkIoInspection.Inspect(Workspace(many), NetworkIoRange.Selected);
        Assert.That(snapshot.TotalProcesses, Is.EqualTo(150)); Assert.That(snapshot.Processes, Has.Count.EqualTo(128));
    }

    [Test]
    public void LifetimePathImageAndOwnerVerificationPreventPidOnlyAttribution()
    {
        var first = Capture(0); var next = Capture(1); var owner = next.Owners[0]; var reading = next.Network!.Processes[0];
        var wrongPath = next with { Network = next.Network with { Processes = [reading with { ImagePath = "/wrong" }] } };
        Assert.That(NetworkIoInspection.Inspect(Workspace(wrongPath), NetworkIoRange.Selected).Processes, Is.Empty);
        foreach (var variant in new[] { reading with { CreationTicks = 200 }, reading with { ExecutableUuid = Guid.NewGuid() }, reading with { ImagePath = "/new/app" } })
        {
            var changedOwner = owner with { CreationTicks = variant.CreationTicks, ImagePath = variant.ImagePath! };
            var changed = next with { Owners = [changedOwner], Network = next.Network with { Owners = [changedOwner], Processes = [variant] } };
            var snapshot = NetworkIoInspection.Inspect(Workspace(first, changed), NetworkIoRange.Entire);
            Assert.That(snapshot.Processes, Has.Count.EqualTo(2)); Assert.That(snapshot.Processes.All(row => row.Received is null), Is.True);
        }
        var duplicate = next with { Network = next.Network with { Processes = [reading, reading] } };
        Assert.That(NetworkIoInspection.Inspect(Workspace(duplicate), NetworkIoRange.Selected).Processes.Single().Readings, Is.EqualTo(1));
    }

    [AvaloniaTest]
    public async Task DetailsAreLazyFollowSelectionAndSurviveSaveTrimOpenAndRefresh()
    {
        var captures = Enumerable.Range(0, 91).Select(Capture).ToArray(); var workspace = Workspace(captures);
        var folder = Directory.CreateTempSubdirectory("network-io-history-");
        var window = new HistoryWindow(workspace, reload: () => new(IncidentWorkspace.Capture([], [], null), null, null)); window.Show();
        try
        {
            Assert.That(window.FindControl<ListBox>("NetworkIoList")!.ItemsSource, Is.Null);
            Tab(window); Dispatcher.UIThread.RunJobs();
            var list = window.FindControl<ListBox>("NetworkIoList")!;
            Assert.That(list.ItemsSource!.Cast<HistoryNetworkIoRow>().Single().Received, Is.EqualTo("3.0 KB"));
            Assert.That(window.FindControl<TextBlock>("NetworkIoCoverage")!.Text, Does.Contain("Native traffic messages"));
            window.FindControl<ComboBox>("NetworkIoRangeChoice")!.SelectedIndex = 0;
            Assert.That(list.ItemsSource!.Cast<HistoryNetworkIoRow>().Single().Received, Is.EqualTo("9.5 KB"));
            window.FindControl<Slider>("ObservationSlider")!.Value = 44;
            Assert.That(list.ItemsSource!.Cast<HistoryNetworkIoRow>().Single().Received, Is.EqualTo("9.4 KB"));
            window.FindControl<Slider>("ObservationSlider")!.Value = 45;
            var file = Path.Combine(folder.FullName, "saved.mmincident"); IncidentSaveRange.Slice(workspace.Snapshot(), 30).Save(file);
            await window.LoadSavedIncident(file);
            Assert.That(list.ItemsSource!.Cast<HistoryNetworkIoRow>().Single().Received, Is.EqualTo("9.5 KB"));
            window.FindControl<ComboBox>("NetworkIoRangeChoice")!.SelectedIndex = 2;
            Assert.That(list.ItemsSource!.Cast<HistoryNetworkIoRow>().Single().Received, Is.EqualTo("6.0 KB"));
            await window.Reload(); Assert.That(list.ItemsSource, Is.Empty);
            Assert.That(window.FindControl<TextBlock>("NetworkIoInterfaces")!.Text, Is.Empty);
        }
        finally { window.Close(); folder.Delete(true); }
    }

    [AvaloniaTest]
    public void NetworkDetailsRenderInEveryLanguageAndTheme()
    {
        var output = Environment.GetEnvironmentVariable("MACMON_RENDER_OUTPUT"); if (output is not null) Directory.CreateDirectory(output);
        try
        {
            foreach (var language in LocalizationTests.SupportedLanguages)
            foreach (var theme in new[] { "Light", "Dark" })
            {
                UiText.Apply(language); ((App)Application.Current!).ApplyAppearance(theme, "Classic");
                var window = new HistoryWindow(Workspace(Capture(0), Capture(1))) { Width = 1100, Height = 850 }; window.Show(); Tab(window); Dispatcher.UIThread.RunJobs();
                try
                {
                    Assert.That(window.FindControl<ListBox>("NetworkIoList")!.ItemsSource!.Cast<HistoryNetworkIoRow>().Single().Receive, Is.Not.EqualTo("—"));
                    if (output is not null)
                    { using var bitmap = new RenderTargetBitmap(new PixelSize(1100, 850)); bitmap.Render(window); bitmap.Save(Path.Combine(output, $"network-io-{language}-{theme}.png"), PngBitmapEncoderOptions.Default); }
                }
                finally { window.Close(); }
            }
        }
        finally { UiText.Apply("en"); ((App)Application.Current!).ApplyAppearance("Dark", "Classic"); }
    }
}

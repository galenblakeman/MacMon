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
using NUnit.Framework;
using MonCore.Monitoring;

namespace MonCore.MacOS.Tests;

public sealed class TrafficIntegrationTests
{
    private static readonly Guid Session = Guid.Parse("cf11daaa-6ce7-483b-a8de-e92e72492c77");
    private static readonly Guid Image = Guid.Parse("29938c48-9709-4861-919b-573443816d51");
    private static ProcessUsage Owner(string path = "/Applications/Browser.app/Contents/MacOS/Browser") =>
        new(42, 123, "Browser", 0) { LifetimeDomain = ProcessLifetimeDomain.UnixMicroseconds, ImagePath = path };
    private static ProcessNetworkReading Reading(ProcessUsage owner, long bytes, double? rate = 1000) =>
        new(owner.ProcessId, owner.CreationTicks, bytes, bytes * 2, rate, rate * 2)
        { LifetimeDomain = owner.LifetimeDomain, ImagePath = owner.ImagePath, ExecutableUuid = Image };
    internal static ConnectionCapture Capture(int second, long bytes, double? rate = 1000)
    {
        var owner = Owner(); var reading = Reading(owner, bytes, rate);
        var sample = new MonitorSample(DateTimeOffset.UnixEpoch.AddSeconds(second), 1, [owner], 0,
            MonotonicTimestamp: second * Stopwatch.Frequency);
        return new(sample, new([new(owner.ProcessId, owner.CreationTicks, TransportProtocol.Tcp,
            new(IPAddress.Loopback, 41000)) { LifetimeDomain = owner.LifetimeDomain }], new(true), new(true))
            { LifetimeDomain = owner.LifetimeDomain, ObservedMonotonicTimestamp = Stopwatch.GetTimestamp() }, [owner],
            new(second * Stopwatch.Frequency, Stopwatch.Frequency, ProcessNetworkQuality.Provisional | ProcessNetworkQuality.Incomplete, [reading])
            { Owners = [owner], ObservationSessionId = Session });
    }

    [Test]
    public void RatesSessionTotalsAndPeriodTotalsUseObservedCountersAtTheSelectedCapture()
    {
        var first = Capture(1, 100); var next = Capture(2, 300, 2000); var future = Capture(3, 9000);
        var history = new[] { first, next, future };
        var rates = ConnectionsPresentation.All(next, [], history).Single();
        Assert.That(rates.ReceiveValue, Is.EqualTo(2000)); Assert.That(rates.ReceiveText, Does.Contain("KB/s"));
        Assert.That(rates.ReceivedBytes, Is.EqualTo(300));
        var session = ConnectionsPresentation.All(first, [], history, -1).Single();
        Assert.That(session.ReceiveValue, Is.EqualTo(100), "A future capture cannot replace selected historical totals.");
        var minute = ConnectionsPresentation.All(next, [], history, 60).Single();
        Assert.That(minute.ReceivedBytes, Is.EqualTo(200)); Assert.That(minute.TrafficIncomplete, Is.True);
        Assert.That(ConnectionsPresentation.All(next, [], [], 60).Single().ReceiveValue, Is.Null);
    }

    [Test]
    public void DifferentMonitoringSessionsCannotBeSubtractedOrJoinedIntoTrails()
    {
        var first = Capture(1, 100); var second = Capture(2, 20);
        second = second with { Network = second.Network! with { ObservationSessionId = Guid.NewGuid() } };
        var history = new[] { first, second };
        var row = ConnectionsPresentation.All(second, [], history, 60).Single();
        Assert.That(row.ReceiveValue, Is.Null);
        var trail = ConnectionTrafficPresentation.Trails([row], history, second, false).Single().TrafficTrail;
        Assert.That(trail.Values.First(), Is.Null); Assert.That(trail.Values.Last(), Is.EqualTo(1000));
        Assert.That(ConnectionsPresentation.All(second, [], history, -1).Single().ReceiveValue, Is.EqualTo(20));
    }

    [Test]
    public void OldExecutableTotalsStaySeparateFromCurrentEndpointsAfterExec()
    {
        var capture = Capture(2, 200); var oldOwner = Owner("/old/app"); var current = capture.Owners.Single();
        capture = capture with { Network = capture.Network! with
        { Owners = [oldOwner, current], Processes = [Reading(oldOwner, 100, null), Reading(current, 200)] } };
        var rows = ConnectionsPresentation.All(capture, []);
        Assert.That(rows, Has.Length.EqualTo(2));
        Assert.That(rows.Single(row => row.Path == "/old/app").TcpCount, Is.Zero);
        Assert.That(rows.Single(row => row.Path == "/old/app").ReceivedBytes, Is.EqualTo(100));
        Assert.That(rows.Single(row => row.Path == "/old/app").ReceiveValue, Is.Null);
        Assert.That(rows.Single(row => row.Path == current.ImagePath).TcpCount, Is.EqualTo(1));
        Assert.That(rows.Single(row => row.Path == current.ImagePath).ReceivedBytes, Is.EqualTo(200));
    }

    [Test]
    public void UnavailableRatesDoNotBecomeZeroAndTrafficOnlyRowsSurviveEndpointFailure()
    {
        var capture = Capture(1, 200);
        capture = capture with { Connections = null, Network = capture.Network! with { Quality = ProcessNetworkQuality.Unavailable } };
        var rates = ConnectionsPresentation.All(capture, []).Single();
        Assert.That(rates.TcpText, Is.EqualTo("—")); Assert.That(rates.ReceiveText, Is.EqualTo("—"));
        Assert.That(ConnectionsPresentation.All(capture, [], trafficSeconds: -1).Single().ReceivedBytes, Is.EqualTo(200));
        var available = rates with { ReceiveValue = 5, ReceiveRateValue = 5 };
        foreach (var ascending in new[] { true, false })
            Assert.That(ConnectionsPresentation.Rows([rates, available], [], "", false, false, 3, ascending, 0).Last(), Is.SameAs(rates));
    }

    [Test]
    public void UnknownCurrentMembersBlockAGroupRateButRetiredMembersDoNot()
    {
        var capture = Capture(2, 100, 0); var owner = capture.Owners.Single();
        var peer = owner with { ProcessId = 43, CreationTicks = 456 };
        var missing = Reading(peer, 50, null) with { IsCurrent = true };
        capture = capture with { Network = capture.Network! with { Owners = [owner, peer], Processes = [Reading(owner, 100, 0), missing] } };
        var row = ConnectionsPresentation.All(capture, []).Single();
        Assert.That(row.ReceiveValue, Is.Null);
        Assert.That(ConnectionTrafficPresentation.Trails([row], [capture], capture, false).Single().TrafficTrail.Values.Single(), Is.Null);
        capture = capture with { Network = capture.Network with { Processes = [Reading(owner, 100, 0), missing with { IsCurrent = false }] } };
        Assert.That(ConnectionsPresentation.All(capture, []).Single().ReceiveValue, Is.Zero);
    }

    [Test]
    public void LateDiscoveredSessionBytesCannotLeakIntoARecentByteWindow()
    {
        var first = Capture(1, 100); var second = Capture(2, 1000);
        first = first with { Network = first.Network! with { Processes = [first.Network.Processes[0] with { IntervalReceivedBytes = 50, IntervalSentBytes = 100 }] } };
        second = second with { Network = second.Network! with { Processes = [second.Network.Processes[0] with { IntervalReceivedBytes = 70, IntervalSentBytes = 140 }] } };
        Assert.That(ConnectionsPresentation.All(second, [], [first, second], -1).Single().ReceivedBytes, Is.EqualTo(1000));
        Assert.That(ConnectionsPresentation.All(second, [], [first, second], 60).Single().ReceivedBytes, Is.EqualTo(20));
    }

    [Test]
    public void SamplingOptInAndRapidDisableEnableCreateFreshTrafficSessionsWithoutLosingResources()
    {
        var readers = new List<Traffic>();
        using var source = new MacFrameSource(new SystemReader(), new ProcessReader(), createTraffic: () =>
        { var reader = new Traffic(); readers.Add(reader); return reader; });
        Assert.That(source.Capture(new()).ObservedNetwork, Is.Null); Assert.That(readers, Is.Empty);
        source.PerAppTrafficEnabled = true;
        var observed = source.Capture(new());
        Assert.That(observed.ObservedNetwork!.Processes.Single().ReceivedBytes, Is.EqualTo(100));
        Assert.That(observed.ObservedNetwork.Processes.Single().ImagePath, Is.EqualTo(Owner().ImagePath));
        Assert.That(observed.Full.TotalCpuPercent, Is.Not.Null);
        var session = observed.ObservedNetwork.ObservationSessionId;
        source.Reset();
        Assert.That(source.Capture(new()).ObservedNetwork!.ObservationSessionId, Is.EqualTo(session));
        Assert.That(readers[0].Disposed, Is.False, "A resource baseline reset cannot erase the traffic session.");
        Assert.That(readers[0].GapMarked, Is.True);
        source.PerAppTrafficEnabled = false; source.PerAppTrafficEnabled = true;
        Assert.That(source.Capture(new()).ObservedNetwork!.ObservationSessionId, Is.Not.EqualTo(session));
        Assert.That(readers[0].Disposed, Is.True); Assert.That(readers.Count, Is.EqualTo(2));
        source.PerAppTrafficEnabled = false;
        Assert.That(source.Capture(new()).ObservedNetwork, Is.Null); Assert.That(readers[1].Disposed, Is.True);
    }

    [AvaloniaTest]
    public void TrafficSettingAndViewChoiceRoundTripAndRenderInBothLanguages()
    {
        var preferences = new MacPreferences { PerAppTrafficEnabled = true, ConnectionTrafficDisplay = 1, ConnectionTrafficLayoutVersion = 1, ConnectionSort = 4 };
        Assert.That(SettingsValues.From(preferences).ApplyTo(preferences, null).PerAppTrafficEnabled, Is.True);
        foreach (var language in LocalizationTests.SupportedLanguages)
        {
            UiText.Apply(language);
            var view = new ConnectionsView(); view.Restore(preferences);
            var history = Enumerable.Range(1, 31).Select(second => Capture(second, second * 1000, 2000 + second * 10)).ToArray();
            var window = new Window { Content = view, Width = 760, Height = 460 };
            try
            {
                window.Show(); view.Update(history[^1], history[^1].Sample, true, history); Dispatcher.UIThread.RunJobs();
                Assert.That(view.TrafficDisplayIndex, Is.EqualTo(1)); Assert.That(view.SortIndex, Is.EqualTo(4));
                var rows = (IEnumerable<ConnectionRow>)view.FindControl<ListBox>("ConnectionList")!.ItemsSource!;
                Assert.That(rows.Single().TrafficTrail.Values, Has.Count.EqualTo(31));
                Assert.That(rows.Single().ReceiveText, Does.Not.Contain("/s"));
                Assert.That(rows.Single().ReceiveRateText, Does.Contain("/s"));
                Assert.That(rows.Single().ReceivedBytesText, Does.Not.Contain("/s"));
                var prompt = view.FindControl<Border>("TrafficPrompt")!;
                var enable = view.FindControl<Button>("EnableTrafficMonitoring")!;
                Assert.That(prompt.IsVisible, Is.False, "Historical captures never ask to enable live monitoring.");
                Assert.That(view.FindControl<Button>("ConnectionTrafficSettings"), Is.Null);
                Assert.That(view.FindControl<Button>("ConnectionShowProcesses"), Is.Null);
                var output = Environment.GetEnvironmentVariable("MACMON_RENDER_OUTPUT");
                if (output is not null)
                {
                    Directory.CreateDirectory(output);
                    using var frame = window.CaptureRenderedFrame();
                    frame!.Save(Path.Combine(output, "traffic-" + language + ".png"), PngBitmapEncoderOptions.Default);
                }
                view.Restore(preferences with { PerAppTrafficEnabled = false });
                Assert.That(prompt.IsVisible, Is.False);
                view.Update(history[^1], history[^1].Sample, false, history);
                Dispatcher.UIThread.RunJobs(); window.UpdateLayout();
                Assert.That(prompt.IsVisible && enable.IsEnabled, Is.True);
                var requested = 0;
                view.TrafficSettingsRequested += () => requested++;
                enable.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                Assert.That(requested, Is.EqualTo(1));
                Assert.That(enable.Bounds.Width, Is.GreaterThan(20));
                Assert.That(enable.TranslatePoint(new(enable.Bounds.Width, 0), window)!.Value.X, Is.LessThanOrEqualTo(window.Width));
                if (output is not null)
                {
                    using var frame = window.CaptureRenderedFrame();
                    frame!.Save(Path.Combine(output, "traffic-prompt-" + language + ".png"), PngBitmapEncoderOptions.Default);
                }
                view.TrafficMonitoringEnabled = true;
                view.Update(history[^1] with { Network = null }, history[^1].Sample, false);
                Assert.That(prompt.IsVisible, Is.False, "Missing readings do not mean the setting is off.");
                enable.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                Assert.That(requested, Is.EqualTo(1));
            }
            finally { window.Close(); UiText.Apply("en"); }
        }
    }

    private sealed class SystemReader : IMacSystemReader
    {
        private uint _tick;
        public SystemObservation Read(string volumePath, string? networkId = null)
        {
            _tick++;
            return new(DateTimeOffset.UnixEpoch.AddSeconds(_tick), (long)_tick * Stopwatch.Frequency,
                new(_tick * 10, _tick * 10, _tick * 80, 0), 4, 100, volumePath, 50, 100);
        }
        public void Dispose() { }
    }
    private sealed class ProcessReader : IMacProcessReader
    {
        public MacProcessBatch Read() => new([new(Owner().Identity, null, "Browser", Owner().ImagePath, 1, 0, 100, 1, Stopwatch.GetTimestamp())], 0);
        public void Dispose() { }
    }
    private sealed class Traffic : IMacTrafficReader
    {
        public bool Disposed;
        public bool GapMarked;
        public MacTrafficSnapshot Read(MacProcessBatch batch) => new(Stopwatch.GetTimestamp(), Stopwatch.Frequency,
            ProcessNetworkQuality.Incomplete, ProcessNetworkIncompleteReason.None,
            [new(new(Owner().Identity, "Browser", Owner().ImagePath, null, Image), 100, 200, 10, 20)]);
        public void Dispose() => Disposed = true;
        public void MarkGap() => GapMarked = true;
    }
}

using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.NUnit;
using Avalonia.Interactivity;
using Avalonia.Input;
using Avalonia.VisualTree;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using MacMon;
using NUnit.Framework;
using MonCore.Monitoring;

namespace MonCore.MacOS.Tests;

public sealed class ConnectionsTests
{
    private static ProcessUsage Owner(int pid, string path) => new(pid, pid * 100, "app" + pid, 0)
    { LifetimeDomain = ProcessLifetimeIdentity.UnixMicroseconds, ImagePath = path, StartedAtUtc = DateTimeOffset.UnixEpoch };
    internal static ConnectionCapture Fixture()
    {
        ProcessUsage[] owners = [Owner(101, "/Applications/A.app/Contents/MacOS/A"), Owner(102, "/Applications/A.app/Contents/MacOS/A"),
            Owner(103, "/applications/a.app/Contents/MacOS/a"), Owner(104, ""), Owner(105, "")];
        var endpoints = owners.Select((owner, index) => new NetworkConnection(owner.ProcessId, owner.CreationTicks,
            index % 2 == 0 ? TransportProtocol.Tcp : TransportProtocol.Udp, new(IPAddress.Loopback, 41000 + index),
            index % 2 == 0 ? new(IPAddress.Parse("192.0.2." + (index + 5)), 443) : null,
            index % 2 == 0 ? TcpState.Established : null) { LifetimeDomain = owner.LifetimeDomain }).ToArray();
        var sample = new MonitorSample(DateTimeOffset.UnixEpoch, null, owners, 0, true, Stopwatch.GetTimestamp());
        return new(sample, new(endpoints, new(true), new(true)) { LifetimeDomain = ProcessLifetimeIdentity.UnixMicroseconds,
            ObservedMonotonicTimestamp = Stopwatch.GetTimestamp(), Incomplete = true, UnavailableProcesses = 4 }, owners, null);
    }
    [Test]
    public void GroupingUsesExactPathsAndUnknownPathsRemainSeparateEvenOnCpuBaselines()
    {
        var rows = ConnectionsPresentation.All(Fixture(), []);
        Assert.That(rows, Has.Length.EqualTo(4));
        Assert.That(rows.Single(row => row.Path == "/Applications/A.app/Contents/MacOS/A").Members, Has.Count.EqualTo(2));
        Assert.That(rows.Count(row => row.Path.Length == 0), Is.EqualTo(2));
        Assert.That(rows.Single(row => row.Path.StartsWith("/applications")).Members, Has.Count.EqualTo(1));
        Assert.That(rows.Where(row => row.Path.Length == 0).All(row => !row.CanPin), Is.True);
        Assert.That(ConnectionsPresentation.All(null, []), Is.Empty);
    }
    [Test]
    public void EndpointGroupingKeepsFirstOwnerAndEndpointOrderWithoutJoiningReusedPids()
    {
        var capture = Fixture();
        var first = capture.Owners[0];
        var second = capture.Owners[1];
        var firstEndpoint = capture.Connections!.Connections[0];
        var secondEndpoint = capture.Connections.Connections[1];
        var reused = new NetworkConnection(first.ProcessId, first.CreationTicks + 1,
            TransportProtocol.Tcp, new(IPAddress.Loopback, 49999)) { LifetimeDomain = first.LifetimeDomain };
        var endpoints = new[] { secondEndpoint, firstEndpoint, firstEndpoint, reused };
        capture = capture with
        {
            Owners = [first, first with { ImagePath = "/wrong", Name = "duplicate" }, second],
            Connections = capture.Connections with { Connections = endpoints }
        };
        var row = ConnectionsPresentation.All(capture, [first.ImagePath]).Single();
        Assert.That(row.Owner, Is.SameAs(second), "The first endpoint determines the representative owner");
        Assert.That(row.Members, Is.EqualTo(new[] { second, first }));
        Assert.That(row.Endpoints, Is.EqualTo(new[] { secondEndpoint, firstEndpoint, firstEndpoint }));
        Assert.That(row.TcpCount, Is.EqualTo(2), "Repeated socket observations must be preserved");
        Assert.That(row.UdpCount, Is.EqualTo(1));
        Assert.That(row.Pinned, Is.True);
        Assert.That(row.Incomplete, Is.True);
    }

    [Test]
    public void PresentationCopiesDoNotShareLiveBindingSubscriptions()
    {
        var original = ConnectionsPresentation.All(Fixture(), [])[0];
        var notifications = 0;
        original.PropertyChanged += (_, _) => notifications++;
        var copy = original with { ReceiveRateValue = 123, TrafficIncomplete = true };
        copy.Refresh(copy with { ReceivedBytes = 456 });
        Assert.That(notifications, Is.Zero);
        original.Refresh(copy);
        Assert.That(notifications, Is.EqualTo(1));
        Assert.That(original.ReceiveRateValue, Is.EqualTo(123));
        Assert.That(original.ReceivedBytes, Is.EqualTo(456));
        Assert.That(original.TrafficIncomplete, Is.True);
    }

    [AvaloniaTest]
    public void LiveRefreshRetainsRowControlsSelectionAndUpdatesBoundReadings()
    {
        var view = new ConnectionsView();
        view.Restore(new MacPreferences { ConnectionLimit = 0, ConnectionSort = 0 });
        var window = new Window { Content = view, Width = 1000, Height = 700 };
        try
        {
            window.Show();
            var capture = Fixture();
            view.Update(capture, capture.Sample, false);
            Dispatcher.UIThread.RunJobs();
            var list = view.FindControl<ListBox>("ConnectionList")!;
            var source = list.ItemsSource;
            var row = ((IEnumerable<ConnectionRow>)source!).Single(item => item.Owner.ProcessId == 101);
            list.SelectedItem = row;
            var index = list.Items.IndexOf(row);
            var container = list.ContainerFromIndex(index)!;
            var border = container.GetVisualDescendants().OfType<Border>().Single(item => item.Classes.Contains("dataRow"));
            var owners = capture.Owners.Select(owner => owner.ProcessId == 101 ? owner with { AppName = "Updated app" } : owner).ToArray();
            var next = capture with { Owners = owners };
            view.Update(next, next.Sample, false);
            Dispatcher.UIThread.RunJobs();
            Assert.That(list.ItemsSource, Is.SameAs(source));
            Assert.That(list.SelectedItem, Is.SameAs(row));
            Assert.That(row.Name, Is.EqualTo("Updated app"));
            Assert.That(list.ContainerFromIndex(index), Is.SameAs(container));
            Assert.That(border.GetVisualDescendants().OfType<TextBlock>().Any(item => item.Text == "Updated app"), Is.True);
            view.Update(capture with { Connections = null }, capture.Sample, false);
            Assert.That(list.Items, Is.Empty);
            view.Update(capture, capture.Sample, false);
            Assert.That(list.SelectedItem, Is.Not.Null, "The selected executable returns after an unavailable observation");
        }
        finally { window.Close(); }
    }

    [Test]
    public void PinsPrecedeTopWithoutDuplicatesAndSearchMatchesEndpointsAndProcesses()
    {
        var capture = Fixture();
        string[] pins = [capture.Owners[2].ImagePath, capture.Owners[0].ImagePath];
        var all = ConnectionsPresentation.All(capture, pins);
        var rows = ConnectionsPresentation.Rows(all, pins, "", false, false, 0, false, 5);
        Assert.That(rows.Take(2).Select(row => row.Path), Is.EqualTo(pins));
        Assert.That(rows.Select(row => row.Key).Distinct().Count(), Is.EqualTo(rows.Length));
        Assert.That(ConnectionsPresentation.Rows(all, pins, "192.0.2.5", false, false, 0, false, 0).Single().Path, Is.EqualTo(pins[1]));
        Assert.That(ConnectionsPresentation.Rows(all, pins, "104", false, false, 0, false, 0).Single().Owner.ProcessId, Is.EqualTo(104));
        Assert.That(ConnectionsPresentation.Rows(all, pins, "", true, true, 0, false, 0), Has.Length.EqualTo(2));
        Assert.That(ConnectionsPresentation.Rows(all, pins, "no match", false, true, 0, false, 0), Is.Empty);
    }
    [Test]
    public void NavigationRejectsPidReuseAndChangedExecutablesAndDetailsExplainCoverage()
    {
        var capture = Fixture(); var row = ConnectionsPresentation.All(capture, [])[0];
        var reused = row.Owner with { CreationTicks = row.Owner.CreationTicks + 1 };
        Assert.That(ConnectionsPresentation.NavigationTarget(row, capture.Sample with { Processes = [reused] }), Is.Null);
        Assert.That(ConnectionsPresentation.NavigationTarget(row, capture.Sample with { Processes = [row.Owner with { ImagePath = "/other" }] }), Is.Null);
        Assert.That(ConnectionsPresentation.NavigationTarget(row, capture.Sample), Is.Not.Null);
        var text = ConnectionsPresentation.Details(row, capture, true);
        Assert.That(text, Does.Contain("192.0.2.5:443").And.Contain("Captured").And.Contain("Unavailable processes: 4"));
        Assert.That(text, Does.Contain("Per-app traffic is off or was not observed for this capture."));
    }
    [Test]
    public void BoundedThinHistoryExpiresEndpointsWithoutHoldingFullProcessFrames()
    {
        var session = new MonitorSession(() => throw new NotSupportedException(), () => new SamplingOptions(), action => action(), retainConnectionProcessSamples: false);
        session.History.Resize(1800);
        var owners = Enumerable.Range(1, 80).Select(pid => Owner(pid, "/app" + pid)).ToArray();
        var endpoints = owners.SelectMany(owner => Enumerable.Range(0, 20).Select(index => new NetworkConnection(owner.ProcessId,
            owner.CreationTicks, TransportProtocol.Udp, new(IPAddress.Loopback, 1000 + index)) { LifetimeDomain = owner.LifetimeDomain })).ToArray();
        MonitorSample? first = null;
        for (var i = 1; i <= 200; i++)
        {
            var sample = new MonitorSample(DateTimeOffset.UnixEpoch.AddSeconds(i), 0, owners, 0, MonotonicTimestamp: i * Stopwatch.Frequency);
            first ??= sample;
            session.Record(sample, sample, connections: new(endpoints, new(true), new(true)) { LifetimeDomain = ProcessLifetimeIdentity.UnixMicroseconds });
        }
        Assert.That(session.Connections.WasMemoryLimited, Is.True);
        Assert.That(session.Connections.Find(first!), Is.Null);
        Assert.That(session.Connections.Captures.Sum(capture => capture.Owners.Count + capture.Connections!.Connections.Count), Is.LessThanOrEqualTo(100000));
        Assert.That(session.Connections.Captures.All(capture => capture.Sample.Processes.Count == 0), Is.True);
        Assert.That(session.History.Samples, Has.Count.EqualTo(200));
    }
    [Test]
    public void ConnectionPreferencesRoundTripAndRejectInvalidPinsWithoutChangingOldTabs()
    {
        var preferences = new MacPreferences { DataTab = 3, ConnectionLimit = 20, ConnectionSort = 1, ConnectionAscending = true,
            ConnectionPins = ["/App", "/app", "/App", "relative", "\0invalid", null!], ConnectionAppsOnly = true, ConnectionPinnedOnly = true };
        var actual = JsonSerializer.Deserialize<MacPreferences>(JsonSerializer.Serialize(preferences))!.Normalized(null);
        Assert.That(actual.ConnectionPins, Is.EqualTo(new[] { "/App", "/app" }));
        Assert.That(actual.DataTab, Is.EqualTo(3)); Assert.That(actual.ConnectionSort, Is.EqualTo(1));
        Assert.That(actual.ConnectionLimit, Is.EqualTo(20)); Assert.That(actual.ConnectionAscending, Is.True);
    }
    [AvaloniaTest]
    public void SelectionSurvivesFilteringAndNavigationUsesTheDisplayedSample()
    {
        var view = new ConnectionsView(); view.Restore(new MacPreferences { ConnectionLimit = 0 });
        var window = new Window { Content = view, Width = 900, Height = 600 };
        MenuItem ProcessMenu()
        {
            Dispatcher.UIThread.RunJobs();
            var border = view.FindControl<ListBox>("ConnectionList")!.GetVisualDescendants().OfType<Border>()
                .First(b => b.Classes.Contains("dataRow"));
            border.RaiseEvent(new ContextRequestedEventArgs());
            var menu = border.ContextMenu!;
            var item = menu.Items.OfType<MenuItem>().Single(i => Equals(i.Header, UiText.Get("Show in Processes")));
            menu.Close(); return item;
        }
        try
        {
            window.Show();
            var capture = Fixture(); view.Update(capture, capture.Sample, false);
            var list = view.FindControl<ListBox>("ConnectionList")!;
            list.SelectedItem = ((IEnumerable<ConnectionRow>)list.ItemsSource!).First();
            Assert.That(view.FindControl<Button>("ConnectionShowProcesses"), Is.Null);
            var liveMenu = ProcessMenu();
            Assert.That(liveMenu.IsEnabled, Is.True);
            ProcessUsage? requested = null; view.ProcessRequested += process => requested = process;
            liveMenu.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Assert.That(requested, Is.Not.Null);
            view.FindControl<TextBox>("ConnectionSearch")!.Text = "unmatched";
            Dispatcher.UIThread.RunJobs();
            Assert.That(view.FindControl<Button>("ConnectionProperties")!.IsEnabled, Is.True);
            Assert.That(view.FindControl<Button>("CopyConnection")!.IsEnabled, Is.True);
            Assert.That(list.SelectedItem, Is.Null);
            view.FindControl<TextBox>("ConnectionSearch")!.Text = "";
            view.Update(capture, capture.Sample, true);
            Assert.That(ProcessMenu().IsEnabled, Is.True);
            requested = null;
            ProcessMenu().RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Assert.That(requested, Is.Not.Null, "Captured navigation resolves the retained lifetime");
            view.Update(capture, capture.Sample with { Processes = [] }, true);
            Assert.That(ProcessMenu().IsEnabled, Is.False, "An endpoint owner alone cannot substitute a retained process");
            view.Update(capture with { Connections = capture.Connections! with { ObservedMonotonicTimestamp = Stopwatch.GetTimestamp() - 10 * Stopwatch.Frequency } }, capture.Sample, false);
            Assert.That(ProcessMenu().IsEnabled, Is.False);
            Assert.That(view.FindControl<TextBlock>("ConnectionStatus")!.Text, Does.Contain("stale"));
            view.Update(null, capture.Sample, true);
            Assert.That(view.FindControl<Button>("ConnectionProperties")!.IsEnabled, Is.False);
        }
        finally { window.Close(); }
    }
    [AvaloniaTest]
    public void ConnectionExportAndActionBarJoinTheExistingShell()
    {
        var dialog = new ExportDialog(ExportDialog.InitialKind(false, 2));
        Assert.That(dialog.Selection.Kind, Is.EqualTo(CsvExportKind.Connections));
        Assert.That(dialog.FindControl<StackPanel>("TimeChoices")!.IsVisible, Is.True);
        var main = new MainWindow();
        main.FindControl<ConnectionsView>("ConnectionsPanel")!.ActionToggle.IsChecked = false;
        Assert.That(main.FindControl<Avalonia.Controls.Primitives.ToggleButton>("ShowProcessActions")!.IsChecked, Is.False);
        Assert.That(main.FindControl<Avalonia.Controls.Primitives.ToggleButton>("ShowUsageActions")!.IsChecked, Is.False);
    }
    [AvaloniaTest]
    public void ConnectionsRenderNarrowAndTranslatedWithPartialAndUnavailableStates()
    {
        var output = Environment.GetEnvironmentVariable("MACMON_RENDER_OUTPUT");
        if (output is not null) Directory.CreateDirectory(output);
        foreach (var language in LocalizationTests.SupportedLanguages)
        foreach (var theme in new[] { "Dark", "Light" })
        {
            UiText.Apply(language); ((App)Application.Current!).ApplyAppearance(theme, "Classic");
            var view = new ConnectionsView(); view.Restore(new MacPreferences { ConnectionPins = [Fixture().Owners[0].ImagePath] });
            var window = new Window { Width = 760, Height = 400, Content = view };
            try
            {
                window.Show(); view.Update(Fixture(), Fixture().Sample, false); Dispatcher.UIThread.RunJobs();
                var list = view.FindControl<ListBox>("ConnectionList")!; list.SelectedItem = ((IEnumerable<ConnectionRow>)list.ItemsSource!).First();
                using var frame = window.CaptureRenderedFrame(); Assert.That(frame, Is.Not.Null);
                if (output is not null) frame!.Save(Path.Combine(output, $"connections-{language}-{theme}.png"), PngBitmapEncoderOptions.Default);
                view.Update(null, null, true); Dispatcher.UIThread.RunJobs();
                using var empty = window.CaptureRenderedFrame();
                if (output is not null) empty!.Save(Path.Combine(output, $"connections-unavailable-{language}-{theme}.png"), PngBitmapEncoderOptions.Default);
            }
            finally { window.Close(); }
        }
        UiText.Apply("en"); ((App)Application.Current!).ApplyAppearance("Dark", "Classic");
    }

    [AvaloniaTest]
    public void ConnectionsJoinTheFullDashboardAndPropertiesShowEveryEndpoint()
    {
        var output = Environment.GetEnvironmentVariable("MACMON_RENDER_OUTPUT");
        if (output is not null) Directory.CreateDirectory(output);
        foreach (var language in LocalizationTests.SupportedLanguages)
        {
            var main = new MainWindow();
            UiText.Apply(language); ((App)Application.Current!).ApplyAppearance(language == "en" ? "Dark" : "Light", "Classic");
            main.FindControl<Grid>("MainLayout")!.IsVisible = true;
            main.FindControl<CompactView>("CompactPanel")!.IsVisible = false;
            main.FindControl<TabControl>("DataTabs")!.SelectedIndex = 2;
            var chart = main.FindControl<CpuChart>("Chart")!;
            chart.Update(ResourceChartTests.Samples());
            var shell = main.Content; main.Content = null;
            var window = new Window { Width = 1000, Height = 900, Content = shell };
            try
            {
                window.Show(); Dispatcher.UIThread.RunJobs();
                var capture = Fixture();
                var view = main.FindControl<ConnectionsView>("ConnectionsPanel")!;
                view.Restore(new MacPreferences { ConnectionPins = [capture.Owners[0].ImagePath] });
                view.Update(capture, capture.Sample, false);
                var list = view.FindControl<ListBox>("ConnectionList")!;
                list.SelectedItem = ((IEnumerable<ConnectionRow>)list.ItemsSource!).First();
                Dispatcher.UIThread.RunJobs();
                Assert.That(main.FindControl<TextBlock>("ConnectionSummary")!.IsVisible, Is.True);
                using var frame = window.CaptureRenderedFrame(); Assert.That(frame, Is.Not.Null);
                if (output is not null) frame!.Save(Path.Combine(output, $"dashboard-connections-{language}.png"), PngBitmapEncoderOptions.Default);
                var selected = (ConnectionRow)list.SelectedItem!;
                var properties = new ProcessDialog("Connection properties", ConnectionsPresentation.Details(selected, capture, false));
                try
                {
                    properties.Show(); Dispatcher.UIThread.RunJobs();
                    using var details = properties.CaptureRenderedFrame(); Assert.That(details, Is.Not.Null);
                    if (output is not null) details!.Save(Path.Combine(output, $"connection-properties-{language}.png"), PngBitmapEncoderOptions.Default);
                }
                finally { properties.Close(); }
            }
            finally { window.Close(); }
        }
        UiText.Apply("en"); ((App)Application.Current!).ApplyAppearance("Dark", "Classic");
    }
}

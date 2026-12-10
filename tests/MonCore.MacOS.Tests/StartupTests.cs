using System.Text.Json;
using Avalonia.Controls;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Headless.NUnit;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using MacMon;
using NUnit.Framework;

namespace MonCore.MacOS.Tests;

public sealed class StartupTests
{
    private static StartupItem Item(string name, string kind = "Launch agent", string path = "/Library/LaunchAgents/test.plist", string label = "test") =>
        new(name, label, kind, "Current user", "Configured", "On demand / conditions", path, "/Applications/Test.app/Contents/MacOS/Test");

    [Test]
    public void InventoryPreservesDistinctSourcesAndDoesNotInferEnabledOrRunning()
    {
        var items = new[] { Item("Test"), Item("Test", path: "/Users/test/Library/LaunchAgents/test.plist"),
            Item("Apple", path: "/System/Library/LaunchAgents/apple.plist", label: "com.apple.test"),
            Item("Login", "Login item", "/Applications/Login.app") };
        var snapshot = StartupInventory.Parse(JsonSerializer.Serialize(new { Items = items, Warnings = new[] { "/unreadable" } }));
        Assert.That(snapshot.Items, Has.Length.EqualTo(4));
        Assert.That(snapshot.Warnings, Has.Length.EqualTo(1));
        Assert.That(StartupInventory.Filter(snapshot, "", 0, false, 0, true, 0), Has.Length.EqualTo(3));
        Assert.That(StartupInventory.Filter(snapshot, "", 0, true, 0, true, 0), Has.Length.EqualTo(4));
        Assert.That(StartupInventory.Filter(snapshot, "", 1, false, 0, true, 0).Single().Name, Is.EqualTo("Login"));
        Assert.That(StartupInventory.Filter(snapshot, "/Users/test", 0, false, 0, true, 0).Single().State, Is.EqualTo("Configured"));
        Assert.That(StartupInventory.Filter(snapshot, "Test.app", 2, false, 0, true, 1), Has.Length.EqualTo(1));
        Assert.That(StartupInventory.Filter(snapshot, "", 3, true, 0, true, 0), Is.Empty);
    }
    [Test]
    public void MalformedInventoryCannotAppearAsAnEmptySuccessfulRead()
    {
        Assert.Throws<InvalidDataException>(() => StartupInventory.Parse("{}"));
        Assert.Throws<InvalidDataException>(() => StartupInventory.Parse("{\"Items\":[null],\"Warnings\":[]}"));
        Assert.Throws<InvalidDataException>(() => StartupInventory.Parse("{\"Items\":[{}],\"Warnings\":[]}"));
        Assert.That(new MacPreferences { DataTab = 4 }.Normalized(null).DataTab, Is.EqualTo(4));
    }
    [AvaloniaTest]
    public async Task FailedRefreshClearsStaleRowsAndShowsCoverage()
    {
        var fail = false;
        var view = new StartupView(() => Task.FromResult(fail ? new StartupSnapshot([], [], DateTimeOffset.Now, "Startup inventory unavailable.") :
            new StartupSnapshot([Item("Test")], [], DateTimeOffset.Now)));
        await view.Refresh();
        Assert.That(view.FindControl<ListBox>("StartupList")!.Items, Has.Count.EqualTo(1));
        Assert.That(view.FindControl<TextBlock>("StartupCoverage")!.Text, Does.Contain("Configured does not mean enabled or running"));
        fail = true; await view.Refresh();
        Assert.That(view.FindControl<ListBox>("StartupList")!.Items, Is.Empty);
        Assert.That(view.FindControl<TextBlock>("StartupEmpty")!.Text, Is.EqualTo("Startup inventory unavailable."));
        await view.Stop();
    }
    [AvaloniaTest]
    public void StartupUsesSharedSearchAndLimitsWithoutMovingExistingTabs()
    {
        var main = new MainWindow();
        var tabs = main.FindControl<TabControl>("DataTabs")!;
        Assert.That(tabs.Items, Has.Count.EqualTo(5));
        tabs.SelectedIndex = 4;
        var view = main.FindControl<StartupView>("StartupPanel")!;
        main.FindControl<TextBox>("ProcessSearchBox")!.Text = "example";
        Assert.That(view.FindControl<TextBox>("StartupSearch")!.Text, Is.EqualTo("example"));
        Assert.That(main.FindControl<ContentControl>("ActivitySearchHost")!.Content, Is.SameAs(view.FindControl<TextBox>("StartupSearch")));
        Assert.That(main.FindControl<ContentControl>("ActivityLimitHost")!.Content, Is.SameAs(view.FindControl<ComboBox>("StartupLimit")));
        Dispatcher.UIThread.RunJobs();
    }
    [AvaloniaTest]
    public async Task StartupLayoutKeepsControlsAndRowsVisibleAtDashboardWidths()
    {
        var app = (App)Application.Current!;
        var output = Environment.GetEnvironmentVariable("MACMON_RENDER_OUTPUT");
        foreach (var theme in new[] { "Dark", "Light" })
        foreach (var width in new[] { 800, 1200 })
        {
            app.ApplyAppearance(theme, "Classic", "Bowl");
            var view = new StartupView(() => Task.FromResult(new StartupSnapshot([
                Item("Example App"), Item("Login App", "Login item", "/Applications/Login App.app"),
                Item("Scheduled helper", "Launch daemon", "/Library/LaunchDaemons/test.plist") with { Trigger = "Scheduled" }
            ], [], DateTimeOffset.Now)));
            var window = new Window { Width = width, Height = 450, Content = view };
            try
            {
                window.Show(); await view.Refresh(); Dispatcher.UIThread.RunJobs();
                var list = view.FindControl<ListBox>("StartupList")!;
                Assert.That(list.Bounds.Height, Is.GreaterThan(100));
                foreach (var name in new[] { "StartupFilter", "RefreshStartup", "LoginSettings", "StartupProperties", "RevealStartup" })
                {
                    var control = view.FindControl<Control>(name)!;
                    var point = control.TranslatePoint(default, window)!.Value;
                    Assert.That(point.X, Is.GreaterThanOrEqualTo(0), name);
                    Assert.That(point.X + control.Bounds.Width, Is.LessThanOrEqualTo(width + 1), name);
                }
                if (output is not null)
                {
                    Directory.CreateDirectory(output);
                    using var frame = window.CaptureRenderedFrame();
                    frame!.Save(Path.Combine(output, $"startup-{theme}-{width}.png"), PngBitmapEncoderOptions.Default);
                }
            }
            finally { await view.Stop(); window.Close(); }
        }
        app.ApplyAppearance("Dark", "Classic", "Bowl");
    }

}

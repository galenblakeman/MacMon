using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.NUnit;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using MacMon;
using NUnit.Framework;

namespace MonCore.MacOS.Tests;

public sealed class SupportingExperienceTests
{
    [Test]
    public void BundleMetadataKeepsVersionAndBuildDistinctAndRejectsInvalidFields()
    {
        var now = DateTimeOffset.UtcNow;
        Assert.That(ApplicationMetadataReader.Parse("{\"CFBundleShortVersionString\":\"2.3\",\"CFBundleVersion\":42}", now),
            Is.EqualTo(new ApplicationMetadata("2.3", "42", now)));
        Assert.That(ApplicationMetadataReader.Parse("[]", now), Is.EqualTo(ApplicationMetadata.Unavailable));
        Assert.That(ApplicationMetadataReader.Parse("{\"CFBundleVersion\":\"bad\\nvalue\"}", now), Is.EqualTo(ApplicationMetadata.Unavailable));
        Assert.That(ApplicationMetadataReader.Parse("{\"CFBundleVersion\":\"" + new string('x', 257) + "\"}", now), Is.EqualTo(ApplicationMetadata.Unavailable));
    }

    [Test]
    public async Task MetadataReadsXmlAndBinaryPlistsWithoutLaunchingTheApplication()
    {
        if (!OperatingSystem.IsMacOS()) Assert.Ignore("Native plutil check requires macOS.");
        var root = Path.Combine(Path.GetTempPath(), "macmon-metadata-" + Guid.NewGuid().ToString("N"));
        try
        {
            foreach (var binary in new[] { false, true })
            {
                var bundle = Path.Combine(root, (binary ? "Binary" : "Xml") + ".app");
                var contents = Path.Combine(bundle, "Contents"); Directory.CreateDirectory(Path.Combine(contents, "MacOS"));
                var file = Path.Combine(contents, "Info.plist");
                await File.WriteAllTextAsync(file, "<?xml version=\"1.0\"?><!DOCTYPE plist PUBLIC \"-//Apple//DTD PLIST 1.0//EN\" \"http://www.apple.com/DTDs/PropertyList-1.0.dtd\"><plist version=\"1.0\"><dict><key>CFBundleShortVersionString</key><string>3.2.1</string><key>CFBundleVersion</key><string>81</string></dict></plist>");
                if (binary)
                {
                    using var process = Process.Start(new ProcessStartInfo("/usr/bin/plutil") { ArgumentList = { "-convert", "binary1", "--", file }, UseShellExecute = false })!;
                    await process.WaitForExitAsync(); Assert.That(process.ExitCode, Is.Zero);
                }
                var metadata = await ApplicationMetadataReader.Read(Path.Combine(contents, "MacOS", "NeverLaunch"));
                Assert.That(metadata.Version, Is.EqualTo("3.2.1")); Assert.That(metadata.Build, Is.EqualTo("81")); Assert.That(metadata.ReadAt, Is.Not.Null);
            }
            Assert.That(await ApplicationMetadataReader.Read("/usr/bin/worker"), Is.EqualTo(ApplicationMetadata.Unavailable));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Test]
    public void GuideCoversEveryDestinationWithDistinctTopics()
    {
        Assert.That(FeatureGuide.Topics.Select(topic => topic.Destination), Is.EquivalentTo(Enum.GetValues<GuideDestination>()));
        Assert.That(FeatureGuide.Topics.All(topic => topic.DescriptionKey.Length > 50 && topic.TitleKey.Length > 0), Is.True);
    }

    [AvaloniaTest]
    public async Task RestoringChartRangePreservesCollapsedPanelsAcrossRestart()
    {
        var directory = Path.Combine(Path.GetTempPath(), "macmon-panel-restore-" + Guid.NewGuid().ToString("N"));
        var previous = MacPaths.DiagnosticAppSupport; MainWindow? window = null;
        try
        {
            Directory.CreateDirectory(directory); MacPaths.DiagnosticAppSupport = directory;
            var settings = new MacPreferences { ChartPanelCollapsed = true, ActivityPanelCollapsed = true,
                HistoryRange = 1, RetentionSeconds = 600, DataTab = 3 };
            MacPreferenceStore.Save(Path.Combine(directory, "settings.json"), settings);
            window = new MainWindow(); window.Show(); Dispatcher.UIThread.RunJobs();
            Assert.That(window.FindControl<Grid>("ChartBody")!.IsVisible, Is.False);
            Assert.That(window.FindControl<CpuChart>("Chart")!.RangeSeconds, Is.EqualTo(600));
            Assert.That(window.FindControl<ConnectionsView>("ConnectionsPanel")!.IsVisible, Is.False);
            var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            window.Closed += (_, _) => closed.TrySetResult(); window.Close();
            await closed.Task.WaitAsync(TimeSpan.FromSeconds(10)); window = null;
            var restored = MacPreferenceStore.Load(Path.Combine(directory, "settings.json"), null).Preferences;
            Assert.That(restored.ChartPanelCollapsed, Is.True); Assert.That(restored.ActivityPanelCollapsed, Is.True);
        }
        finally
        {
            window?.Close(); MacPaths.DiagnosticAppSupport = previous;
            if (Directory.Exists(directory)) Directory.Delete(directory, true);
        }
    }

    [AvaloniaTest]
    public void SeparateGuideAndAboutDialogsRenderAndGuideNavigationRemainsFunctional()
    {
        foreach (var language in LocalizationTests.SupportedLanguages)
        {
            UiText.Apply(language);
            var window = new GuideWindow { Width = 480, Height = 540 };
            try
            {
                window.Show(); Dispatcher.UIThread.RunJobs();
                Assert.That(window.GetVisualDescendants().OfType<TabControl>(), Is.Empty);
                Assert.That(window.FindControl<Button>("RefreshInfo"), Is.Null);
                var button = window.GetVisualDescendants().OfType<Button>().First(control => control.DataContext is GuideTopic);
                Assert.That(((GuideTopic)button.DataContext!).Destination, Is.EqualTo(GuideDestination.Processes));
                var output = Environment.GetEnvironmentVariable("MACMON_RENDER_OUTPUT");
                if (output is not null)
                {
                    Directory.CreateDirectory(output); using var frame = window.CaptureRenderedFrame();
                    frame!.Save(Path.Combine(output, "guide-" + language + ".png"), PngBitmapEncoderOptions.Default);
                }
                var about = new AboutWindow { Width = 480, Height = 540 };
                try
                {
                    about.Show(); Dispatcher.UIThread.RunJobs();
                    Assert.That(about.Title, Is.EqualTo(UiText.Get("About MacMon")));
                    Assert.That(about.FindControl<TextBlock>("AboutRuntime")!.Text, Does.Contain(".NET"));
                    Assert.That(about.FindControl<ItemsControl>("InfoSections"), Is.Null);
                    Assert.That(about.FindControl<ItemsControl>("GuideTopics"), Is.Null);
                    if (output is not null)
                    {
                        using var frame = about.CaptureRenderedFrame();
                        frame!.Save(Path.Combine(output, "about-" + language + ".png"), PngBitmapEncoderOptions.Default);
                    }
                }
                finally { about.Close(); }
                button = window.GetVisualDescendants().OfType<Button>().First(control => control.DataContext is GuideTopic);
                button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.That(window.Destination, Is.EqualTo(GuideDestination.Processes)); Assert.That(window.IsVisible, Is.False);
            }
            finally { window.Close(); UiText.Apply("en"); }
        }
    }
}

using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.NUnit;
using Avalonia.Interactivity;
using Avalonia.Threading;
using MacMon;
using NUnit.Framework;

namespace MonCore.MacOS.Tests;

public sealed class SettingsNavigationTests
{
    [AvaloniaTest]
    public void WinMonPageOrderPreservesDraftsAndAppearancePreviewAcrossNavigation()
    {
        var window = new SettingsWindow();
        try
        {
            window.Show();
            var sections = window.FindControl<ListBox>("Sections")!;
            Assert.That(sections.Items.OfType<ListBoxItem>().Select(AutomationProperties.GetName),
                Is.EqualTo(new[] { "General", "Appearance", "Monitored devices", "History", "Process traffic", "Automatic captures", "Updates" }.Select(UiText.Get)));
            string[] pages = ["GeneralPage", "AppearancePage", "DevicesPage", "HistoryPage", "ProcessTrafficPage", "CapturesPage", "UpdatesPage"];
            var range = window.FindControl<ComboBox>("RangeChoice")!;
            range.SelectedIndex = 1;
            foreach (var section in Enumerable.Range(0, pages.Length).Reverse())
            {
                sections.SelectedIndex = section; Dispatcher.UIThread.RunJobs();
                for (var index = 0; index < pages.Length; index++)
                    Assert.That(window.FindControl<StackPanel>(pages[index])!.IsVisible, Is.EqualTo(index == section));
            }
            Assert.That(range.SelectedIndex, Is.EqualTo(1), "Navigation keeps pending edits");
            sections.SelectedIndex = SettingsSection.Appearance;
            var tabs = window.FindControl<TabControl>("AppearanceTabs")!;
            Assert.That(tabs.Items.OfType<TabItem>().Select(tab => tab.Header?.ToString()),
                Is.EqualTo(new[] { "Theme and charts", "Gauges", "Custom palettes" }.Select(UiText.Get)));
            foreach (var index in new[] { 1, 2, 0, 1, 0 })
            {
                tabs.SelectedIndex = index; Dispatcher.UIThread.RunJobs();
                if (index != 2)
                    Assert.That(window.FindControl<Border>(index == 1 ? "GaugePreviewHost" : "ChartPreviewHost")!.Child,
                        Is.SameAs(window.FindControl<ThemeVariantScope>("PreviewScope")));
            }
            tabs.SelectedIndex = 2; Dispatcher.UIThread.RunJobs();
            window.FindControl<ComboBox>("PaletteLibraryChoice")!.SelectedItem = "Ocean";
            Dispatcher.UIThread.RunJobs();
            Assert.That(window.FindControl<ComboBox>("PaletteChoice")!.SelectedItem, Is.EqualTo("Ocean"));
        }
        finally { window.Close(); }
    }

    [AvaloniaTest]
    public void ValidationNavigatesToTheDevicePageFromAnotherSection()
    {
        var window = new SettingsWindow(new MacPreferences(), [], SettingsSection.Updates, true,
            _ => throw new AssertionException("Invalid settings must not be saved"));
        try
        {
            window.Show();
            window.FindControl<CheckBox>("NetworkProbesSetting")!.IsChecked = true;
            window.FindControl<TextBox>("ProbeTargetsSetting")!.Text = "";
            window.FindControl<Button>("SaveSettings")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            Assert.That(window.Section, Is.EqualTo(SettingsSection.Devices));
            Assert.That(window.FindControl<TextBlock>("SettingsStatus")!.Text, Does.Contain("one to three"));
            Assert.That(window.FindControl<TextBox>("ProbeTargetsSetting")!.IsEffectivelyVisible, Is.True);
        }
        finally { window.Close(); }
    }
}

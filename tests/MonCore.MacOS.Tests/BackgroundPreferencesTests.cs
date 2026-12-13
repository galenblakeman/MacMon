using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.Headless.NUnit;
using Avalonia.Interactivity;
using MacMon;
using MacMon.Runtime;
using NUnit.Framework;

namespace MonCore.MacOS.Tests;

public sealed class BackgroundPreferencesTests
{
    private sealed class Service : IBackgroundCollectionService
    {
        public LoginItemStatus Status { get; set; } = LoginItemStatus.NotRegistered;
        public List<bool> Changes = [];
        public Task<string?> SetEnabledAsync(bool enabled) { Changes.Add(enabled); Status = enabled ? LoginItemStatus.Enabled : LoginItemStatus.NotRegistered; return Task.FromResult<string?>(null); }
        public Task<string?> ClearAsync() => Task.FromResult<string?>(null);
        public Task<string?> RemoveAsync() => SetEnabledAsync(false);
        public Task<MacBackgroundHealth?> ReadHealthAsync() => Task.FromResult<MacBackgroundHealth?>(Status == LoginItemStatus.Enabled ?
            new(1, Guid.NewGuid(), "boot", Guid.NewGuid(), DateTimeOffset.UtcNow, DateTimeOffset.UtcNow,
                DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, false, false, ["cpu", "memory", "disk", "network", "gpu"]) : null);
        public void OpenSettings() { }
    }
    [AvaloniaTest] public void PendingCheckboxDoesNotRegisterAndSaveAppliesOnce()
    {
        var service = new Service();
        var window = new SettingsWindow(new(), [], SettingsSection.BackgroundCollection, true, _ => Task.FromResult<string?>(null), background: service);
        window.Show();
        try
        {
            var enabled = window.FindControl<CheckBox>("BackgroundEnabled")!;
            Assert.That(enabled.IsChecked, Is.False);
            enabled.IsChecked = true;
            Assert.That(service.Changes, Is.Empty);
            Assert.That(window.FindControl<TextBlock>("BackgroundNavigationStatus")!.Text, Is.EqualTo(UiText.Get("Off")));
            window.FindControl<Button>("SaveSettings")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.That(service.Changes, Is.EqualTo(new[] { true }));
        }
        finally { window.Close(); }
    }
    [AvaloniaTest] public void ClearingHistoryPreservesAPendingEnableCheckboxEdit()
    {
        var service = new Service { Status = LoginItemStatus.Enabled };
        var window = new SettingsWindow(new(), [], SettingsSection.BackgroundCollection, true, _ => Task.FromResult<string?>(null), background: service)
        { ConfirmPreferenceChange = (_, _) => Task.FromResult(true) };
        window.Show();
        try
        {
            window.FindControl<CheckBox>("BackgroundEnabled")!.IsChecked = false;
            window.FindControl<Button>("BackgroundClear")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.That(window.FindControl<CheckBox>("BackgroundEnabled")!.IsChecked, Is.False);
            Assert.That(service.Changes, Is.Empty);
            Assert.That(window.FindControl<TextBlock>("BackgroundNavigationStatus")!.Text, Is.EqualTo(UiText.Get("On")));
        }
        finally { window.Close(); }
    }
    [AvaloniaTest] public void UnavailableServiceDisablesEnableAndManagementControls()
    {
        var service = new Service { Status = LoginItemStatus.Unavailable };
        var window = new SettingsWindow(new(), [], SettingsSection.BackgroundCollection, true, _ => Task.FromResult<string?>(null), background: service);
        try
        {
            Assert.That(window.FindControl<CheckBox>("BackgroundEnabled")!.IsEnabled, Is.False);
            Assert.That(window.FindControl<Button>("BackgroundClear")!.IsEnabled, Is.False);
            Assert.That(service.Changes, Is.Empty);
        }
        finally { window.Close(); }
    }
    [AvaloniaTest, TestCase("Dark"), TestCase("Light")]
    public void BackgroundPageRendersCollectorStatusAtMinimumWidth(string theme)
    {
        ((App)Application.Current!).ApplyAppearance(theme, "Classic");
        var service = new Service { Status = LoginItemStatus.Enabled };
        var window = new SettingsWindow(new() { Theme = theme }, [], SettingsSection.BackgroundCollection, true,
            _ => Task.FromResult<string?>(null), background: service) { Width = 640, Height = 640 };
        window.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            Assert.That(window.FindControl<TextBlock>("BackgroundStatus")!.Text, Is.EqualTo(UiText.Get("Collecting")));
            Assert.That(window.FindControl<TextBlock>("BackgroundNavigationStatus")!.Text, Is.EqualTo(UiText.Get("On")));
            using var frame = window.CaptureRenderedFrame();
            Assert.That(frame, Is.Not.Null);
            var directory = Environment.GetEnvironmentVariable("MACMON_RENDER_OUTPUT");
            if (directory is not null) { Directory.CreateDirectory(directory); frame!.Save(Path.Combine(directory, $"background-{theme}.png"), PngBitmapEncoderOptions.Default); }
        }
        finally { window.Close(); }
    }

}

using System.Runtime.InteropServices;
using MacMon.Runtime;

namespace MacMon;

public interface IBackgroundCollectionService
{
    LoginItemStatus Status { get; }
    Task<string?> SetEnabledAsync(bool enabled);
    Task<string?> ClearAsync();
    Task<string?> RemoveAsync();
    Task<MacBackgroundHealth?> ReadHealthAsync();
    void OpenSettings();
}

public sealed class BackgroundCollectionService : IBackgroundCollectionService
{
    private readonly MacBackgroundHistory _history = new();
    public LoginItemStatus Status
    {
        get { try { return OperatingSystem.IsMacOS() ? (LoginItemStatus)StatusNative() : LoginItemStatus.Unavailable; }
            catch (Exception error) when (NativeUnavailable(error)) { return LoginItemStatus.Unavailable; } }
    }
    public Task<MacBackgroundHealth?> ReadHealthAsync() => _history.ReadHealthAsync();
    public void OpenSettings() => MacDesktopIntegration.OpenLoginSettings();
    public async Task<string?> SetEnabledAsync(bool enabled)
    {
        try
        {
            var result = SetNative(enabled ? 1 : 0);
            if (result < 0) return "Background collection could not be changed. Check System Settings and try again.";
            if (!enabled) await WaitForExitAsync();
            return null;
        }
        catch (Exception error) when (NativeUnavailable(error) || error is IOException or UnauthorizedAccessException or TimeoutException)
        { return "Background collection could not be changed. Check System Settings and try again."; }
    }
    public async Task<string?> ClearAsync()
    {
        var enabled = Status is LoginItemStatus.Enabled or LoginItemStatus.RequiresApproval;
        var error = await SetEnabledAsync(false);
        if (error is not null) return error;
        try { await Task.Run(_history.Clear); }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        { return "Background history could not be cleared. Collection is stopped; try again."; }
        return enabled ? await SetEnabledAsync(true) : null;
    }
    public Task<string?> RemoveAsync() => SetEnabledAsync(false);
    public async Task<string?> PrepareUpdateAsync()
    {
        try
        {
            var status = PrepareUpdateNative();
            if (status < 0) return "Background collection could not be changed. Check System Settings and try again.";
            if (status == 1) await WaitForExitAsync();
            return null;
        }
        catch (Exception error) when (NativeUnavailable(error) || error is IOException or UnauthorizedAccessException or TimeoutException)
        { return "Background collection could not be changed. Check System Settings and try again."; }
    }
    public static void RestoreAfterUpdate()
    {
        try { if (OperatingSystem.IsMacOS()) _ = RestoreUpdateNative(); }
        catch (Exception error) when (NativeUnavailable(error)) { }
    }
    [DllImport("MacMonIntegration", EntryPoint = "macmon_background_prepare_update")] private static extern int PrepareUpdateNative();
    [DllImport("MacMonIntegration", EntryPoint = "macmon_background_restore_update")] private static extern int RestoreUpdateNative();
    private async Task WaitForExitAsync()
    {
        if (!Directory.Exists(_history.DirectoryPath)) return;
        for (var attempt = 0; attempt < 100; attempt++)
        {
            try
            {
                // Lease acquisition is the completion acknowledgment, not a cached registration value.
                using var writer = _history.AcquireWriter();
                return;
            }
            catch (IOException) { await Task.Delay(100); }
        }
        throw new TimeoutException("Background collector has not stopped.");
    }
    private static bool NativeUnavailable(Exception error) => error is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException;
    [DllImport("MacMonIntegration", EntryPoint = "macmon_background_status")] private static extern int StatusNative();
    [DllImport("MacMonIntegration", EntryPoint = "macmon_background_set_enabled")] private static extern int SetNative(int enabled);
}

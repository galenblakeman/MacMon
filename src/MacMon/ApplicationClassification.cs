using MonCore.MacOS;
using MonCore.Monitoring;

namespace MacMon;

public static class ApplicationClassification
{
    private static readonly SemaphoreSlim Readers = new(2, 2);
    public static Task<MacApplicationSnapshot?> Read(ProcessUsage process) => ReadBounded(() => new MacApplicationInspector().Read(process));
    public static Task<MacProcessInspection?> ReadResources(ProcessUsage process) => ReadBounded(() => new MacProcessInspector().Read(process));
    private static async Task<T?> ReadBounded<T>(Func<T?> read) where T : class
    {
        if (!OperatingSystem.IsMacOS()) return null;
        async Task<T?> Observe()
        {
            if (!await Readers.WaitAsync(TimeSpan.FromSeconds(1))) return null;
            try { return await Task.Run(read); }
            catch (Exception ex) when (ex is IOException or System.Runtime.InteropServices.ExternalException or DllNotFoundException or PlatformNotSupportedException or EntryPointNotFoundException)
            { return null; }
            finally { Readers.Release(); }
        }
        try { return await Observe().WaitAsync(TimeSpan.FromSeconds(3)); }
        catch (TimeoutException) { return null; }
    }
    public static string Description(MacApplicationSnapshot? snapshot) => snapshot is null ? UiText.Get("Unavailable") : UiText.Get(snapshot.Kind switch
    { MacApplicationKind.Regular => "Regular application", MacApplicationKind.Accessory => "Accessory application", MacApplicationKind.Background => "Background application", MacApplicationKind.NotTracked => "Not tracked as a user application", _ => "Unavailable" });
}

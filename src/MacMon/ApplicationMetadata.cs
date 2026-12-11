using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace MacMon;

public sealed record ApplicationMetadata(string? Version, string? Build, DateTimeOffset? ReadAt)
{
    public static ApplicationMetadata Unavailable { get; } = new(null, null, null);
}

/// <summary>On-demand current bundle metadata. No discovery occurs in sampling or row refreshes.</summary>
public static class ApplicationMetadataReader
{
    private static readonly Dictionary<string, (DateTimeOffset At, Task<ApplicationMetadata> Read)> Cache = new(StringComparer.Ordinal);
    private static readonly SemaphoreSlim Reads = new(2, 2);
    public static async Task<ApplicationMetadata> Read(string executable)
    {
        var bundle = TablePresentation.ApplicationBundle(executable);
        if (bundle is null || !OperatingSystem.IsMacOS()) return ApplicationMetadata.Unavailable;
        Task<ApplicationMetadata> read;
        lock (Cache)
        {
            if (Cache.TryGetValue(bundle, out var cached) && DateTimeOffset.UtcNow - cached.At < TimeSpan.FromMinutes(1)) read = cached.Read;
            else
            {
                if (Cache.Count >= 128) Cache.Remove(Cache.MinBy(pair => pair.Value.At).Key);
                read = Task.Run(() => ReadBundle(bundle));
                Cache[bundle] = (DateTimeOffset.UtcNow, read);
            }
        }
        try { return await read.WaitAsync(TimeSpan.FromSeconds(3)); }
        catch (TimeoutException) { return ApplicationMetadata.Unavailable; }
    }
    private static async Task<ApplicationMetadata> ReadBundle(string bundle)
    {
        if (!await Reads.WaitAsync(TimeSpan.FromSeconds(1))) return ApplicationMetadata.Unavailable;
        try
        {
            var file = Path.Combine(bundle, "Contents", "Info.plist");
            if (!File.Exists(file) || new FileInfo(file).Length is <= 0 or > 1_048_576) return ApplicationMetadata.Unavailable;
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
            using var process = new Process { StartInfo = new ProcessStartInfo("/usr/bin/plutil")
            { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true } };
            foreach (var argument in new[] { "-convert", "json", "-o", "-", "--", file }) process.StartInfo.ArgumentList.Add(argument);
            if (!process.Start()) return ApplicationMetadata.Unavailable;
            return await ReadProcess(process, timeout.Token);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or InvalidOperationException)
        { return ApplicationMetadata.Unavailable; }
        finally { Reads.Release(); }
    }
    private static async Task<string> ReadBounded(StreamReader reader, int maximum, CancellationToken token)
    {
        var text = new StringBuilder(); var buffer = new char[4096];
        while (await reader.ReadAsync(buffer, token) is var count && count > 0)
        {
            if (text.Length + count > maximum) throw new IOException("Metadata output exceeds its size limit.");
            text.Append(buffer, 0, count);
        }
        return text.ToString();
    }
    internal static ApplicationMetadata Parse(string json, DateTimeOffset readAt)
    {
        try
        {
            using var document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 32 });
            string? Value(string key)
            {
                if (!document.RootElement.TryGetProperty(key, out var field)) return null;
                var text = field.ValueKind == JsonValueKind.String ? field.GetString() : field.ValueKind == JsonValueKind.Number ? field.GetRawText() : null;
                return !string.IsNullOrWhiteSpace(text) && text.Length <= 256 && !text.Any(char.IsControl) ? text : null;
            }
            var version = Value("CFBundleShortVersionString"); var build = Value("CFBundleVersion");
            return version is null && build is null ? ApplicationMetadata.Unavailable : new(version, build, readAt);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException) { return ApplicationMetadata.Unavailable; }
    }
    private static async Task<ApplicationMetadata> ReadProcess(Process process, CancellationToken token)
    {
        try
        {
            var output = ReadBounded(process.StandardOutput, 262144, token);
            var errors = ReadBounded(process.StandardError, 8192, token);
            await Task.WhenAll(output, errors, process.WaitForExitAsync(token));
            return process.ExitCode == 0 ? Parse(await output, DateTimeOffset.UtcNow) : ApplicationMetadata.Unavailable;
        }
        catch (Exception ex) when (ex is OperationCanceledException or IOException)
        {
            try { if (!process.HasExited) process.Kill(true); } catch (InvalidOperationException) { }
            return ApplicationMetadata.Unavailable;
        }
    }
}

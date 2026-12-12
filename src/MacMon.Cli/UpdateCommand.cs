using System.CommandLine;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using MacMon.Runtime;
using MonCore.Terminal;

namespace MacMon.Cli;

internal sealed record CliUpdateManifest(string Version, string Runtime, string Url, long Length, string Sha256);
internal sealed record CliUpdateResult(string State, string CurrentVersion, string AvailableVersion, string Runtime, bool Verified, string? Archive, string Instructions);

internal static class UpdateCommand
{
    internal static void Add(RootCommand root, TextWriter output, TextWriter error)
    {
        var command = new Command("update", "Check or download a signed CLI update; desktop and MCP are separate products");
        foreach (var verb in new[] { "check", "install" })
        {
            var action = new Command(verb, verb == "check" ? "Check verified stable CLI release metadata" : "Download a verified portable CLI archive for extraction after closing running sessions");
            var folder = new Option<string?>("--download-directory") { Description = "Existing destination for a verified portable archive" };
            var format = TerminalCommandSupport.Format("table or json"); var noColor = new Option<bool>("--no-color");
            action.Add(folder); action.Add(format); action.Add(noColor);
            TerminalCommandSupport.SetAction(action, error, async (parsed, token) =>
            {
                using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(5) }; http.DefaultRequestHeaders.UserAgent.ParseAdd("MacMon.Cli/" + TerminalAppearance.Version);
                var key = typeof(UpdateCommand).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(a => a.Key == "MacMonUpdatePublicKey")?.Value ?? "";
                var runtime = RuntimeInformation.ProcessArchitecture == Architecture.Arm64 ? "osx-arm64" : "osx-x64";
                var updater = new CliUpdater(http, key, VerifyAsync);
                var manifest = await updater.CheckAsync(runtime, token);
                var version = Version.Parse(TerminalAppearance.Version); var available = Version.Parse(manifest.Version);
                string? archive = null;
                if (verb == "install" && available > version)
                    archive = await updater.DownloadAsync(manifest, parsed.GetValue(folder) ?? Path.GetTempPath(), token);
                var data = new CliUpdateResult(available <= version ? "current" : archive is null ? "available" : "downloaded", version.ToString(), manifest.Version, runtime, true, archive,
                    archive is null ? "Only explicit checks run; there are no background CLI update checks." : "Close CLI sessions, extract the verified archive into the CLI installation directory, then relaunch. CLI preferences are stored separately.");
                if (parsed.GetValue(format) == "json") await output.WriteLineAsync(JsonSerializer.Serialize(new { schemaVersion = 1, status = "ok", data }, CliSettingsStore.Json));
                else TerminalAppearance.RenderReport(new(["State", "Installed", "Available", "Archive"], [new("update", [data.State, data.CurrentVersion, data.AvailableVersion, data.Archive ?? "—"], "")], data.Instructions), output, parsed.GetValue(noColor));
                return 0;
            }, ex => "CLI update failed: " + MacText.Safe(ex.Message)); command.Add(action);
        }
        root.Add(command);
    }
    internal static async Task<bool> VerifyAsync(string key, string signature, byte[] manifest, CancellationToken token)
    {
        var helper = Path.Combine(AppContext.BaseDirectory, "MacMonCliUpdateVerifier");
        if (!OperatingSystem.IsMacOS() || !File.Exists(helper)) throw new IOException("The native CLI signature verifier is unavailable.");
        var temporary = Path.Combine(Path.GetTempPath(), "MacMon-cli-update-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            await File.WriteAllBytesAsync(temporary, manifest, token);
            var start = new ProcessStartInfo(helper) { UseShellExecute = false, RedirectStandardError = true, RedirectStandardOutput = true };
            start.ArgumentList.Add(key); start.ArgumentList.Add(signature); start.ArgumentList.Add(temporary);
            using var process = Process.Start(start) ?? throw new IOException("Could not start signature verification.");
            try { await process.WaitForExitAsync(token); }
            catch { if (!process.HasExited) process.Kill(); await process.WaitForExitAsync(CancellationToken.None); throw; }
            return process.ExitCode == 0;
        }
        finally { File.Delete(temporary); }
    }
}

internal sealed class CliUpdater(HttpClient http, string publicKey, Func<string, string, byte[], CancellationToken, Task<bool>> verify)
{
    internal const string Repository = "https://github.com/galenblakeman/MacMon";
    internal async Task<CliUpdateManifest> CheckAsync(string runtime, CancellationToken token)
    {
        if (runtime is not ("osx-arm64" or "osx-x64")) throw new ArgumentException("Unsupported CLI architecture.");
        if (!ValidBase64(publicKey, 32)) throw new IOException("This development build has no trusted CLI update key. Use an official update-enabled CLI build.");
        var url = Repository + "/releases/latest/download/cli-update-" + runtime + ".json";
        var bytes = await ReadAsync(url, 65536, token);
        var signature = System.Text.Encoding.ASCII.GetString(await ReadAsync(url + ".sig", 1024, token)).Trim();
        if (!ValidBase64(signature, 64) || !await verify(publicKey, signature, bytes, token)) throw new IOException("CLI update metadata signature is invalid.");
        var manifest = JsonSerializer.Deserialize<CliUpdateManifest>(bytes, new JsonSerializerOptions(JsonSerializerDefaults.Web)) ?? throw new IOException("CLI update metadata is empty.");
        Validate(manifest, runtime); return manifest;
    }
    internal static void Validate(CliUpdateManifest manifest, string runtime)
    {
        if (runtime is not ("osx-arm64" or "osx-x64") || !System.Text.RegularExpressions.Regex.IsMatch(manifest.Version, @"^\d+\.\d+\.\d+$") || !Version.TryParse(manifest.Version, out _) || manifest.Runtime != runtime ||
            manifest.Length is <= 0 or > 268435456 || !System.Text.RegularExpressions.Regex.IsMatch(manifest.Sha256, @"\A[0-9a-fA-F]{64}\z") ||
            manifest.Url != $"{Repository}/releases/download/v{manifest.Version}/MacMon.Cli-{manifest.Version}-{runtime}.zip")
            throw new IOException("CLI update metadata has an invalid version, architecture, URL or payload bound.");
    }
    internal async Task<string> DownloadAsync(CliUpdateManifest manifest, string directory, CancellationToken token)
    {
        Validate(manifest, manifest.Runtime);
        var folder = Path.GetFullPath(directory); if (!Directory.Exists(folder)) throw new DirectoryNotFoundException("The download directory must exist.");
        var destination = Path.Combine(folder, Path.GetFileName(new Uri(manifest.Url).AbsolutePath));
        var temporary = destination + "." + Guid.NewGuid().ToString("N") + ".partial";
        try
        {
            using var response = await http.GetAsync(manifest.Url, HttpCompletionOption.ResponseHeadersRead, token); response.EnsureSuccessStatusCode();
            if (response.Content.Headers.ContentLength is { } advertised && advertised != manifest.Length) throw new IOException("CLI update length changed.");
            await using var source = await response.Content.ReadAsStreamAsync(token);
            await using (var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                var buffer = new byte[65536]; long count = 0; int read;
                while ((read = await source.ReadAsync(buffer, token)) > 0)
                { count += read; if (count > manifest.Length) throw new IOException("CLI update exceeds its signed length."); await file.WriteAsync(buffer.AsMemory(0, read), token); }
                if (count != manifest.Length) throw new IOException("CLI update is incomplete.");
                await file.FlushAsync(token); file.Flush(true);
            }
            using (var file = File.OpenRead(temporary))
                if (!Convert.ToHexString(SHA256.HashData(file)).Equals(manifest.Sha256, StringComparison.OrdinalIgnoreCase)) throw new IOException("CLI update checksum is invalid.");
            token.ThrowIfCancellationRequested(); File.Move(temporary, destination, true); return destination;
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }
    private async Task<byte[]> ReadAsync(string url, int maximum, CancellationToken token)
    {
        using var response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, token); response.EnsureSuccessStatusCode();
        if (response.Content.Headers.ContentLength > maximum) throw new IOException("CLI update metadata exceeds its size bound.");
        await using var source = await response.Content.ReadAsStreamAsync(token); using var bytes = new MemoryStream(); var buffer = new byte[8192]; int read;
        while ((read = await source.ReadAsync(buffer, token)) > 0) { if (bytes.Length + read > maximum) throw new IOException("CLI update metadata exceeds its size bound."); bytes.Write(buffer, 0, read); }
        return bytes.ToArray();
    }
    private static bool ValidBase64(string value, int length) { try { return Convert.FromBase64String(value).Length == length; } catch (FormatException) { return false; } }
}

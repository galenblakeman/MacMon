using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MacMon.Cli;

internal sealed record CliSettingsSnapshot(CliPreferences Preferences, string? Revision, string Status, bool Writable);

/// <summary>CLI-only, bounded, atomic preferences. Invalid/future files and concurrent changes are preserved.</summary>
internal sealed class CliSettingsStore
{
    internal const int MaximumBytes = 1024 * 1024;
    internal static JsonSerializerOptions Json { get; } = new(JsonSerializerDefaults.Web)
        { WriteIndented = true, MaxDepth = 16, UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow };
    internal string FilePath { get; }
    internal CliSettingsStore(string? path = null)
    {
        path ??= Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Library", "Application Support", "MacMon", "Cli", "preferences.json");
        if (path.Length is < 1 or > 4096 || path.Any(char.IsControl) || !path.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Choose a CLI preferences .json path.");
        FilePath = Path.GetFullPath(path);
    }

    internal CliSettingsSnapshot Load()
    {
        try
        {
            var bytes = ReadBytes();
            if (bytes is null) return new(new(), null, "missing", true);
            var revision = Digest(bytes);
            try
            {
                var preferences = JsonSerializer.Deserialize<CliPreferences>(bytes, Json)?.Validated() ?? throw new InvalidDataException();
                return new(preferences, revision, "ok", true);
            }
            catch (Exception ex) when (ex is JsonException or InvalidDataException or ArgumentException)
            { return new(new(), revision, "invalid", false); }
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or NotSupportedException)
        { return new(new(), null, "unavailable", false); }
    }

    internal string Save(CliPreferences preferences, CliSettingsSnapshot expected)
    {
        if (!expected.Writable) throw new IOException("CLI preferences could not be saved; the original file is preserved.");
        var bytes = Encode(preferences);
        using var held = Acquire();
        var current = ReadBytes();
        if ((current is null ? null : Digest(current)) != expected.Revision)
            throw new IOException("CLI preferences changed in another session; that version is preserved.");
        Commit(bytes);
        return Digest(bytes);
    }

    internal string? Reset()
    {
        using var held = Acquire();
        var original = ReadBytes();
        string? backup = null;
        if (original is not null)
        {
            backup = FilePath + ".backup-" + Guid.NewGuid().ToString("N");
            using var file = NewPrivateFile(backup);
            file.Write(original); file.Flush(true);
        }
        Commit(Encode(new()));
        return backup is null ? null : Path.GetFileName(backup);
    }

    private byte[]? ReadBytes()
    {
        if (new FileInfo(FilePath).LinkTarget is not null) throw new IOException("Symbolic-link settings files are not writable CLI preferences.");
        try
        {
            using var file = new FileStream(FilePath, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            if (file.Length > MaximumBytes) throw new InvalidDataException("CLI preferences exceed their size limit.");
            using var bytes = new MemoryStream(); var buffer = new byte[8192]; int count;
            while ((count = file.Read(buffer)) != 0)
            {
                if (bytes.Length + count > MaximumBytes) throw new InvalidDataException("CLI preferences exceed their size limit.");
                bytes.Write(buffer, 0, count);
            }
            return bytes.ToArray();
        }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
    }

    private FileStream Acquire()
    {
        if (OperatingSystem.IsWindows()) Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        else Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        if (new FileInfo(FilePath + ".lock").LinkTarget is not null) throw new IOException("Invalid CLI settings lock.");
        return NewPrivateFile(FilePath + ".lock", FileMode.OpenOrCreate);
    }

    private static byte[] Encode(CliPreferences preferences)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(preferences.Validated(), Json);
        if (bytes.Length > MaximumBytes) throw new InvalidDataException("CLI preferences exceed their size limit.");
        return bytes;
    }
    private static string Digest(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));
    private static FileStream NewPrivateFile(string path, FileMode mode = FileMode.CreateNew)
    {
        var options = new FileStreamOptions { Mode = mode, Access = FileAccess.ReadWrite, Share = FileShare.None };
        if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        return new(path, options);
    }
    private void Commit(byte[] bytes)
    {
        var temporary = FilePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var file = NewPrivateFile(temporary)) { file.Write(bytes); file.Flush(true); }
            File.Move(temporary, FilePath, true);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }
}

using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Nodes;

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

    internal CliSettingsSnapshot SaveChanges(CliPreferences before, CliPreferences after)
    {
        before.Validated(); after.Validated();
        using var held = Acquire();
        var latest = Load();
        if (!latest.Writable) throw new IOException("CLI settings changed to an invalid or inaccessible file.");
        var merged = JsonSerializer.SerializeToNode(latest.Preferences, Json)!.AsObject();
        var original = JsonSerializer.SerializeToNode(before, Json)!.AsObject();
        var updated = JsonSerializer.SerializeToNode(after, Json)!.AsObject();
        foreach (var pair in updated)
            if (pair.Key is not ("views" or "pins" or "jobPins" or "connectionPins") && !JsonNode.DeepEquals(original[pair.Key], pair.Value))
                merged[pair.Key] = pair.Value?.DeepClone();
        var views = MergeViews(latest.Preferences, before, after);
        var pins = MergePins(latest.Preferences, before, after);
        merged["views"] = JsonSerializer.SerializeToNode(views, Json);
        merged["pins"] = JsonSerializer.SerializeToNode(pins, Json);
        merged["jobPins"] = JsonSerializer.SerializeToNode(latest.Preferences.JobPins.Except(before.JobPins.Except(after.JobPins, StringComparer.Ordinal), StringComparer.Ordinal)
            .Concat(after.JobPins.Except(before.JobPins, StringComparer.Ordinal)).Distinct(StringComparer.Ordinal).ToArray(), Json);
        merged["connectionPins"] = JsonSerializer.SerializeToNode(latest.Preferences.ConnectionPins.Except(before.ConnectionPins.Except(after.ConnectionPins, StringComparer.Ordinal), StringComparer.Ordinal)
            .Concat(after.ConnectionPins.Except(before.ConnectionPins, StringComparer.Ordinal)).Distinct(StringComparer.Ordinal).ToArray(), Json);
        var preferences = merged.Deserialize<CliPreferences>(Json)!.Validated();
        var bytes = Encode(preferences); Commit(bytes);
        return new(preferences, Digest(bytes), "ok", true);
    }

    private static Dictionary<string, CliViewPreferences> MergeViews(CliPreferences latest, CliPreferences before, CliPreferences after)
    {
        var views = new Dictionary<string, CliViewPreferences>(latest.Views);
        foreach (var pair in after.Views)
        {
            var prior = before.Views.GetValueOrDefault(pair.Key) ?? new();
            var next = pair.Value; var existing = views.GetValueOrDefault(pair.Key) ?? new();
            if (prior != next) views[pair.Key] = new(
                prior.Top == next.Top ? existing.Top : next.Top,
                prior.Filter == next.Filter ? existing.Filter : next.Filter,
                prior.AppsOnly == next.AppsOnly ? existing.AppsOnly : next.AppsOnly,
                prior.PinnedOnly == next.PinnedOnly ? existing.PinnedOnly : next.PinnedOnly);
        }
        return views;
    }

    private static List<CliPin> MergePins(CliPreferences latest, CliPreferences before, CliPreferences after)
    {
        var pins = latest.Pins.ToList();
        foreach (var pin in before.Pins.Where(pin => !after.Pins.Any(current => current.Id == pin.Id))) pins.RemoveAll(current => current.Id == pin.Id);
        foreach (var pin in after.Pins.Where(pin => !before.Pins.Contains(pin)))
        {
            pins.RemoveAll(current => current.Id == pin.Id || current.SameTarget(pin.Grouped, pin.Key, pin.BootScope));
            pins.Add(pin);
        }
        return pins;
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

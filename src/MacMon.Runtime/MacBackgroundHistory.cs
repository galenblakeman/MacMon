using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using MonCore.Monitoring;

namespace MacMon.Runtime;

public sealed record MacBackgroundHealth(int Version, Guid RunId, string? BootId, Guid Generation,
    DateTimeOffset HeartbeatUtc, DateTimeOffset? LastReadingUtc, DateTimeOffset? RecentCommitUtc,
    DateTimeOffset? TrendCommitUtc, bool RecentFailed, bool TrendFailed, string[] AvailableMetrics);

/// <summary>Committed background files; readers never register, repair or acquire writer ownership.</summary>
public sealed partial class MacBackgroundHistory
{
    public string DirectoryPath { get; }
    public string RecentPath => Path.Combine(DirectoryPath, "recent-history.bin");
    public string TrendPath => Path.Combine(DirectoryPath, "resource-trends.json.gz");
    public string HealthPath => Path.Combine(DirectoryPath, "health.json");
    public string GenerationPath => Path.Combine(DirectoryPath, "generation");
    public MacBackgroundHistory(string? directory = null) => DirectoryPath = directory ?? Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Library", "Application Support", "MacMon", "Background");

    public Guid Generation
    {
        get
        {
            try
            {
                ValidateFile(GenerationPath);
                using var file = File.OpenRead(GenerationPath);
                if (file.Length != 36) return Guid.Empty;
                Span<byte> bytes = stackalloc byte[36]; file.ReadExactly(bytes);
                return Guid.Parse(System.Text.Encoding.UTF8.GetString(bytes));
            }
            catch (Exception error) when (ReadError(error)) { return Guid.Empty; }
        }
    }
    public async Task<MacBackgroundHealth?> ReadHealthAsync(CancellationToken token = default)
    {
        try
        {
            ValidateFile(HealthPath);
            using var file = File.OpenRead(HealthPath);
            if (file.Length is <= 0 or > 8192) return null;
            var health = await JsonSerializer.DeserializeAsync<MacBackgroundHealth>(file, cancellationToken: token);
            return health is { Version: 1, AvailableMetrics.Length: <= 5 } && health.Generation == Generation &&
                health.RunId != Guid.Empty && health.AvailableMetrics.All(metric => metric is "cpu" or "memory" or "disk" or "network" or "gpu")
                ? health : null;
        }
        catch (Exception error) when (ReadError(error)) { return null; }
    }
    public MacHistoryArchive? ReadRecent()
    {
        try
        {
            ValidateFile(RecentPath);
            using var file = File.OpenRead(RecentPath);
            var archive = MacHistoryStore.ReadArchive(file);
            if (archive.Entries.Any(entry => !entry.Sample.ResourceOnly || entry.Sample.Processes.Count != 0))
                throw new InvalidDataException("Background history contains process observations.");
            return archive;
        }
        catch (Exception error) when (ReadError(error)) { return null; }
    }
    public async Task<ResourceTrendArchiveState?> ReadTrendsAsync(CancellationToken token = default)
    {
        try
        {
            ValidateFile(TrendPath);
            return (await ResourceTrendArchive.LoadAsync(TrendPath, token)).Snapshot(DateTimeOffset.UtcNow);
        }
        catch (Exception error) when (ReadError(error)) { return null; }
    }
    public FileStream AcquireWriter()
    {
        if (new DirectoryInfo(DirectoryPath).LinkTarget is not null) throw new IOException("Background directory cannot be a symbolic link.");
        MacRecordingFiles.PrivateDirectory(DirectoryPath);
        ValidateDirectory();
        var path = Path.Combine(DirectoryPath, "writer.lock");
        ValidateFile(path);
        return MacRecordingFiles.Lock(path);
    }
    private void ValidateDirectory()
    {
        if (new DirectoryInfo(DirectoryPath).LinkTarget is not null) throw new IOException("Invalid background directory.");
        ValidateOwner(DirectoryPath);
        if (!OperatingSystem.IsWindows() && (File.GetUnixFileMode(DirectoryPath) &
            (UnixFileMode.GroupRead | UnixFileMode.GroupWrite | UnixFileMode.GroupExecute |
             UnixFileMode.OtherRead | UnixFileMode.OtherWrite | UnixFileMode.OtherExecute)) != 0)
            throw new UnauthorizedAccessException("Background directory must be private to this account.");
    }
    internal void ValidateFile(string path)
    {
        ValidateDirectory();
        if (new FileInfo(path).LinkTarget is not null || System.IO.Directory.Exists(path))
            throw new IOException("Invalid background file.");
        if (File.Exists(path)) ValidateOwner(path);
    }
    internal void WriteText(string path, string text)
    {
        ValidateFile(path);
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var file = MacRecordingFiles.PrivateFile(temporary))
            {
                using var writer = new StreamWriter(file, leaveOpen: true);
                writer.Write(text); writer.Flush(); file.Flush(true);
            }
            File.Move(temporary, path, true);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }
    /// <summary>Call only after unregistering and awaiting collector exit; lease rejects a still-running writer.</summary>
    public void Clear()
    {
        using var writer = AcquireWriter();
        var deletions = new List<string>();
        foreach (var path in System.IO.Directory.EnumerateFiles(DirectoryPath))
        {
            var name = Path.GetFileName(path);
            var known = new[] { "recent-history.bin", "resource-trends.json.gz", "health.json", "generation" };
            if (!known.Any(item => name == item || name.StartsWith(item + ".", StringComparison.Ordinal) && name.EndsWith(".tmp", StringComparison.Ordinal))) continue;
            ValidateFile(path); deletions.Add(path);
        }
        foreach (var path in deletions) File.Delete(path);
        WriteText(GenerationPath, Guid.NewGuid().ToString("D"));
    }
    private static void ValidateOwner(string path)
    {
        if (!OperatingSystem.IsMacOS()) return;
        if (LStat(path, out var info) != 0 || info.User != GetEffectiveUser() || (info.Mode & 0x12) != 0)
            throw new UnauthorizedAccessException("Background storage must be owned by this account and not writable by other accounts.");
    }
    // Darwin stat64: mode at 4, uid at 16; exact ABI size prevents native buffer overruns.
    [StructLayout(LayoutKind.Explicit, Size = 144)]
    private struct DarwinStat
    {
        [FieldOffset(4)] public ushort Mode;
        [FieldOffset(16)] public uint User;
    }
    [LibraryImport("/usr/lib/libSystem.B.dylib", EntryPoint = "lstat64", StringMarshalling = StringMarshalling.Utf8)]
    private static partial int LStat(string path, out DarwinStat info);
    [LibraryImport("/usr/lib/libSystem.B.dylib", EntryPoint = "geteuid")]
    private static partial uint GetEffectiveUser();
    internal static bool ReadError(Exception error) => error is IOException or UnauthorizedAccessException or
        InvalidDataException or ArgumentException or OverflowException or NotSupportedException or JsonException or FormatException;
}

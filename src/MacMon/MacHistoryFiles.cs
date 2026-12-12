using System.Security.Cryptography;
using System.Text.Json;
using MacMon.Runtime;
using MonCore.Monitoring;

namespace MacMon;

internal sealed record MacHistoryFilesResult(HistoryLoadResult History, InvestigationHistory? Investigation = null);

/// <summary>Resource-first commits with a correlated investigation sidecar. Incomplete pairs never join.</summary>
internal static class MacHistoryFiles
{
    internal static string Sidecar(string path) => path + ".investigation.gz";
    private static FileStream Lease(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        return new FileStream(path + ".write.lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
    }
    private static string Digest(string path)
    {
        using var file = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(file));
    }
    internal static void Save(string path, IReadOnlyList<MacHistoryEntry> entries, InvestigationHistory? investigation = null)
    {
        using var lease = Lease(path);
        MacHistoryStore.Save(path, entries);
        if (investigation is not null) MacEvidenceFiles.SaveInvestigation(Sidecar(path), investigation, Digest(path));
    }
    internal static void Delete(string path)
    {
        using var lease = Lease(path);
        if (File.Exists(path)) File.Delete(path);
        if (File.Exists(Sidecar(path))) File.Delete(Sidecar(path));
    }
    internal static MacHistoryFilesResult Load(string path, int retention, DateTimeOffset now, long moment)
    {
        try
        {
            using var lease = Lease(path);
            var history = MacHistoryStore.Load(path, retention, now, moment);
            if (history.Entries.Count == 0 || !File.Exists(Sidecar(path))) return new(history);
            try { return new(history, InvestigationHistory.LoadArchive(Sidecar(path), Digest(path))); }
            catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or JsonException or ArgumentException or OverflowException)
            {
                return new(history with { CanSave = false,
                    Error = UiText.Get("Saved investigation history was invalid and was preserved.") });
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        { return new(new([], Error: UiText.Get("History is in use or unavailable; existing files are preserved."), CanSave: false)); }
    }
}

using System.Security.Cryptography;

namespace MacMon.Runtime;

internal static class MacRecordingFiles
{
    internal static string OutputPath(string path, string extension)
    {
        if (path is null || path.Length is < 1 or > 4096 || path.Any(char.IsControl) || !path.EndsWith(extension, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Choose a valid recording filename with the required extension.");
        var full = Path.GetFullPath(path);
        if (!Directory.Exists(Path.GetDirectoryName(full))) throw new ArgumentException("The recording's parent directory must exist.");
        return full;
    }

    internal static void PrivateDirectory(string path)
    {
        if (OperatingSystem.IsWindows()) Directory.CreateDirectory(path);
        else Directory.CreateDirectory(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    }
    internal static FileStream PrivateFile(string path, FileMode mode = FileMode.CreateNew)
    {
        var options = new FileStreamOptions { Mode = mode, Access = FileAccess.ReadWrite, Share = FileShare.None };
        if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        return new(path, options);
    }
    internal static FileStream Lock(string path)
    {
        if (new FileInfo(path).LinkTarget is not null) throw new IOException("Recording locks must not be symbolic links.");
        return PrivateFile(path, FileMode.OpenOrCreate);
    }
    internal static void CheckDestination(string path, bool overwrite)
    {
        if (new FileInfo(path).LinkTarget is not null || Directory.Exists(path)) throw new IOException("Invalid recording destination.");
        if (!overwrite && File.Exists(path)) throw new IOException("Recording exists; use --overwrite to replace it.");
    }

    internal static string? Revision(string path)
    {
        try
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            if (file.Length > 64L * 1024 * 1024) throw new InvalidDataException("Existing recording exceeds its size limit.");
            return Convert.ToHexString(SHA256.HashData(file));
        }
        catch (FileNotFoundException) { return null; }
    }

    internal static async Task CommitIncidentAsync(string path, MonCore.Monitoring.IncidentRecording recording, MacCliEvidenceBuffer evidence,
        bool overwrite, string? expectedRevision, CancellationToken token)
    {
        var directory = Path.Combine(Path.GetDirectoryName(path)!, ".macmon-incident-" + Guid.NewGuid().ToString("N"));
        PrivateDirectory(directory);
        try
        {
            var file = Path.Combine(directory, Path.GetFileName(path));
            await Task.Run(() => recording.Save(file, overwrite: false), token);
            var digest = Revision(file)!; var sidecar = file + MacCliEvidence.Suffix;
            await MacCliEvidence.WriteAsync(sidecar, evidence.Snapshot(digest, recording.Observations.Select(frame => frame.Sample).ToArray()), token);
            foreach (var staged in new[] { file, sidecar })
            {
                if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(staged, UnixFileMode.UserRead | UnixFileMode.UserWrite);
                using var flush = new FileStream(staged, FileMode.Open, FileAccess.ReadWrite, FileShare.None); flush.Flush(true);
            }
            token.ThrowIfCancellationRequested(); CheckDestination(path, overwrite); CheckDestination(path + MacCliEvidence.Suffix, overwrite);
            if (Revision(path) != expectedRevision) throw new IOException("Recording changed during collection.");
            // Publication has no cancellation point between these renames. Digest mismatch makes an orphan sidecar unusable if the source rename fails.
            File.Move(sidecar, path + MacCliEvidence.Suffix, overwrite);
            File.Move(file, path, overwrite);
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, true); }
    }

    /// <summary>Encode inside a private directory, then publish only a complete private file.</summary>
    internal static async Task<string> CommitAsync(string path, bool overwrite, Func<string, Task> encode, CancellationToken token,
        string? expectedRevision = null, bool checkRevision = false)
    {
        var stage = Path.Combine(Path.GetDirectoryName(path)!, ".macmon-recording-" + Guid.NewGuid().ToString("N"));
        var file = Path.Combine(stage, Path.GetFileName(path));
        token.ThrowIfCancellationRequested(); PrivateDirectory(stage);
        try
        {
            await encode(file);
            if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(file, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            using (var flush = new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) flush.Flush(true);
            token.ThrowIfCancellationRequested(); CheckDestination(path, overwrite);
            if (checkRevision && Revision(path) != expectedRevision) throw new IOException("Recording changed during collection; existing evidence is preserved.");
            var revision = Revision(file)!;
            File.Move(file, path, overwrite);
            return revision;
        }
        finally
        {
            // The codecs clean their own sibling temporaries; this directory contains only this operation's staging data.
            if (Directory.Exists(stage)) Directory.Delete(stage, true);
        }
    }
}

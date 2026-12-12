using MonCore.Monitoring;

namespace MacMon.Runtime;

/// <summary>Keep shared codecs' temporary files private until complete evidence is published.</summary>
public static class MacEvidenceFiles
{
    public static void SaveIncident(string path, IncidentRecording recording, bool overwrite = true) =>
        Save(path, staged => recording.Save(staged, overwrite: false), overwrite);

    public static void SaveInvestigation(string path, InvestigationHistory investigation, string correlationId) =>
        Save(path, staged => investigation.SaveArchive(staged, correlationId), true);

    private static void Save(string path, Action<string> encode, bool overwrite) =>
        MacRecordingFiles.CommitAsync(Path.GetFullPath(path), overwrite, staged =>
        {
            encode(staged);
            return Task.CompletedTask;
        }, CancellationToken.None).GetAwaiter().GetResult();
}

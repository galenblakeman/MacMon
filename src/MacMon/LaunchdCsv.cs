using System.Globalization;
using System.Text;
using MonCore.MacOS;

namespace MacMon;

/// <summary>Raw launchd observations, independent of the current table filters and control state.</summary>
public static class LaunchdCsv
{
    public static void Write(string path, IReadOnlyList<LaunchdSnapshot> snapshots)
    {
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            using (var writer = new StreamWriter(file, new UTF8Encoding(true)))
            {
                writer.WriteLine("observed_at_utc,context_id,user_id,bootstrap_manager,label,reported_pid,last_exit_status,verified_process_id,lifetime_domain,creation_token");
                foreach (var snapshot in snapshots)
                    foreach (var job in snapshot.Jobs)
                    {
                        var identity = job.ObservedIdentity;
                        writer.WriteLine(string.Join(',', new[] { snapshot.ObservedAt.ToUniversalTime().ToString("O"),
                            job.Id.Context.ContextId.ToString(), job.Id.Context.UserId.ToString(CultureInfo.InvariantCulture),
                            Safe(job.Id.Context.Manager), Safe(job.Id.Label), job.ReportedPid?.ToString(CultureInfo.InvariantCulture) ?? "",
                            job.LastExitStatus.ToString(CultureInfo.InvariantCulture), identity?.ProcessId.ToString(CultureInfo.InvariantCulture) ?? "",
                            identity?.Domain.ToString() ?? "", identity?.StartToken.ToString(CultureInfo.InvariantCulture) ?? "" }));
                    }
                writer.Flush(); file.Flush(true);
            }
            File.Move(temporary, path, true);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }
    private static string Safe(string text)
    {
        // Quoting alone does not prevent spreadsheet formula evaluation.
        var value = text.TrimStart().FirstOrDefault() is '=' or '+' or '-' or '@' or '\t' or '\r' ? "'" + text : text;
        return "\"" + value.Replace("\"", "\"\"") + "\"";
    }
}

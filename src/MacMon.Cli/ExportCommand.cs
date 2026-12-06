using System.CommandLine;
using System.Text;
using MacMon.Runtime;
using MonCore.Terminal;

namespace MacMon.Cli;

internal sealed record CsvExportSummary(string OutputPath, string Source, string Kind, int Observations, int Rows);

internal static class ExportCommand
{
    internal static void Add(RootCommand root, Func<MacMonitor> createMonitor, TextWriter output, TextWriter error)
    {
        var command = new Command("export", "Atomically export all retained resource or process observations from saved Mac history or an incident to CSV");
        var source = new Option<string>("--source") { DefaultValueFactory = _ => "history" };
        source.AcceptOnlyFromAmong("history", "incident");
        var kind = new Option<string>("--kind") { DefaultValueFactory = _ => "resources" };
        kind.AcceptOnlyFromAmong("resources", "processes", "usage", "jobs", "connections", "traffic");
        var file = new Option<string?>("--file") { Description = "Absolute saved source; history defaults to the GUI checkpoint, incident requires a file" };
        var destination = new Option<string>("--output") { Required = true, Description = "Destination .csv path (parent folder must exist)" };
        var start = new Option<DateTimeOffset?>("--start-utc") { Description = "Optional inclusive start; requires --end-utc, at most 24 hours" };
        var end = new Option<DateTimeOffset?>("--end-utc") { Description = "Optional exclusive end" };
        var endpoints = new Option<bool>("--include-endpoints") { Description = "Disclose saved socket endpoints when they were recorded" }; command.Add(endpoints);
        var noColor = new Option<bool>("--no-color"); command.Add(noColor);
        var format = TerminalCommandSupport.Format("Summary as table or json; file is always CSV");
        var cli = new Option<bool>("--cli"); var directory = new Option<string?>("--record-directory"); command.Add(cli); command.Add(directory);
        command.Add(source); command.Add(kind); command.Add(file); command.Add(destination); command.Add(start); command.Add(end); command.Add(format);
        TerminalCommandSupport.SetAction(command, error, async (parsed, token) =>
        {
            var selectedFile = InvestigationCommands.ResolveRecordingFile(parsed.GetValue(file), parsed.GetValue(cli), parsed.GetValue(directory), "cli-history.mmh.gz");
            if (parsed.GetValue(cli) && parsed.GetValue(source) != "history") throw new ArgumentException("--cli requires a history source.");
            var path = ValidateDestination(parsed.GetValue(destination)!);
            await using var monitor = createMonitor();
            var sourcePath = parsed.GetValue(source) == "incident" ? selectedFile : selectedFile ??
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Library", "Application Support", "MacMon", "history.mmh.gz");
            if (sourcePath is not null) GuardSource(path, sourcePath);
            var result = await monitor.Archives.SavedSamplesAsync(selectedFile, parsed.GetValue(source)!,
                parsed.GetValue(start), parsed.GetValue(end), token);
            if (result.Status != "ok" || result.Data is not MacSavedSamples saved)
                return await CliCommand.WriteAsync(result with { Data = null, Count = 0 }, monitor, output, parsed.GetValue(format)!, parsed.GetValue(noColor));
            var selectedKind = parsed.GetValue(kind);
            if (selectedKind == "jobs" && !saved.JobsRecorded && saved.Jobs.Count == 0 || selectedKind == "connections" && !saved.ConnectionsRecorded && saved.Connections.Count == 0 || selectedKind == "traffic" && !saved.TrafficRecorded && saved.Traffic.Count == 0)
                return await CliCommand.WriteAsync(new(null, null, "unavailable", Historical: true, Freshness: "historical"), monitor, output, parsed.GetValue(format)!, parsed.GetValue(noColor));
            if (!parsed.GetValue(endpoints)) saved = saved with { Connections = saved.Connections.Select(row => row with { Connection = row.Connection with { LocalAddress = null, LocalPort = null, RemoteAddress = null, RemotePort = null } }).ToArray() };
            var rows = await Task.Run(() => Write(path, saved, parsed.GetValue(kind)!, token), token);
            return await CliCommand.WriteAsync(new(null, new CsvExportSummary(path, saved.Source, parsed.GetValue(kind)!, saved.Samples.Count, rows),
                Count: rows, Historical: true, Freshness: "historical"), monitor, output, parsed.GetValue(format)!, parsed.GetValue(noColor));
        }, _ => "MacMon export failed. Check paths, interval bounds and destination permissions; the source is preserved.");
        root.Add(command);
    }

    internal static string ValidateDestination(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || path.Length > 4096 || path.Any(char.IsControl) || !path.EndsWith(".csv", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Choose a .csv output path.");
        var full = Path.GetFullPath(path);
        if (!Directory.Exists(Path.GetDirectoryName(full))) throw new ArgumentException("The output directory must exist.");
        return full;
    }

    internal static void GuardSource(string output, string source)
    {
        if (!Path.IsPathFullyQualified(source)) throw new ArgumentException("Use an absolute source path.");
        var target = Resolve(output);
        foreach (var protectedPath in new[] { source, source + ".investigation.gz", source + MacCliEvidence.Suffix, source + ".write.lock" })
            if (string.Equals(target, Resolve(protectedPath), StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("The export must not replace its source or associated evidence.");
    }

    private static string Resolve(string path, int depth = 0)
    {
        if (depth > 40) throw new IOException("Too many symbolic links in export path.");
        var full = Path.GetFullPath(path); var current = Path.GetPathRoot(full)!;
        foreach (var part in full[current.Length..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
        {
            current = Path.Combine(current, part);
            FileSystemInfo item = Directory.Exists(current) ? new DirectoryInfo(current) : new FileInfo(current);
            if (item.LinkTarget is not null && item.ResolveLinkTarget(true) is { } resolved) current = Resolve(resolved.FullName, depth + 1);
        }
        return current;
    }

    internal static int Write(string path, MacSavedSamples samples, string kind, CancellationToken token)
    {
        if (kind is not ("resources" or "processes" or "usage" or "jobs" or "connections" or "traffic")) throw new ArgumentException("Invalid export kind.");
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            int rows;
            using (var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536))
            using (var writer = new StreamWriter(file, new UTF8Encoding(true), 65536))
            {
                rows = CliCsv.WriteSaved(writer, samples, kind, token);
                writer.Flush(); file.Flush(true);
            }
            token.ThrowIfCancellationRequested();
            File.Move(temporary, path, true);
            return rows;
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }
}

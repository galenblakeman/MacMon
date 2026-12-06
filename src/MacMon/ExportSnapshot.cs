using Avalonia.Platform.Storage;
using MonCore.MacOS;
using MonCore.Monitoring;

namespace MacMon;

internal sealed record ExportDestination(string? LocalPath);

/// <summary>The retained data selected before opening the save picker.</summary>
internal sealed record ExportSnapshot(CsvExportKind Kind, MonitorSample[] Samples, ConnectionCapture[] Connections,
    LaunchdSnapshot[] Jobs, UsagePeriod? Period, DateTimeOffset UsageSince)
{
    internal bool Available => Kind != CsvExportKind.UsageTotals || Period is not null;

    internal static FilePickerSaveOptions PickerOptions(CsvExportKind kind) => new()
    {
        Title = UiText.Get(kind switch
        {
            CsvExportKind.ResourceHistory => "Export resource history", CsvExportKind.UsageTotals => "Export usage totals",
            CsvExportKind.Connections => "Export connection observations", CsvExportKind.Services => "Export job observations",
            _ => "Export retained process samples"
        }),
        SuggestedFileName = $"MacMon-{kind}-{DateTime.Now:yyyyMMdd-HHmmss}.csv",
        DefaultExtension = "csv",
        FileTypeChoices = [new FilePickerFileType("CSV") { Patterns = ["*.csv"] }]
    };

    internal async Task<string?> Save(Func<FilePickerSaveOptions, Task<ExportDestination?>> chooseFile)
    {
        if (!Available) return UiText.Get("Usage unavailable for this historical range.");
        var file = await chooseFile(PickerOptions(Kind));
        if (file is null) return null;
        var path = file.LocalPath;
        if (path is null) return UiText.Get("Choose a local file for export.");
        try
        {
            await Task.Run(() => Write(path));
            return Success(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { return UiText.Interpolate($"Export failed: {ex.Message}"); }
    }

    internal void Write(string path)
    {
        if (Kind == CsvExportKind.Services) LaunchdCsv.Write(path, Jobs);
        else if (Kind == CsvExportKind.ResourceHistory) MacResourceCsv.Write(path, Samples);
        else CsvExport.Write(path, Kind, Samples, Period?.Apps.ToArray() ?? [], Period?.Since ?? UsageSince,
            Period?.MachineBusyTicks ?? 0, Period?.NotAttributedTicks ?? 0, connections: Connections, usagePeriod: Period);
    }

    internal string Success(string path) => Kind switch
    {
        CsvExportKind.Services => UiText.Interpolate($"Exported {Jobs.Length} job observations to {path}"),
        CsvExportKind.UsageTotals => UiText.Interpolate($"Exported usage to {path}"),
        _ => UiText.Interpolate($"Exported {Samples.Length} retained samples to {path}")
    };
}

using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Media;
using MonCore.Monitoring;

namespace MacMon;

public sealed partial class MainWindow
{
    private void ShowCapturesMenu()
    {
        var menu = CaptureToolbar.CreateMenu(_captureOptions, _captures,
            _session.History.Samples.LastOrDefault()?.Timestamp ?? DateTimeOffset.Now, SelectCapture,
            OpenCaptureFolder, () => ShowSettings(SettingsSection.AutomaticCaptures), CaptureMarkerBrush);
        AutomaticCaptures.ContextMenu = menu;
        menu.Open(AutomaticCaptures);
        _ = UpdateCaptureFolderCount((MenuItem)menu.Items[^2]!);
    }

    private IBrush CaptureMarkerBrush(CaptureMetric metric) => AutomaticIncidentRecorder.TimelineMetric(metric) switch
    {
        CaptureMetric.Memory => Chart.MemoryBrush,
        CaptureMetric.Network => Chart.NetworkBrush,
        CaptureMetric.Gpu => Chart.GpuBrush,
        CaptureMetric.PrimaryDisk => Chart.StorageBrush,
        CaptureMetric.SecondaryDisk => Chart.SecondDiskBrush,
        _ => Chart.CpuBrush
    };

    private async Task UpdateCaptureFolderCount(MenuItem item)
    {
        var folder = _captureOptions.ReportFolder;
        var count = await Task.Run(() => MacCaptureReports.LoadRecords(folder).Count);
        item.Header = UiText.Format("Open reports folder ({0})", count);
    }

    private Task OpenCaptureFolder()
    {
        try
        {
            var folder = _captureOptions.ReportFolder;
            Directory.CreateDirectory(folder);
            Process.Start(new ProcessStartInfo("/usr/bin/open") { UseShellExecute = false, ArgumentList = { folder } })?.Dispose();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        { _operationStatus = UiText.Interpolate($"Could not open report: {ex.Message}"); Update(); }
        return Task.CompletedTask;
    }
}

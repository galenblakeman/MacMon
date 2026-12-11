using Avalonia.Controls;
using MonCore.MacOS;

namespace MacMon;

public sealed partial class LaunchdView
{
    private bool CanManage(LaunchdJob job, LaunchdAction action) => !_stopped && !_historical &&
        !_controlling && !Inventory.IsStale && _controlJob is not null &&
        Inventory.LastSuccess is { } snapshot && snapshot.Context == job.Id.Context && snapshot.Jobs.Contains(job) &&
        MacLaunchdReader.CanControl(job, action);

    private void UpdateControlButtons()
    {
        StartJob.IsEnabled = SelectedJob is { } start && CanManage(start.Job, LaunchdAction.Start);
        StopJob.IsEnabled = SelectedJob is { } stop && CanManage(stop.Job, LaunchdAction.Stop);
        RestartJob.IsEnabled = SelectedJob is { } restart && CanManage(restart.Job, LaunchdAction.Restart);
    }

    private Task ManageSelected(LaunchdAction action) => ResolveSelectedJob() is { } row
        ? Manage(row.Job, action) : Task.CompletedTask;

    private async Task Manage(LaunchdJob job, LaunchdAction action)
    {
        if (!CanManage(job, action) || TopLevel.GetTopLevel(this) is not Window window) return;
        var label = UiText.Get(action switch
        { LaunchdAction.Start => "Start job", LaunchdAction.Stop => "Stop job", _ => "Restart job" });
        var details = label + "\n" + job.Id.Label + "\n" + LaunchdPresentation.Context(job.Id.Context) + "\n\n" +
            UiText.Get("This controls the loaded job in MacMon's current bootstrap context. No administrator access is requested.") + "\n\n" +
            UiText.Get("Stopping or restarting a job can interrupt applications and lose unsaved work. Launchd may restart a stopped job automatically. This does not disable the job or change its configuration.") + "\n\n" +
            UiText.Get("The job and observed process lifetime will be checked again after confirmation. The command targets the job label; launchd can change its process immediately afterwards.");
        if (!await new ProcessDialog("Confirm job action", details, true, label).ShowDialog<bool>(window) ||
            _stopped || _historical || _controlling) return;
        _controlling = true;
        UpdateControlButtons();
        try
        {
            var result = await _controlJob!(job, action, _actionStop.Token);
            if (_stopped) return;
            await Refresh();
            if (_stopped) return;
            var message = ControlMessage(result.Status);
            if (result.Error is { } error) message += "\n\n" + error;
            await new ProcessDialog("Job action result", job.Id.Label + "\n\n" + message).ShowDialog<bool>(window);
        }
        catch (OperationCanceledException) when (_actionStop.IsCancellationRequested) { }
        finally { _controlling = false; if (!_stopped) UpdateControlButtons(); }
    }
    private static string ControlMessage(LaunchdControlStatus status)
    {
        return UiText.Get(status switch
            {
                LaunchdControlStatus.Requested => "Launchd accepted the request. Refresh to observe the resulting job state; completion is not guaranteed.",
                LaunchdControlStatus.RestartedByPolicy => "A new process lifetime was observed after Stop. Launchd restarted the job under its own policy.",
                LaunchdControlStatus.Changed => "The job, bootstrap context or process lifetime changed. No control command was sent. Review the refreshed job before trying again.",
                LaunchdControlStatus.Unavailable => "Job control is unavailable for this observation. No control command was sent.",
                LaunchdControlStatus.RestartIncomplete => "Stop was accepted, but restart could not be confirmed. The job may be stopped or may have restarted automatically. Refresh and inspect it before trying again.",
                _ => "The job action failed or its outcome is unknown. Refresh to inspect the job. MacMon does not request elevated access."
            });
    }
}

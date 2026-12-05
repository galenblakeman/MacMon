using Avalonia.Controls;
using MonCore.MacOS;
using MonCore.Monitoring;

namespace MacMon;

public sealed partial class MainWindow
{
    private readonly MacProcessSuspensions _suspensions = new();
    private bool CanSuspendSelected => !_closing && !_processActionPending && !_inspection.IsHistorical && !Grouped &&
        ResolveSelection() is { State: PinnedProcessState.Present } selected && MacProcessSuspensions.Eligible(selected.Usage) &&
        selected.Usage.ProcessId != Environment.ProcessId && !_suspensions.Owns(selected.Usage);
    private bool CanResumeSelected => !_closing && !_processActionPending && !_inspection.IsHistorical && !Grouped &&
        ResolveSelection() is { } selected && _suspensions.Owns(selected.Usage);
    private async Task SuspendSelectedProcess()
    {
        if (!CanSuspendSelected || ResolveSelection() is not { } selected) return;
        var process = selected.Usage;
        _processActionPending = true; UpdateSelection();
        try
        {
            var warning = UiText.Get("Suspend this process? Other apps waiting on it may hang. Resume sends SIGCONT, which can also release stops made by other tools. MacMon resumes its stops before closing; a crash or forced quit can leave the process stopped.") +
                $"\n\n{process.Name} · PID {process.ProcessId}\n{process.ImagePath}";
            if (!await new ProcessDialog("Suspend process?", warning, true, "Suspend").ShowDialog<bool>(this) || _closing) return;
            var error = _suspensions.Suspend(process);
            _operationStatus = error is null ? UiText.Get("Process suspended.") : UiText.Get(error);
        }
        finally { _processActionPending = false; Update(); }
    }
    private Task ResumeSelectedProcess()
    {
        if (CanResumeSelected && ResolveSelection() is { } selected)
        {
            var error = _suspensions.Resume(selected.Usage);
            _operationStatus = error is null ? UiText.Get("Process resumed.") : UiText.Get(error);
            Update();
        }
        return Task.CompletedTask;
    }
    private string SuspensionLabel(ProcessUsage process) => !_inspection.IsHistorical && !Grouped && _suspensions.Owns(process)
        ? UiText.Get(_suspensions.IsSuspended(process) == true ? "Suspended" : "Suspension requested") : "";
    private bool _resumingOnClose;
    private async Task<bool> ResumeBeforeClosing()
    {
        if (_resumingOnClose) return false;
        _resumingOnClose = true;
        try
        {
            var errors = _suspensions.ResumeAll();
            if (errors.Length == 0) return true;
            await new ProcessDialog("Resume required", UiText.Get("MacMon could not resume every process it suspended. The window will stay open so you can retry.") +
                "\n\n" + string.Join("\n", errors.Select(UiText.Get))).ShowDialog<bool>(this);
            return false;
        }
        finally { _resumingOnClose = false; }
    }
}

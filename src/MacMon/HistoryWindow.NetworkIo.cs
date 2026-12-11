using MonCore.Monitoring;

namespace MacMon;

public sealed record HistoryNetworkIoRow(string Name, int Pid, string Path, string Receive, string Send, string Received, string Sent, string Observed);

public sealed partial class HistoryWindow
{
    private IncidentWorkspace? _networkIoWorkspace;
    private int _networkIoIndex = -2, _networkIoRange = -1;
    private string? _networkIoLanguage;
    private string _networkIoReport = "";
    private void InitializeNetworkIo()
    {
        NetworkIoRangeChoice.ItemsSource = new[] { UiText.Get("Selected observation"), UiText.Get("±15 seconds"), UiText.Get("Entire recording") };
        NetworkIoRangeChoice.SelectedIndex = 1;
        NetworkIoRangeChoice.SelectionChanged += (_, _) => RefreshNetworkIo();
        DetailViews.SelectionChanged += (_, e) => { if (e.Source == DetailViews) RefreshNetworkIo(); };
    }
    private void RefreshNetworkIo(bool force = false)
    {
        if (NetworkIoRangeChoice is null || !force && DetailViews.SelectedItem != NetworkIoTab) return;
        var range = (NetworkIoRange)Math.Clamp(NetworkIoRangeChoice.SelectedIndex, 0, 2);
        var index = range == NetworkIoRange.Entire ? -1 : _workspace.Index;
        if (ReferenceEquals(_networkIoWorkspace, _workspace) && _networkIoIndex == index && _networkIoRange == (int)range && _networkIoLanguage == UiText.Language) return;
        _networkIoWorkspace = _workspace; _networkIoIndex = index; _networkIoRange = (int)range; _networkIoLanguage = UiText.Language;
        PresentNetworkIo(range);
    }
    private void PresentNetworkIo(NetworkIoRange range)
    {
        var snapshot = NetworkIoInspection.Inspect(_workspace, range);
        NetworkIoSummary.Text = UiText.Format("{0} observations · {1} without traffic · {2} gaps · {3} partial traffic frames", snapshot.Observations, snapshot.Missing, snapshot.Gaps, snapshot.Partial);
        NetworkIoInterfaces.Text = string.Join('\n', snapshot.Interfaces.Select(row => UiText.Format("Interface: {0} · Receive: {1} · Send: {2}",
            string.IsNullOrEmpty(row.Name) ? UiText.Get("Unavailable") : row.Name, TableUnits.IoRate(row.Receive), TableUnits.IoRate(row.Send))));
        NetworkIoCoverage.Text = UiText.Get("Traffic totals are observed transport bytes, including loopback. Coverage is incomplete; payloads are not read.") + "\n" +
            UiText.Get(range == NetworkIoRange.Selected ? "Selected byte totals cover the collector session, not one observation." :
                "Range bytes include only adjacent retained interval-counter deltas. Missing intervals, session changes and counter resets are excluded; unavailable totals are not zero.") + "\n" +
            UiText.Get("Interface rates are independent. Packet counts and endpoint traffic attribution were not retained.") + "\n" +
            UiText.Format("{0} of {1} traffic identities shown", snapshot.Processes.Count, snapshot.TotalProcesses);
        foreach (var (flag, label) in new[] {
            (ProcessNetworkQuality.WarmingUp, "Traffic collector is warming up."),
            (ProcessNetworkQuality.Provisional, "Traffic readings are provisional."),
            (ProcessNetworkQuality.Unavailable, "Per-app traffic is off or was not observed for this capture."),
            (ProcessNetworkQuality.Discontinuity, "Traffic intervals cross a sampling, clock or wake gap."),
            (ProcessNetworkQuality.CapacityExceeded, "The bounded traffic inventory reached its capacity.") })
            if (snapshot.Quality.HasFlag(flag)) NetworkIoCoverage.Text += "\n" + UiText.Get(label);
        foreach (var (flag, label) in new[] {
            (ProcessNetworkIncompleteReason.OwnershipUnavailable, "Some flow owners could not be verified."),
            (ProcessNetworkIncompleteReason.NativeLoss, "Native traffic messages were lost or a provider was unavailable."),
            (ProcessNetworkIncompleteReason.InvalidEvent, "A traffic counter or message was invalid."),
            (ProcessNetworkIncompleteReason.ClockDiscontinuity, "Traffic intervals cross a sampling, clock or wake gap."),
            (ProcessNetworkIncompleteReason.CapacityExceeded, "The bounded traffic inventory reached its capacity.") })
            if (snapshot.Reasons.HasFlag(flag)) NetworkIoCoverage.Text += "\n" + UiText.Get(label);
        var rows = snapshot.Processes.Select(row => new HistoryNetworkIoRow(row.Owner.Name, row.Owner.ProcessId, row.Owner.ImagePath,
            TableUnits.IoRate(row.Receive), TableUnits.IoRate(row.Send), TableUnits.IoTotal(row.Received), TableUnits.IoTotal(row.Sent), row.Readings.ToString())).ToArray();
        NetworkIoList.ItemsSource = rows;
        NetworkIoEmpty.IsVisible = rows.Length == 0;
        _networkIoReport = string.Join('\n', UiText.Get("Network I/O"), NetworkIoSummary.Text, NetworkIoInterfaces.Text, NetworkIoCoverage.Text,
            UiText.Get(range == NetworkIoRange.Selected ? "Session bytes" : "Observed range bytes"),
            string.Join('\n', rows.Select(row => $"{row.Name}\t{row.Pid}\t{row.Receive}\t{row.Send}\t{row.Received}\t{row.Sent}\t{row.Observed}\n{row.Path}")));
        NetworkIoBytesLabel.Text = UiText.Get(range == NetworkIoRange.Selected ? "Session bytes" : "Observed range bytes");
    }
}

using Avalonia.Controls;
using MonCore.Monitoring;

namespace MacMon;

public sealed record ExportSelection(CsvExportKind Kind, bool ChartRange);
public sealed partial class ExportDialog : Window
{
    public static CsvExportKind InitialKind(bool compact, int tab) => compact ? CsvExportKind.ResourceHistory : tab == 1 ? CsvExportKind.Services :
        tab == 2 ? CsvExportKind.UsageTotals : tab == 3 ? CsvExportKind.Connections : CsvExportKind.ProcessSamples;
    public ExportDialog() : this(CsvExportKind.ResourceHistory) { }
    public ExportDialog(CsvExportKind initialKind)
    {
        InitializeComponent();
        ConnectionsChoice.IsCheckedChanged += (_, _) => UpdateChoice();
        JobsChoice.IsCheckedChanged += (_, _) => UpdateChoice();
        UsageChoice.IsCheckedChanged += (_, _) => UpdateChoice();
        CancelAction.Click += (_, _) => Close();
        ExportCsv.Click += (_, _) => Close(Selection);
        ResourceChoice.IsChecked = initialKind == CsvExportKind.ResourceHistory;
        ConnectionsChoice.IsChecked = initialKind == CsvExportKind.Connections;
        JobsChoice.IsChecked = initialKind == CsvExportKind.Services;
        ProcessChoice.IsChecked = initialKind == CsvExportKind.ProcessSamples;
        UsageChoice.IsChecked = initialKind == CsvExportKind.UsageTotals;
        UpdateChoice();
    }
    public ExportSelection Selection => new(UsageChoice.IsChecked == true ? CsvExportKind.UsageTotals :
        ConnectionsChoice.IsChecked == true ? CsvExportKind.Connections : JobsChoice.IsChecked == true ? CsvExportKind.Services : ProcessChoice.IsChecked == true ? CsvExportKind.ProcessSamples : CsvExportKind.ResourceHistory, RangeChoice.IsChecked == true);
    private void UpdateChoice()
    {
        TimeChoices.IsVisible = UsageChoice.IsChecked != true;
        DataNote.Text = UiText.Get(UsageChoice.IsChecked == true ?
            "Usage includes the entire session, including apps hidden by table filters." : JobsChoice.IsChecked == true ?
            "Job exports contain retained launchd inventory observations. Filters do not limit exports; not running does not mean disabled." : ConnectionsChoice.IsChecked == true ?
            "Connection exports contain addresses and process paths, without traffic counters. Filters do not limit exported observations." :
            "Exports include retained samples regardless of table filters. Choose a CSV file in the next step.");
    }
}

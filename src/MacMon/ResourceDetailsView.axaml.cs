using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.VisualTree;

namespace MacMon;

public sealed partial class ResourceDetailsView : UserControl
{
    public event Action? CloseRequested;
    public ResourceDetailsView()
    {
        InitializeComponent();
        AttachedToVisualTree += (_, _) =>
        {
            if (this.GetVisualAncestors().OfType<ToolTip>().FirstOrDefault() is { } tip)
                tip.Classes.Add("resourceDetails");
        };
        CloseDetails.Click += (_, _) => CloseRequested?.Invoke();
    }
    public IBrush? Accent { get => DetailTitle.Foreground; set => DetailTitle.Foreground = value; }
    public void Update(ResourceDetailSnapshot snapshot)
    {
        DetailTitle.Text = UiText.Get(snapshot.Heading); DetailStatus.Text = UiText.Get(snapshot.Live);
        AutomationProperties.SetHelpText(DetailStatus, UiText.Get(snapshot.Status));
        Definition.Text = UiText.Get(snapshot.Definition);
        ToolTip.SetTip(Definition, UiText.Get(snapshot.DefinitionHelp));
        AutomationProperties.SetHelpText(Definition, UiText.Get(snapshot.DefinitionHelp));
        DetailRows.ItemsSource = snapshot.Rows.Where(row => !row.IsPeak).Select(row => row with { Label = UiText.Get(row.Label), FullWidth = row.FullWidth || row.Value.Contains('\n') }).ToArray();
        DetailPeak.Text = string.Join("\n", snapshot.Rows.Where(row => row.IsPeak).Select(row => UiText.Get(row.Label) + ": " + row.Value));
        AutomationProperties.SetName(this, UiText.Get(snapshot.Title));
    }
}

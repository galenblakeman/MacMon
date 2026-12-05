using Avalonia.Controls;
using MonCore.Monitoring;

namespace MacMon;

public sealed partial class TrendsWindow : Window
{
    public TrendsWindow() : this(null) { }
    internal TrendsWindow(ResourceTrendArchiveState? state, string? notice = null, bool fahrenheit = false)
    {
        InitializeComponent();
        Trends.Update(state, notice, fahrenheit);
    }
}

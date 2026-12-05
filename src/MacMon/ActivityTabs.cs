using Avalonia;
using Avalonia.Controls;

namespace MacMon;

public sealed class ActivityTabs : TabControl
{
    protected override Type StyleKeyOverride => typeof(TabControl);
    public static readonly StyledProperty<Control?> HeaderToolsProperty =
        AvaloniaProperty.Register<ActivityTabs, Control?>(nameof(HeaderTools));
    public Control? HeaderTools { get => GetValue(HeaderToolsProperty); set => SetValue(HeaderToolsProperty, value); }
}

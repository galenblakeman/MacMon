using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace MacMon;

public enum DesktopMenuAction { Show, Hide, Full, Compact, Settings, Info, Quit }

public sealed class DesktopMenu
{
    public NativeMenu Menu { get; } = new();
    public IReadOnlyDictionary<DesktopMenuAction, NativeMenuItem> Items => _items;
    public string Status { get; set; } = "MacMon";
    private readonly NativeMenuItem _status = new("MacMon") { IsEnabled = false };
    private readonly Dictionary<DesktopMenuAction, NativeMenuItem> _items = [];
    private static readonly (DesktopMenuAction Action, string Label)[] Choices = [
        (DesktopMenuAction.Show, "Show MacMon"), (DesktopMenuAction.Hide, "Hide MacMon"),
        (DesktopMenuAction.Full, "Full view"), (DesktopMenuAction.Compact, "Compact view"),
        (DesktopMenuAction.Settings, "Preferences…"), (DesktopMenuAction.Info, "Hardware"), (DesktopMenuAction.Quit, "Quit MacMon")];
    public DesktopMenu(Action<DesktopMenuAction> execute)
    {
        Menu.Items.Add(_status); Menu.Items.Add(new NativeMenuItemSeparator());
        foreach (var (action, label) in Choices)
        {
            if (action is DesktopMenuAction.Full or DesktopMenuAction.Settings or DesktopMenuAction.Quit) Menu.Items.Add(new NativeMenuItemSeparator());
            var item = new NativeMenuItem(UiText.Get(label));
            if (action == DesktopMenuAction.Settings) item.Gesture = Avalonia.Input.KeyGesture.Parse("Meta+P");
            if (action is DesktopMenuAction.Full or DesktopMenuAction.Compact) item.ToggleType = MenuItemToggleType.Radio;
            item.Click += (_, _) => execute(action); _items.Add(action, item); Menu.Items.Add(item);
        }
    }
    public void Refresh(bool visible, bool compact, bool closing)
    {
        _status.Header = Status;
        foreach (var (action, label) in Choices) { _items[action].Header = UiText.Get(label); _items[action].IsEnabled = !closing; }
        _items[DesktopMenuAction.Hide].IsEnabled = visible && !closing;
        _items[DesktopMenuAction.Full].IsChecked = !compact;
        _items[DesktopMenuAction.Compact].IsChecked = compact;
    }
    public static bool HideOnMinimize(bool enabled, bool minimizeToMenu, bool available, WindowState state, bool closing) =>
        enabled && minimizeToMenu && available && state == WindowState.Minimized && !closing;
    public static bool HideInsteadOfClose(bool enabled, bool closeToMenu, bool available, bool programmatic,
        WindowCloseReason reason, bool closing) => enabled && closeToMenu && available && !programmatic && !closing &&
        reason == WindowCloseReason.WindowClosing;
}

internal sealed class MenuBarController : IDisposable
{
    private readonly TrayIcon _icon;
    private readonly TrayIcons _icons;
    public DesktopMenu Model { get; }
    public bool Available => _icon.NativeMenuExporter is not null;
    public MenuBarController(Application application, Action<DesktopMenuAction> execute, Action<DesktopMenu> refresh)
    {
        Model = new(execute);
        Model.Menu.NeedsUpdate += (_, _) => refresh(Model);
        using var bitmap = new RenderTargetBitmap(new PixelSize(40, 40), new Vector(192, 192));
        using (var drawing = bitmap.CreateDrawingContext())
        {
            var pen = new Pen(Brushes.Black, 2);
            drawing.DrawGeometry(null, pen, Geometry.Parse("M 2,16 A 8,8 0 1 1 18,16 M 10,12 L 15,6"));
            drawing.DrawEllipse(Brushes.Black, null, new Point(10, 12), 1.5, 1.5);
        }
        using var png = new MemoryStream(); bitmap.Save(png, PngBitmapEncoderOptions.Default); png.Position = 0;
        _icon = new TrayIcon { Icon = new WindowIcon(png), ToolTipText = "MacMon", Menu = Model.Menu, IsVisible = true };
        MacOSProperties.SetIsTemplateIcon(_icon, true);
        _icons = TrayIcon.GetIcons(application) ?? new TrayIcons();
        if (TrayIcon.GetIcons(application) is null) TrayIcon.SetIcons(application, _icons);
        _icons.Add(_icon);
    }
    public void SetStatus(string text) { Model.Status = text; _icon.ToolTipText = text; }
    public void Dispose() { _icons.Remove(_icon); _icon.Dispose(); }
}

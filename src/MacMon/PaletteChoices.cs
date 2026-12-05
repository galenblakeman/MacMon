using Avalonia.Controls;
using Avalonia.Media;

namespace MacMon;

/// <summary>WinMon's localized alphabetical groups, retaining stable palette selection IDs.</summary>
internal static class PaletteChoices
{
    internal static object[] Create(IEnumerable<NamedChartPalette>? custom = null)
    {
        var entries = (custom ?? []).OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(p => p.Id).ToArray();
        List<object> choices = [Header("Built-in palettes"),
            .. Appearance.Palettes.OrderBy(name => UiText.Get(Appearance.PaletteLabel(name)), StringComparer.CurrentCultureIgnoreCase)];
        if (entries.Length > 0)
        {
            choices.Add(Header("Custom palettes"));
            choices.AddRange(entries.Select(p => p.Selection));
        }
        return choices.ToArray();
    }

    private static ComboBoxItem Header(string label) => new()
    {
        Content = UiText.Label(label), IsEnabled = false, Focusable = false,
        FontWeight = FontWeight.SemiBold, Padding = new(6, 6)
    };
}

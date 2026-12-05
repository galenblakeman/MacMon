using Avalonia.Controls;
using Avalonia.LogicalTree;

namespace MacMon;

public sealed partial class SettingsWindow
{
    private void InitializeResponsiveFields()
    {
        // Preserve WinMon's sidebar width and compact dialog sizing. Narrow pages put field labels
        // above their controls instead of allowing the fixed label column to clip the controls.
        var fields = SettingsPanel.GetLogicalDescendants().OfType<Grid>().Where(grid =>
            grid.ColumnDefinitions.Count == 2 && grid.ColumnDefinitions[0].Width.IsAbsolute &&
            grid.ColumnDefinitions[0].Width.Value == 150).ToArray();
        bool? stacked = null;
        SettingsPanel.SizeChanged += (_, _) =>
        {
            var narrow = SettingsPanel.Bounds.Width < 440;
            if (stacked == narrow) return;
            stacked = narrow;
            foreach (var grid in fields)
            {
                grid.ColumnDefinitions = new(narrow ? "*" : "150,*");
                grid.RowDefinitions = new(narrow ? "Auto,Auto" : "Auto");
                for (var index = 0; index < grid.Children.Count; index++)
                {
                    Grid.SetColumn(grid.Children[index], narrow ? 0 : Math.Min(index, 1));
                    Grid.SetRow(grid.Children[index], narrow ? Math.Min(index, 1) : 0);
                }
            }
        };
    }
}

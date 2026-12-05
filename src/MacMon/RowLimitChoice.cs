using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Data.Converters;

namespace MacMon;

public sealed record RowLimitChoice(int Count)
{
    public override string ToString() => Count == 0 ? UiText.Get("All") : UiText.Format("Top {0}", Count);
    public static void Populate(ComboBox box)
    {
        box.ItemTemplate = new FuncDataTemplate<RowLimitChoice>((choice, _) =>
        {
            if (choice is null) return null;
            var label = UiText.Bind(choice.Count == 0 ? "All" : "Top {0}");
            label.Converter = new FuncValueConverter<string, string>(format =>
                string.Format(System.Globalization.CultureInfo.CurrentCulture, format ?? "", choice.Count));
            return new TextBlock { [!TextBlock.TextProperty] = label };
        });
        box.ItemsSource = TablePresentation.Limits.Select(count => new RowLimitChoice(count)).ToArray();
    }
}

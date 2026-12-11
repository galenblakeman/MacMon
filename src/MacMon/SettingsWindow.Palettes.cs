using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;

namespace MacMon;

public sealed partial class SettingsWindow
{
    private List<NamedChartPalette> _customPalettes = [];
    private bool _paletteBusy, _paletteClosed;
    private string _appliedPalette = "Classic";
    private static FilePickerFileType PaletteFileType => new(UiText.Get("Chart palettes")) { Patterns = ["*.json", "*.winmon-palettes"] };
    private NamedChartPalette? SelectedCustom => NamedChartPalette.Find(_customPalettes, PaletteChoice.SelectedItem as string);
    private IEnumerable<NamedChartPalette> OrderedPalettes => _customPalettes.OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(p => p.Id);

    private void InitializePaletteLibrary(MacPreferences preferences)
    {
        Closed += (_, _) => _paletteClosed = true;
        _appliedPalette = preferences.Palette;
        _customPalettes = NamedChartPalette.Normalize(preferences.CustomPalettes).ToList();
        RefreshPaletteLibrary(preferences.Palette);
        NewPalette.Click += async (_, _) => await EditPalette();
        ImportPalettes.Click += async (_, _) => await PaletteOperation(async () =>
        {
            var files = await StorageProvider.OpenFilePickerAsync(new() { Title = UiText.Get("Import palettes"), AllowMultiple = false, FileTypeFilter = [PaletteFileType] });
            if (_paletteClosed || files.Count == 0 || files[0].TryGetLocalPath() is not { } path) return;
            var imported = await Task.Run(() => ChartPaletteFile.Read(path, _customPalettes));
            if (!await ConfirmChange("Import palettes", UiText.Format("Palettes to add ({0})\n\n{1}", imported.Length, string.Join("\n", imported.Select(p => p.Name))))) return;
            ApplyImportedPalettes(imported);
        });
        ExportPalettes.Click += async (_, _) => await ExportPaletteEntries(_customPalettes.ToArray());
    }

    internal Func<string, string, Task<bool>>? ConfirmPreferenceChange { get; set; }
    private Task<bool> ConfirmChange(string title, string message) =>
        ConfirmPreferenceChange?.Invoke(title, message) ?? new ProcessDialog(title, UiText.Get(message), true, "Continue").ShowDialog<bool>(this);

    internal void ApplyImportedPalettes(IReadOnlyList<NamedChartPalette> entries)
    {
        if (_paletteClosed) return;
        if (_customPalettes.Count + entries.Count > NamedChartPalette.MaximumPalettes) throw new InvalidDataException(UiText.Get("Palette library is full."));
        var selection = PaletteChoice.SelectedItem as string ?? "Classic";
        _customPalettes.AddRange(entries); RefreshPaletteLibrary(selection);
        PaletteStatus.Text = UiText.Get("Palettes imported. Save Preferences to keep this change.");
    }

    private void RefreshPaletteLibrary(string selection)
    {
        PaletteChoice.ItemsSource = PaletteChoices.Create(_customPalettes);
        PaletteChoice.SelectedItem = Appearance.NormalizePalette(selection, _customPalettes);
        UpdatePaletteButtons(); UpdatePreview();
    }

    private void UpdatePaletteButtons()
    {
        NewPalette.IsEnabled = ImportPalettes.IsEnabled = !_paletteBusy && _customPalettes.Count < NamedChartPalette.MaximumPalettes;
        ExportPalettes.IsEnabled = !_paletteBusy && _customPalettes.Count > 0;
        PaletteRows.IsEnabled = !_paletteBusy;
    }

    private void RefreshPaletteRows(string theme, bool dark)
    {
        if (PaletteRows is null) return;
        PaletteRows.Children.Clear();
        EmptyPalettes.IsVisible = _customPalettes.Count == 0;
        foreach (var entry in OrderedPalettes)
        {
            var row = new Grid { ColumnDefinitions = new("*,Auto,Auto"), ColumnSpacing = 8, Margin = new(8) };
            var name = new StackPanel { Spacing = 3, VerticalAlignment = VerticalAlignment.Center };
            name.Children.Add(new TextBlock { Text = entry.Name, TextTrimming = TextTrimming.CharacterEllipsis });
            ToolTip.SetTip(name, entry.Name);
            var status = entry.Selection == (PaletteChoice.SelectedItem as string)
                ? UiText.Get(entry.Selection == _appliedPalette ? "In use" : "Selected for charts")
                : entry.Selection == _appliedPalette ? UiText.Get("In use") : "";
            if (status.Length > 0) name.Children.Add(new TextBlock { Text = status, Classes = { "label" }, TextWrapping = TextWrapping.Wrap });
            row.Children.Add(name);
            var preview = PalettePreview(entry.Selection, theme, dark);
            // Reuse the seven original-color swatches without duplicating the name.
            var swatches = ((Grid)preview).Children[1];
            ((Grid)preview).Children.Remove(swatches);
            Grid.SetColumn(swatches, 1); row.Children.Add(swatches);
            var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
            var edit = new Button { Content = UiText.Get("Edit…") };
            Avalonia.Automation.AutomationProperties.SetName(edit, UiText.Format("Edit palette {0}", entry.Name));
            edit.Click += async (_, _) => await EditPalette(entry);
            var more = new Button { Content = "⋯" };
            Avalonia.Automation.AutomationProperties.SetName(more, UiText.Format("Actions for palette {0}", entry.Name));
            var use = new MenuItem { Header = UiText.Get("Use for charts"), IsEnabled = entry != SelectedCustom };
            use.Click += (_, _) => PaletteChoice.SelectedItem = entry.Selection;
            var duplicate = new MenuItem { Header = UiText.Get("Duplicate…") };
            duplicate.Click += async (_, _) => await EditPalette(entry, true);
            duplicate.IsEnabled = _customPalettes.Count < NamedChartPalette.MaximumPalettes;
            var export = new MenuItem { Header = UiText.Get("Export palette…") };
            export.Click += async (_, _) => await ExportPaletteEntries([entry]);
            var delete = new MenuItem { Header = UiText.Get("Delete palette") };
            delete.Click += async (_, _) => await PaletteOperation(async () =>
            {
                var selected = entry == SelectedCustom;
                var message = selected
                    ? UiText.Format("Delete “{0}”? Charts will use Classic when you save Preferences.", entry.Name)
                    : UiText.Format("Delete “{0}” when you save Preferences?", entry.Name);
                if (!await ConfirmChange("Delete palette", message)) return;
                _customPalettes.Remove(entry);
                RefreshPaletteLibrary(selected ? "Classic" : PaletteChoice.SelectedItem as string ?? "Classic");
                PaletteStatus.Text = UiText.Get("Palette removed. Save Preferences to keep this change.");
            });
            var menu = new ContextMenu { ItemsSource = new object[] { use, duplicate, export, new Separator(), delete } };
            more.ContextMenu = menu;
            more.Click += (_, _) => menu.Open(more);
            actions.Children.Add(edit); actions.Children.Add(more); Grid.SetColumn(actions, 2); row.Children.Add(actions);
            var border = new Border { Child = row, BorderThickness = new(1), CornerRadius = new(4) };
            border.Bind(Border.BorderBrushProperty, this.GetResourceObservable("MacGridBrush"));
            PaletteRows.Children.Add(border);
        }
    }

    private async Task ExportPaletteEntries(NamedChartPalette[] entries) => await PaletteOperation(async () =>
    {
        var file = await StorageProvider.SaveFilePickerAsync(new() { Title = UiText.Get("Export palettes"), SuggestedFileName = "MacMon-palettes.json", DefaultExtension = "json", FileTypeChoices = [PaletteFileType] });
        if (_paletteClosed) return;
        await ExportPalettePath(file?.TryGetLocalPath(), entries);
    });

    internal async Task ExportPalettePath(string? path, NamedChartPalette[] entries)
    {
        if (_paletteClosed || path is null) return;
        await Task.Run(() => ChartPaletteFile.Write(path, entries));
        PaletteStatus.Text = UiText.Get("Palettes exported.");
    }

    private async Task EditPalette(NamedChartPalette? source = null, bool duplicate = false)
    {
        if (_paletteBusy) return;
        if ((source is null || duplicate) && _customPalettes.Count >= NamedChartPalette.MaximumPalettes)
        { PaletteStatus.Text = UiText.Get("Palette library is full."); return; }
        var entry = CreatePaletteDraft(source, duplicate);
        var theme = ThemeChoice.SelectedItem as string ?? "Dark";
        var dark = PreviewScope.RequestedThemeVariant != Avalonia.Styling.ThemeVariant.Light;
        await PaletteOperation(async () =>
        {
            var value = await new PaletteEditor(entry, theme, dark, _customPalettes).ShowDialog<NamedChartPalette?>(this);
            if (!_paletteClosed && value is not null) ApplyEditedPalette(value, duplicate ? null : source);
        });
    }

    internal NamedChartPalette CreatePaletteDraft(NamedChartPalette? source, bool duplicate)
    {
        var existing = duplicate ? null : source;
        var name = NamedChartPalette.UniqueName(source?.Name ?? UiText.Get("Custom palette"),
            _customPalettes.Where(p => p != existing).Select(p => p.Name).ToHashSet(StringComparer.OrdinalIgnoreCase));
        return new(existing?.Id ?? Guid.NewGuid(), name,
            source?.Colors ?? SelectedCustom?.Colors ?? WinMonAppearanceCatalog.Copy(PaletteChoice.SelectedItem as string,
                PreviewScope.RequestedThemeVariant == Avalonia.Styling.ThemeVariant.Light));
    }

    internal void ApplyEditedPalette(NamedChartPalette value, NamedChartPalette? existing)
    {
        var names = _customPalettes.Where(p => p.Id != value.Id).Select(p => p.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        value = value with { Name = NamedChartPalette.UniqueName(value.Name, names) };
        var selection = PaletteChoice.SelectedItem as string ?? "Classic";
        if (existing is null) _customPalettes.Add(value); else _customPalettes[_customPalettes.IndexOf(existing)] = value;
        RefreshPaletteLibrary(selection); PaletteStatus.Text = UiText.Get("Palette changes apply when you save Preferences.");
    }

    private async Task PaletteOperation(Func<Task> operation)
    {
        if (_paletteBusy || _paletteClosed) return; _paletteBusy = true; UpdatePaletteButtons();
        var saveEnabled = SaveSettings.IsEnabled; SaveSettings.IsEnabled = CancelSettings.IsEnabled = false;
        try { await operation(); }
        catch (OperationCanceledException) when (_paletteClosed) { }
        catch (InvalidOperationException) when (_paletteClosed) { }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or System.Text.Json.JsonException or ArgumentException)
        { PaletteStatus.Text = UiText.Format("Palette operation failed: {0}", error.Message); }
        finally { _paletteBusy = false; SaveSettings.IsEnabled = saveEnabled; CancelSettings.IsEnabled = true; UpdatePaletteButtons(); }
    }
}

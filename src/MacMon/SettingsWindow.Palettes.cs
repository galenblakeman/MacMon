using Avalonia.Controls;
using Avalonia.Platform.Storage;

namespace MacMon;

public sealed partial class SettingsWindow
{
    private List<NamedChartPalette> _customPalettes = [];
    private bool _paletteBusy, _paletteClosed;
    private static FilePickerFileType PaletteFileType => new(UiText.Get("Chart palettes")) { Patterns = ["*.json"] };
    private NamedChartPalette? SelectedCustom => NamedChartPalette.Find(_customPalettes, PaletteChoice.SelectedItem as string);
    private void InitializePaletteLibrary(MacPreferences preferences)
    {
        Closed += (_, _) => _paletteClosed = true;
        _customPalettes = NamedChartPalette.Normalize(preferences.CustomPalettes).ToList();
        RefreshPaletteLibrary(preferences.Palette);
        NewPalette.Click += async (_, _) => await EditPalette(false);
        EditPaletteButton.Click += async (_, _) => await EditPalette(true);
        DeletePalette.Click += (_, _) =>
        {
            if (SelectedCustom is not { } selected) return;
            _customPalettes.Remove(selected); RefreshPaletteLibrary("Classic");
            PaletteStatus.Text = UiText.Get("Palette removed. Save Preferences to keep this change.");
        };
        ImportPalettes.Click += async (_, _) => await PaletteOperation(async () =>
        {
            var files = await StorageProvider.OpenFilePickerAsync(new() { Title = UiText.Get("Import palettes"), AllowMultiple = false, FileTypeFilter = [PaletteFileType] });
            if (_paletteClosed || files.Count == 0 || files[0].TryGetLocalPath() is not { } path) return;
            var imported = await Task.Run(() => ChartPaletteFile.Read(path, _customPalettes));
            ApplyImportedPalettes(imported);
        });
        ExportPalettes.Click += async (_, _) => await PaletteOperation(async () =>
        {
            var entries = _customPalettes.ToArray();
            var file = await StorageProvider.SaveFilePickerAsync(new() { Title = UiText.Get("Export palettes"), SuggestedFileName = "MacMon-palettes.json", DefaultExtension = "json", FileTypeChoices = [PaletteFileType] });
            if (_paletteClosed || file?.TryGetLocalPath() is not { } path) return;
            await Task.Run(() => ChartPaletteFile.Write(path, entries)); PaletteStatus.Text = UiText.Get("Palettes exported.");
        });
    }
    internal void ApplyImportedPalettes(IReadOnlyList<NamedChartPalette> entries)
    {
        if (_paletteClosed) return;
        if (_customPalettes.Count + entries.Count > NamedChartPalette.MaximumPalettes) throw new InvalidDataException(UiText.Get("Palette library is full."));
        _customPalettes.AddRange(entries); RefreshPaletteLibrary(entries.LastOrDefault()?.Selection ?? "Classic");
        PaletteStatus.Text = UiText.Get("Palettes imported. Save Preferences to keep this change.");
    }
    private void RefreshPaletteLibrary(string selection)
    {
        PaletteChoice.ItemsSource = Appearance.Palettes.Concat(_customPalettes.Select(p => p.Selection)).ToArray();
        PaletteChoice.SelectedItem = Appearance.NormalizePalette(selection, _customPalettes); UpdatePaletteButtons(); UpdatePreview();
    }
    private void UpdatePaletteButtons()
    {
        EditPaletteButton.IsEnabled = DeletePalette.IsEnabled = !_paletteBusy && SelectedCustom is not null;
        NewPalette.IsEnabled = ImportPalettes.IsEnabled = !_paletteBusy && _customPalettes.Count < NamedChartPalette.MaximumPalettes;
        ExportPalettes.IsEnabled = !_paletteBusy && _customPalettes.Count > 0;
    }
    private async Task EditPalette(bool edit)
    {
        if (_paletteBusy) return;
        if (!edit && _customPalettes.Count >= NamedChartPalette.MaximumPalettes) { PaletteStatus.Text = UiText.Get("Palette library is full."); return; }
        var existing = edit ? SelectedCustom : null;
        if (edit && existing is null) return;
        var theme = ThemeChoice.SelectedItem as string ?? "Dark";
        var dark = PreviewScope.RequestedThemeVariant != Avalonia.Styling.ThemeVariant.Light;
        var entry = existing ?? new NamedChartPalette(Guid.NewGuid(), UiText.Get("Custom palette"), SelectedCustom?.Colors ??
            CustomChartPalette.From(WinMonAppearanceCatalog.Colors(PaletteChoice.SelectedItem as string, !dark).Append("#A18CFF").ToArray()));
        await PaletteOperation(async () =>
        {
            var value = await new PaletteEditor(entry, theme, dark).ShowDialog<NamedChartPalette?>(this);
            if (_paletteClosed || value is null) return;
            var names = _customPalettes.Where(p => p.Id != value.Id).Select(p => p.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
            value = value with { Name = NamedChartPalette.UniqueName(value.Name, names) };
            if (existing is null) _customPalettes.Add(value); else _customPalettes[_customPalettes.IndexOf(existing)] = value;
            RefreshPaletteLibrary(value.Selection); PaletteStatus.Text = UiText.Get("Palette changes apply when you save Preferences.");
        });
    }
    private async Task PaletteOperation(Func<Task> operation)
    {
        if (_paletteBusy || _paletteClosed) return; _paletteBusy = true; UpdatePaletteButtons();
        var saveEnabled = SaveSettings.IsEnabled; SaveSettings.IsEnabled = CancelSettings.IsEnabled = false;
        try { await operation(); }
        catch (OperationCanceledException) when (_paletteClosed) { /* Owner shutdown cancelled its native picker. */ }
        catch (InvalidOperationException) when (_paletteClosed) { /* Native owner was disposed while awaiting the picker. */ }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or System.Text.Json.JsonException or ArgumentException)
        { PaletteStatus.Text = UiText.Format("Palette operation failed: {0}", error.Message); }
        finally { _paletteBusy = false; SaveSettings.IsEnabled = saveEnabled; CancelSettings.IsEnabled = true; UpdatePaletteButtons(); }
    }
}

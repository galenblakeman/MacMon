using System.Text.Json;
using MacMon;
using NUnit.Framework;

namespace MonCore.MacOS.Tests;

public sealed class CustomPaletteTests
{
    internal static NamedChartPalette Palette(string name = "Studio custom") => new(Guid.NewGuid(), name,
        new("#abcdef", "#000000", "#ffffff", "#224466", "#6688aa", "#aabbcc", "#123456"));
    [Test]
    public void PreferencesRoundTripOriginalColorsNamesAndStableSelection()
    {
        var folder = Directory.CreateTempSubdirectory("macmon-palette-"); var path = Path.Combine(folder.FullName, "settings.json");
        var entry = Palette();
        try
        {
            var original = new MacPreferences { Theme = "Light", Language = "ja", Palette = entry.Selection, CustomPalettes = [entry] };
            MacPreferenceStore.Save(path, original);
            var loaded = MacPreferenceStore.Load(path, "boot");
            Assert.That(loaded.CanSave, Is.True);
            Assert.That(loaded.Preferences.Palette, Is.EqualTo(entry.Selection));
            Assert.That(loaded.Preferences.CustomPalettes.Single(), Is.EqualTo(entry with { Colors = entry.Colors.Normalize()! }));
            Assert.That(loaded.Preferences.Language, Is.EqualTo("ja"));
            Assert.That(SettingsValues.From(loaded.Preferences).ApplyTo(loaded.Preferences with { UsageLimit = 20 }, "boot").UsageLimit, Is.EqualTo(20));
        }
        finally { folder.Delete(true); }
    }
    [Test]
    public void MalformedPaletteEntriesDoNotDiscardUnrelatedSettings()
    {
        var folder = Directory.CreateTempSubdirectory("macmon-palette-invalid-"); var path = Path.Combine(folder.FullName, "settings.json");
        var valid = Palette();
        try
        {
            File.WriteAllText(path, "{\"Version\":1,\"Language\":\"ja\",\"CustomPalettes\":[{},null,{\"Id\":\"invalid\"}," + JsonSerializer.Serialize(valid) + "]}");
            var result = MacPreferenceStore.Load(path, "boot");
            Assert.That(result.Preferences.Language, Is.EqualTo("ja"));
            Assert.That(result.Preferences.CustomPalettes, Has.Length.EqualTo(1));
            Assert.That(result.CanSave, Is.True); Assert.That(result.Error, Is.Null);
        }
        finally { folder.Delete(true); }
    }
    [Test]
    public void InteroperableImportPreservesSevenOriginalColorsAndResolvesNamesWithNewIds()
    {
        var folder = Directory.CreateTempSubdirectory("macmon-palette-file-"); var path = Path.Combine(folder.FullName, "palettes.json");
        var original = Palette();
        try
        {
            ChartPaletteFile.Write(path, [original]);
            using var document = JsonDocument.Parse(File.ReadAllBytes(path));
            Assert.That(document.RootElement.GetProperty("format").GetString(), Is.EqualTo("winmon.chart-palettes"));
            var imported = ChartPaletteFile.Read(path, [original]).Single();
            Assert.That(imported.Id, Is.Not.EqualTo(original.Id)); Assert.That(imported.Name, Is.EqualTo(original.Name + " (2)"));
            Assert.That(imported.Colors, Is.EqualTo(original.Colors.Normalize()));
            var bytes = File.ReadAllBytes(path);
            Assert.Throws<InvalidDataException>(() => ChartPaletteFile.Write(path, [original with { Colors = original.Colors with { Cpu = "red" } }]));
            Assert.That(File.ReadAllBytes(path), Is.EqualTo(bytes));
            File.WriteAllText(path, "{\"format\":\"winmon.chart-palettes\",\"version\":2,\"palettes\":[]}");
            Assert.Throws<InvalidDataException>(() => ChartPaletteFile.Read(path, []));
        }
        finally { folder.Delete(true); }
    }
    [Test]
    public void LibraryNormalizesNamesAndRejectsInvalidIdsColorsAndOversizedFiles()
    {
        var original = Palette(new string('x', 62) + "😀");
        var entries = NamedChartPalette.Normalize([original, original, original with { Id = Guid.NewGuid() },
            Palette() with { Id = Guid.Empty }, Palette("\n"), Palette() with { Colors = original.Colors with { Cpu = "#1234" } }]);
        Assert.That(entries, Has.Length.EqualTo(2)); Assert.That(entries[1].Name.Length, Is.LessThanOrEqualTo(64));
        Assert.That(entries[1].Name, Does.EndWith(" (2)"));
        var file = Path.GetTempFileName();
        try { File.WriteAllBytes(file, new byte[ChartPaletteFile.MaximumBytes + 1]); Assert.Throws<InvalidDataException>(() => ChartPaletteFile.Read(file, [])); }
        finally { File.Delete(file); }
    }
    [Test]
    public void CustomColorsMeetContrastWithoutMutatingTheirOriginalChannels()
    {
        var entry = Palette(); var source = entry.Colors;
        foreach (var theme in Appearance.Themes.Where(t => t != "System"))
        {
            var dark = Appearance.Variant(theme) != Avalonia.Styling.ThemeVariant.Light;
            foreach (var text in new[] { false, true })
            {
                var colors = Appearance.Colors(entry.Selection, dark, text, theme, entry.Colors);
                var resources = new Avalonia.Controls.ResourceDictionary(); Appearance.SetThemeResources(resources, theme, dark);
                foreach (var color in colors.All)
                foreach (var key in text ? new[] { "MacWindowBrush", "MacPlotBrush" } : new[] { "MacPlotBrush" })
                    Assert.That(Appearance.Contrast(color, ((Avalonia.Media.SolidColorBrush)resources[key]!).Color), Is.GreaterThanOrEqualTo(text && key == "MacWindowBrush" ? 4.75 : 3.5));
            }
        }
        Assert.That(entry.Colors, Is.SameAs(source));
    }
}

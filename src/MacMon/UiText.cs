using System.ComponentModel;
using System.Globalization;
using System.Text.Json;
using Avalonia.Data;
using Avalonia.Markup.Xaml;

namespace MacMon;

public sealed record LanguageChoice(string Id, string Label) { public override string ToString() => Label; }

public static class UiText
{
    private static readonly CultureInfo SystemCulture = CultureInfo.CurrentUICulture;
    // Avalonia observes binding sources weakly. Retain one source per resource key so
    // labels created before a collection still refresh after a language change.
    private static readonly Dictionary<string, LocalizedValue> Values = [];
    private static readonly Dictionary<string, string> English = LoadCatalog("en");
    private static readonly IReadOnlyDictionary<string, Dictionary<string, string>> Catalogs =
        new Dictionary<string, Dictionary<string, string>>(StringComparer.Ordinal)
        { ["en"] = English, ["es"] = LoadCatalog("es"), ["de"] = LoadCatalog("de"), ["fr"] = LoadCatalog("fr"), ["ja"] = LoadCatalog("ja"), ["ko"] = LoadCatalog("ko"), ["pl"] = LoadCatalog("pl"), ["pt-BR"] = LoadCatalog("pt-BR"), ["ru"] = LoadCatalog("ru"), ["zh-Hans"] = LoadCatalog("zh-Hans") };
    public static IReadOnlyList<LanguageChoice> Languages { get; } =
        [new("System", "System language"), new("en", "English"), new("es", "Español"), new("de", "Deutsch"), new("fr", "Français"), new("ja", "日本語"), new("ko", "한국어"), new("pl", "Polski"), new("pt-BR", "Português (Brasil)"), new("ru", "Русский"), new("zh-Hans", "简体中文")];
    public static string Language { get; private set; } = "System";
    private static string EffectiveLanguage = ResolveLanguage("System", SystemCulture);
    public static string NormalizeLanguage(string? language) =>
        Languages.FirstOrDefault(choice => choice.Id != "System" && string.Equals(choice.Id, language, StringComparison.OrdinalIgnoreCase))?.Id ?? "System";
    internal static string ResolveLanguage(string? language, CultureInfo systemCulture)
    {
        var normalized = NormalizeLanguage(language);
        if (normalized != "System") return normalized;
        // Parent cultures resolve de-AT/de-CH to de without confusing a future script-specific catalog.
        for (var culture = systemCulture; culture.Name.Length > 0; culture = culture.Parent)
            if (Catalogs.ContainsKey(culture.Name)) return culture.Name;
        return "en";
    }
    public static string Get(string english) => Catalogs[EffectiveLanguage].TryGetValue(english, out var value)
        ? value : English.GetValueOrDefault(english, english);
    public static string Format(string english, params object?[] args) => string.Format(CultureInfo.CurrentCulture, Get(english), args);
    public static string Interpolate(FormattableString text) => Format(text.Format, text.GetArguments());
    public static void Apply(string language)
    {
        Language = NormalizeLanguage(language);
        EffectiveLanguage = ResolveLanguage(Language, SystemCulture);
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(EffectiveLanguage);
        CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.CurrentUICulture;
        foreach (var value in Values.Values.ToArray()) value.Refresh();
    }
    public static Binding Bind(string english)
    {
        if (!Values.TryGetValue(english, out var value)) Values.Add(english, value = new(english));
        return new(nameof(LocalizedValue.Value)) { Source = value };
    }
    public static Avalonia.Controls.TextBlock Label(string english) => new() { [!Avalonia.Controls.TextBlock.TextProperty] = Bind(english) };
    private static Dictionary<string, string> LoadCatalog(string language)
    {
        using var stream = typeof(UiText).Assembly.GetManifestResourceStream($"MacMon.Localization.{language}.json");
        return stream is null ? [] : JsonSerializer.Deserialize<Dictionary<string, string>>(stream) ?? [];
    }
    public sealed class LocalizedValue(string english) : INotifyPropertyChanged
    {
        public string Value => Get(english);
        public event PropertyChangedEventHandler? PropertyChanged;
        internal void Refresh() => PropertyChanged?.Invoke(this, new(nameof(Value)));
    }
}

public sealed class LocExtension(string text) : MarkupExtension
{
    public override object ProvideValue(IServiceProvider serviceProvider) => UiText.Bind(text);
}

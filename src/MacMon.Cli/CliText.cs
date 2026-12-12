using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace MacMon.Cli;

/// <summary>Terminal localization shares the product catalogs without referencing the GUI assembly.</summary>
internal static class CliText
{
    private static readonly Dictionary<string, Dictionary<string, string>> Catalogs = new(StringComparer.OrdinalIgnoreCase);
    private static bool _initialized;
    internal static readonly string[] Languages = ["en", "es", "de", "fr", "ja", "ko", "pl", "pt-BR", "ru", "zh-Hans"];
    internal static string Language { get; private set; } = "en";
    internal static void Apply(string? language)
    {
        var culture = language is null or "System" ? CultureInfo.CurrentUICulture : CultureInfo.GetCultureInfo(language);
        var selected = "en";
        for (var item = culture; item.Name.Length > 0; item = item.Parent)
            if (Languages.Contains(item.Name, StringComparer.OrdinalIgnoreCase)) { selected = Languages.First(x => x.Equals(item.Name, StringComparison.OrdinalIgnoreCase)); break; }
        Language = selected;
        if (language is not null and not "System" && selected == "en" && !culture.TwoLetterISOLanguageName.Equals("en", StringComparison.Ordinal))
            throw new ArgumentException("Unsupported language. Use en, es, de, fr, ja, ko, pl, pt-BR, ru or zh-Hans.");
        CultureInfo.CurrentUICulture = culture;
        if (language is not null and not "System") CultureInfo.CurrentCulture = culture;
        _initialized = true;
    }

    private static void LoadCatalog(string selected)
    {
        if (Catalogs.ContainsKey(selected)) return;
        using var stream = typeof(CliText).Assembly.GetManifestResourceStream($"MacMon.Cli.Localization.{selected}.json");
        Catalogs[selected] = stream is null ? [] : ReadCatalog(stream);
        using var terminal = typeof(CliText).Assembly.GetManifestResourceStream($"MacMon.Cli.TerminalLocalization.{selected}.json");
        if (terminal is not null) foreach (var pair in ReadCatalog(terminal)) Catalogs[selected][pair.Key] = pair.Value;
    }
    private static Dictionary<string, string> ReadCatalog(Stream stream)
    {
        using var document = JsonDocument.Parse(stream);
        var catalog = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var entry in document.RootElement.EnumerateObject()) catalog[entry.Name] = entry.Value.GetString()!;
        return catalog;
    }
    internal static string Get(string text)
    {
        if (!_initialized) Apply(null);
        // Help and protocol-only invocations need no catalog until a label is requested.
        LoadCatalog(Language);
        return Catalogs[Language].GetValueOrDefault(text, text);
    }
    internal static string Translate(string text)
    {
        if (Language == "en" && CultureInfo.CurrentUICulture.TwoLetterISOLanguageName != "en") Apply(null);
        if (Language == "en") return text;
        var exact = Get(text);
        if (exact != text) return exact;
        if (text.Contains(" · ", StringComparison.Ordinal)) return string.Join(" · ", text.Split(" · ").Select(Translate));
        // Only controlled UI labels are translated; row values and protocol identifiers bypass this path.
        return Regex.Replace(text, @"\b(?:pinned only|more columns|full details|specification details|not observed|unavailable|incomplete|endpoints|included|omitted|Observed|Pins|Processes|Connections|Hardware|Memory|Network|Traffic|History|Settings|Search|Filter|Sort|Top|All|CPU|GPU|Disk|Jobs|Usage|Name|State|Threads|Workers|Running|Paused|Live|Help|Details|Refresh|Unavailable|Enabled|Disabled|Individual|Grouped|Resident|Received|Sent|rows|fixed|grouped|individual|pins|group|apps|workers|views|sort|search|top|help|quit|refresh|details|scroll|pan|back|apply|cancel|history|on|off)\b|live/pause", match => Get(match.Value));
    }
    private static readonly Dictionary<string, string> SortLabelLabels = new(StringComparer.Ordinal)
    {
        ["cpu"] = "CPU",
        ["memory"] = "Memory",
        ["io"] = "I/O",
        ["threads"] = "Threads",
        ["name"] = "Name",
        ["pid"] = "PID",
        ["receive"] = "RX/s",
        ["send"] = "TX/s",
        ["tcp"] = "TCP",
        ["udp"] = "UDP",
        ["received"] = "Received",
        ["sent"] = "Sent",
        ["cpu-time"] = "CPU time",
        ["processes"] = "Processes",
        ["last-active"] = "Last active",
    };
    internal static string SortLabel(string sort) => Get(SortLabelLabels.GetValueOrDefault(sort, sort));
    internal static string DetailLine(string line)
    {
        // OS values, names and paths after a label are never translated as UI words.
        var exact = Get(line); if (exact != line) return exact;
        var colon = line.IndexOf(':');
        return colon > 0 ? Get(line[..colon]) + line[colon..] : Get(line);

    }
    internal static string[] Initialize(string[] args)
    {
        var result = new List<string>(); string? language = null;
        for (var i = 0; i < args.Length; i++)
        {
            if (args[i] == "--language") { if (++i >= args.Length) throw new ArgumentException("--language requires a value."); language = args[i]; }
            else if (args[i].StartsWith("--language=", StringComparison.Ordinal)) language = args[i][11..];
            else result.Add(args[i]);
        }
        Apply(language); return result.ToArray();
    }
}

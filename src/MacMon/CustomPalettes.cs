using System.Text.Json;
using System.Text.Json.Serialization;

namespace MacMon;

/// <summary>Original colors, in the interoperable WinMon palette order; rendering adjusts contrast separately.</summary>
public sealed record CustomChartPalette(string Cpu, string Memory, string Disk, string Network, string Gpu, string SecondDisk, string Temperature)
{
    internal string[] Resources => [Cpu, Memory, Disk, Network, Gpu, SecondDisk];
    internal static bool IsHex(string? value) => value is { Length: 7 } && value[0] == '#' && value.AsSpan(1).IndexOfAnyExcept("0123456789abcdefABCDEF") < 0;
    internal CustomChartPalette? Normalize() => Resources.Append(Temperature).All(IsHex)
        ? From(Resources.Append(Temperature).Select(v => v.ToUpperInvariant()).ToArray()) : null;
    internal static CustomChartPalette From(IReadOnlyList<string> colors) => new(colors[0], colors[1], colors[2], colors[3], colors[4], colors[5], colors[6]);
}

public sealed record NamedChartPalette(Guid Id, string Name, CustomChartPalette Colors)
{
    internal const int MaximumPalettes = 256;
    internal string Selection => $"custom:{Id:D}";
    internal static string? NormalizeName(string? name) => name?.Trim() is { Length: > 0 and <= 64 } trimmed && !trimmed.Any(char.IsControl) ? trimmed : null;
    internal static string UniqueName(string name, HashSet<string> names)
    {
        var candidate = name;
        for (var suffixNumber = 2; !names.Add(candidate); suffixNumber++)
        {
            var suffix = FormattableString.Invariant($" ({suffixNumber})");
            var length = Math.Min(name.Length, 64 - suffix.Length);
            if (char.IsHighSurrogate(name[length - 1])) length--;
            candidate = name[..length].TrimEnd() + suffix;
        }
        return candidate;
    }
    internal static NamedChartPalette? Find(IEnumerable<NamedChartPalette>? entries, string? selection) =>
        entries?.FirstOrDefault(e => e is not null && string.Equals(e.Selection, selection, StringComparison.OrdinalIgnoreCase));
    internal static NamedChartPalette[] Normalize(IEnumerable<NamedChartPalette>? source)
    {
        var result = new List<NamedChartPalette>(); var ids = new HashSet<Guid>(); var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in source ?? [])
        {
            if (result.Count == MaximumPalettes) break;
            if (entry is null || entry.Id == Guid.Empty || NormalizeName(entry.Name) is not { } name ||
                entry.Colors?.Normalize() is not { } colors || !ids.Add(entry.Id)) continue;
            result.Add(entry with { Name = UniqueName(name, names), Colors = colors });
        }
        return result.ToArray();
    }
}

/// <summary>A malformed palette entry cannot discard unrelated desktop preferences.</summary>
internal sealed class PaletteCollectionConverter : JsonConverter<NamedChartPalette[]>
{
    public override NamedChartPalette[] Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        using var value = JsonDocument.ParseValue(ref reader);
        if (value.RootElement.ValueKind != JsonValueKind.Array) return [];
        var result = new List<NamedChartPalette>();
        foreach (var item in value.RootElement.EnumerateArray())
        {
            if (result.Count == NamedChartPalette.MaximumPalettes) break;
            try { if (item.Deserialize<NamedChartPalette>(options) is { } entry) result.Add(entry); }
            catch (JsonException) { /* Isolate this entry, preserving other preferences. */ }
        }
        return NamedChartPalette.Normalize(result);
    }
    public override void Write(Utf8JsonWriter writer, NamedChartPalette[] value, JsonSerializerOptions options) => JsonSerializer.Serialize(writer, (IReadOnlyList<NamedChartPalette>)value, options);
}

internal static class ChartPaletteFile
{
    internal const int MaximumBytes = 1024 * 1024;
    private const string Format = "winmon.chart-palettes";
    private sealed record Entry(string? Name, CustomChartPalette? Colors);
    private sealed record Document(string? Format, int Version, Entry?[]? Palettes);
    private static readonly JsonSerializerOptions Options = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, WriteIndented = true };
    internal static NamedChartPalette[] Read(string path, IReadOnlyList<NamedChartPalette> existing)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (stream.Length > MaximumBytes) throw new InvalidDataException(UiText.Get("Palette file exceeds the 1 MiB limit."));
        var bytes = new byte[stream.Length]; stream.ReadExactly(bytes);
        if (stream.ReadByte() != -1) throw new InvalidDataException(UiText.Get("Invalid palette file."));
        ReadOnlySpan<byte> json = bytes;
        if (json.StartsWith("\uFEFF"u8)) json = json[3..];
        var document = JsonSerializer.Deserialize<Document>(json, Options);
        if (document?.Format != Format || document.Version != 1 || document.Palettes is not { Length: > 0 and <= NamedChartPalette.MaximumPalettes } entries ||
            existing.Count + entries.Length > NamedChartPalette.MaximumPalettes) throw new InvalidDataException(UiText.Get("Invalid or unsupported palette file."));
        return ReadEntries(entries, existing);
    }
    internal static void Write(string path, IReadOnlyList<NamedChartPalette> entries)
    {
        if (entries.Count == 0 || entries.Count > NamedChartPalette.MaximumPalettes || NamedChartPalette.Normalize(entries).Length != entries.Count ||
            entries.Select(p => p.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count() != entries.Count)
            throw new InvalidDataException(UiText.Get("Invalid palette name or color."));
        var bytes = JsonSerializer.SerializeToUtf8Bytes(new Document(Format, 1, entries.Select(e => new Entry(e.Name, e.Colors)).ToArray()), Options);
        if (bytes.Length > MaximumBytes) throw new InvalidDataException(UiText.Get("Palette file exceeds the 1 MiB limit."));
        var temporary = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path))!, "." + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            { stream.Write(bytes); stream.Flush(true); }
            File.Move(temporary, path, true);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }
    private static NamedChartPalette[] ReadEntries(Entry?[] entries, IReadOnlyList<NamedChartPalette> existing)
    {
        var names = existing.Select(p => p.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var result = new List<NamedChartPalette>();
        foreach (var entry in entries)
        {
            if (NamedChartPalette.NormalizeName(entry?.Name) is not { } name || entry?.Colors?.Normalize() is not { } colors)
                throw new InvalidDataException(UiText.Get("Invalid palette name or color."));
            result.Add(new(Guid.NewGuid(), NamedChartPalette.UniqueName(name, names), colors));
        }
        return result.ToArray();
    }
}

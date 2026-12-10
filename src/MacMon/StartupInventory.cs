using System.Runtime.InteropServices;
using System.Text.Json;

namespace MacMon;

public sealed record StartupItem(string Name, string Label, string Kind, string Scope, string State,
    string Trigger, string Path, string Target)
{
    public override string ToString() => $"{DisplayName}, {DisplayKind}, {DisplayScope}, {DisplayState}, {DisplayTrigger}";
    public string DisplayName => string.IsNullOrWhiteSpace(Name) ? string.IsNullOrWhiteSpace(Label) ? UiText.Get("Login item") : Label : Name;
    public string DisplayKind => UiText.Get(Kind);
    public string DisplayScope => UiText.Get(Scope);
    public string DisplayState => UiText.Get(State);
    public string DisplayTrigger => UiText.Get(Trigger);
    public bool IsApple => Path.StartsWith("/System/Library/", StringComparison.Ordinal) || Label.StartsWith("com.apple.", StringComparison.Ordinal);
    public string Location => string.IsNullOrEmpty(Path) ? Target : Path;
    public string Details => string.Join("\n", new[]
    {
        UiText.Get("Name") + ": " + DisplayName, UiText.Get("Label") + ": " + Label,
        UiText.Get("Type") + ": " + DisplayKind, UiText.Get("Scope") + ": " + DisplayScope,
        UiText.Get("Configuration") + ": " + DisplayState, UiText.Get("Trigger") + ": " + DisplayTrigger,
        UiText.Get("Location") + ": " + Path, UiText.Format("Executable: {0}", Target)
    });
}

public sealed record StartupSnapshot(StartupItem[] Items, string[] Warnings, DateTimeOffset ObservedAt, string? Error = null);

public static class StartupInventory
{
    public static StartupSnapshot Read()
    {
        if (!OperatingSystem.IsMacOS()) return new([], [], DateTimeOffset.Now, "Startup inventory requires macOS.");
        nint pointer = 0;
        try
        {
            pointer = ReadNative();
            if (pointer == 0) return new([], [], DateTimeOffset.Now, "Startup inventory unavailable.");
            return Parse(Marshal.PtrToStringUTF8(pointer) ?? "");
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException or JsonException or InvalidDataException)
        { return new([], [], DateTimeOffset.Now, "Startup inventory unavailable."); }
        finally { if (pointer != 0) FreeNative(pointer); }
    }

    public static StartupSnapshot Parse(string json)
    {
        if (json.Length > 16_777_216) throw new InvalidDataException("Startup inventory exceeded its bounds.");
        var data = JsonSerializer.Deserialize<Payload>(json) ?? throw new InvalidDataException("Missing startup inventory.");
        if (data.Items is null || data.Warnings is null || data.Items.Length > 10000 || data.Items.Any(item => item is null ||
            item.Name is null || item.Label is null || item.Kind is null || item.Scope is null || item.State is null ||
            item.Trigger is null || item.Path is null || item.Target is null))
            throw new InvalidDataException("Incomplete startup inventory.");
        return new(data.Items, data.Warnings, DateTimeOffset.Now);
    }
    private sealed record Payload(StartupItem[] Items, string[] Warnings);

    public static StartupItem[] Filter(StartupSnapshot? snapshot, string query, int kind, bool apple, int sort, bool ascending, int limit)
    {
        IEnumerable<StartupItem> rows = snapshot?.Items ?? [];
        if (!apple) rows = rows.Where(item => !item.IsApple);
        if (kind > 0) rows = rows.Where(item => item.Kind == (kind switch { 1 => "Login item", 2 => "Launch agent", _ => "Launch daemon" }));
        if (!string.IsNullOrWhiteSpace(query)) rows = rows.Where(item => new[] { item.Name, item.Label, item.Kind, item.Scope, item.Path, item.Target }
            .Any(text => text.Contains(query.Trim(), StringComparison.OrdinalIgnoreCase)));
        Func<StartupItem, string> key = sort switch { 1 => item => item.DisplayKind, 2 => item => item.DisplayScope,
            3 => item => item.DisplayState, _ => item => item.DisplayName };
        var ordered = ascending ? rows.OrderBy(key, StringComparer.CurrentCultureIgnoreCase) : rows.OrderByDescending(key, StringComparer.CurrentCultureIgnoreCase);
        rows = ordered.ThenBy(item => item.Path, StringComparer.Ordinal).ThenBy(item => item.Label, StringComparer.Ordinal);
        return (limit > 0 ? rows.Take(limit) : rows).ToArray();
    }
    [DllImport("MacMonIntegration", EntryPoint = "macmon_startup_inventory")] private static extern nint ReadNative();
    [DllImport("MacMonIntegration", EntryPoint = "macmon_free_startup_inventory")] private static extern void FreeNative(nint pointer);
}

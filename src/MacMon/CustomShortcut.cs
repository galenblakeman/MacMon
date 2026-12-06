using Avalonia.Input;
using System.Globalization;
using System.Text;

namespace MacMon;

/// <summary>Persist physical macOS key codes and Carbon modifiers; never accept bare typing keys.</summary>
public static class CustomShortcut
{
    private static readonly (Key Key, uint Code, string Label)[] Keys =
    [
        (Key.A,0,"A"),(Key.S,1,"S"),(Key.D,2,"D"),(Key.F,3,"F"),(Key.H,4,"H"),(Key.G,5,"G"),
        (Key.Z,6,"Z"),(Key.X,7,"X"),(Key.C,8,"C"),(Key.V,9,"V"),(Key.B,11,"B"),(Key.Q,12,"Q"),
        (Key.W,13,"W"),(Key.E,14,"E"),(Key.R,15,"R"),(Key.Y,16,"Y"),(Key.T,17,"T"),
        (Key.D1,18,"1"),(Key.D2,19,"2"),(Key.D3,20,"3"),(Key.D4,21,"4"),(Key.D6,22,"6"),(Key.D5,23,"5"),
        (Key.D9,25,"9"),(Key.D7,26,"7"),(Key.D8,28,"8"),(Key.D0,29,"0"),
        (Key.O,31,"O"),(Key.U,32,"U"),(Key.I,34,"I"),(Key.P,35,"P"),(Key.L,37,"L"),
        (Key.J,38,"J"),(Key.K,40,"K"),(Key.N,45,"N"),(Key.M,46,"M"),(Key.Space,49,"Space"),
        (Key.F1,122,"F1"),(Key.F2,120,"F2"),(Key.F3,99,"F3"),(Key.F4,118,"F4"),
        (Key.F5,96,"F5"),(Key.F6,97,"F6"),(Key.F7,98,"F7"),(Key.F8,100,"F8"),
        (Key.F9,101,"F9"),(Key.F10,109,"F10"),(Key.F11,103,"F11"),(Key.F12,111,"F12"),
        (Key.Left,123,"←"),(Key.Right,124,"→"),(Key.Down,125,"↓"),(Key.Up,126,"↑")
    ];
    public static ShortcutChoice? FromEvent(KeyEventArgs args)
    {
        var name = args.PhysicalKey.ToString();
        if (name.StartsWith("Digit", StringComparison.Ordinal)) name = "D" + name[5..];
        var key = Enum.TryParse<Key>(name, out var physical) && Keys.Any(k => k.Key == physical) ? physical : args.Key;
        var choice = FromKey(key, args.KeyModifiers);
        // Logical keys keep the layout's letter even when Control turns KeySymbol into a control character.
        var symbol = Keys.FirstOrDefault(k => k.Key == args.Key).Label ?? args.KeySymbol;
        if (choice is null || string.IsNullOrEmpty(symbol) || symbol.Length > 8 || symbol.Any(char.IsControl) || string.IsNullOrWhiteSpace(symbol)) return choice;
        return Parse(choice.Id + ":" + Convert.ToBase64String(Encoding.UTF8.GetBytes(symbol.ToUpperInvariant())));
    }
    public static ShortcutChoice? FromKey(Key key, KeyModifiers modifiers)
    {
        var match = Keys.FirstOrDefault(k => k.Key == key);
        if (match.Label is null) return null;
        uint native = (modifiers.HasFlag(KeyModifiers.Control) ? 4096u : 0) |
            (modifiers.HasFlag(KeyModifiers.Alt) ? 2048u : 0) | (modifiers.HasFlag(KeyModifiers.Shift) ? 512u : 0) |
            (modifiers.HasFlag(KeyModifiers.Meta) ? 256u : 0);
        return Parse($"Custom:{match.Code}:{native}");
    }
    public static ShortcutChoice? Parse(string? id)
    {
        var parts = id?.Split(':');
        if (parts is null || parts.Length is < 3 or > 4 || parts[0] != "Custom") return null;
        if (!TryNative(parts, out var code, out var flags)) return null;
        var key = Keys.FirstOrDefault(k => k.Code == code);
        if (key.Label is null) return null;
        var keyLabel = parts.Length == 4 ? DecodeLabel(parts[3]) : key.Label;
        if (keyLabel is null) return null;
        var label = ModifierLabel(flags) + keyLabel;
        return new($"Custom:{code}:{flags}" + (parts.Length == 4 ? ":" + Convert.ToBase64String(Encoding.UTF8.GetBytes(keyLabel)) : ""), label, code, flags);
    }

    private static bool TryNative(string[] parts, out uint code, out uint flags)
    {
        flags = 0;
        return uint.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out code) &&
            uint.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out flags) &&
            (flags & ~(4096u | 2048u | 512u | 256u)) == 0 && (flags & (4096u | 256u)) != 0;
    }
    private static string? DecodeLabel(string encoded)
    {
        if (encoded.Length > 48) return null;
        string label;
        try { label = new UTF8Encoding(false, true).GetString(Convert.FromBase64String(encoded)); }
        catch (Exception error) when (error is FormatException or DecoderFallbackException) { return null; }
        return label.Length is 0 or > 8 || label.Any(char.IsControl) || string.IsNullOrWhiteSpace(label) ? null : label;
    }
    private static string ModifierLabel(uint flags) =>
        ((flags & 4096) != 0 ? "⌃" : "") + ((flags & 2048) != 0 ? "⌥" : "") +
        ((flags & 512) != 0 ? "⇧" : "") + ((flags & 256) != 0 ? "⌘" : "");
}

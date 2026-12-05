namespace MacMon;

/// <summary>Binary memory and decimal I/O units, chosen independently for each reading.</summary>
public static class TableUnits
{
    private static readonly string[] MemoryUnits = ["B", "KiB", "MiB", "GiB", "TiB", "PiB", "EiB"];
    private static readonly string[] IoUnits = ["B", "KB", "MB", "GB", "TB", "PB", "EB"];
    public static string Memory(double? bytes) => Format(bytes, false, 1024, MemoryUnits);
    public static string IoRate(double? bytes) => Format(bytes, true, 1000, IoUnits);
    public static string IoTotal(double? bytes) => Format(bytes, false, 1000, IoUnits);

    private static string Format(double? bytes, bool perSecond, int scale, string[] units)
    {
        if (bytes is not { } value || !double.IsFinite(value) || value < 0) return "—";
        var (divisor, unit) = SelectUnit(value, scale, units);
        return $"{value / divisor:F1} {unit}{(perSecond ? "/s" : "")}";
    }

    /// <summary>A common memory scale for a chart and its labels, selected from the visible peak.</summary>
    internal static (double Divisor, string Unit) MemoryScale(double maximum) =>
        SelectUnit(double.IsFinite(maximum) && maximum >= 0 ? maximum : 0, 1024, MemoryUnits);

    private static (double Divisor, string Unit) SelectUnit(double value, int scale, string[] units)
    {
        var divisor = 1d;
        var unit = 0;
        while (unit < units.Length - 1 && value >= scale) { value /= scale; divisor *= scale; unit++; }
        // Promote rounded values at the next unit boundary.
        if (unit < units.Length - 1 && Math.Round(value, 1) >= scale)
        { divisor *= scale; unit++; }
        return (divisor, units[unit]);
    }
}

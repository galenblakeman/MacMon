using System.Globalization;
using System.Reflection;
using System.Text.RegularExpressions;
using MonCore.Monitoring;
using MonCore.Terminal;
using Spectre.Console;
using Spectre.Console.Rendering;

namespace MacMon.Cli;

internal static class TerminalAppearance
{
    internal static readonly Color[] Resources = [new(0xFD, 0x6C, 0x0F), new(0x11, 0x95, 0xFD), new(0xFC, 0xEA, 0x1D), new(0xDC, 0x77, 0xFB), new(0x00, 0xF2, 0xC3)];
    internal static readonly Style Accent = new(new Color(0x87, 0x95, 0xA5), decoration: Decoration.Bold);
    internal static readonly Style Selected = new(new Color(0xE6, 0xED, 0xF3), new Color(0x26, 0x4F, 0x78), Decoration.Bold);
    internal static readonly Style Key = new(new Color(0x00, 0xD8, 0xDB));
    internal static readonly Style Live = new(new Color(0x3F, 0xB9, 0x50));
    internal static readonly Style Warning = new(new Color(0xD2, 0x99, 0x22));
    internal static readonly Style Error = new(new Color(0xFF, 0x7B, 0x72));
    internal static readonly string Version = typeof(TerminalAppearance).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion?.Split('+')[0] ?? "";
    internal static Text Line(string value, int width, Style? style = null) => new(TerminalText.Fit(CliText.Translate(value), Math.Max(1, width)), style);
    internal static Text LiteralLine(string value, int width, Style? style = null) => new(TerminalText.Fit(value, Math.Max(1, width)), style);
    internal static IRenderable Keys(string text, int width)
    {
        var translated = CliText.Translate(text);
        var capped = Regex.Replace(translated, @"(?<![\w\[])(?:F1–F5|F[1-5]|1–6|Enter|Space|Esc|Tab|Shift\+Tab|Ctrl\+C|Alt\+←/→|PgUp/PgDn|[AGBNPQRSTWOU?/])(?=\s|:|$)", match => match.Value == "/" && translated[..match.Index].EndsWith("[ ", StringComparison.Ordinal) && translated[(match.Index + match.Length)..].StartsWith(" ]", StringComparison.Ordinal) ? match.Value : "[" + match.Value + "]");
        var value = TerminalText.Fit(capped, width);
        var result = new Paragraph(); var offset = 0;
        foreach (Match match in Regex.Matches(value, @"\[(?:✓|x| |F1–F5|F[1-5]|1–6|Enter|Space|Esc|Tab|Shift\+Tab|Ctrl\+C|Alt\+←/→|PgUp/PgDn|[AGBNPQRSTWOU?/])\]"))
        {
            result.Append(value[offset..match.Index]);
            result.Append(match.Value, match.Value is "[✓]" or "[x]" ? Live : Key);
            offset = match.Index + match.Length;
        }
        return result.Append(value[offset..]);
    }
    internal static void AppendHeading(Paragraph paragraph, string label, int width, bool right, bool active)
    {
        var text = Fit(label, width, right); var key = Regex.Match(text, @"(?<!\w)[1-6](?= )");
        var style = active ? Accent : Style.Plain;
        if (!key.Success) { paragraph.Append(text, style); return; }
        paragraph.Append(text[..key.Index], style).Append(key.Value, Key).Append(text[(key.Index + key.Length)..], style);
    }

    internal static Style ReportStyle(string note) => Regex.IsMatch(note, @"(?i)failed|failure|corrupt") ? Error :
        Regex.IsMatch(note, @"(?i)\bstale\b|partial|incomplete: True|limited: True|unavailable(?!\s*—)|not observed|truncated|coverage.*partial") ? Warning : Style.Plain;

    internal static IRenderable ColoredLine(int width, params (string Text, Style Style)[] parts)
    {
        var line = new Paragraph(); var remaining = width;
        foreach (var (text, style) in parts)
        {
            if (remaining <= 0) break;
            var fitted = TerminalText.Fit(text, remaining); line.Append(fitted, style); remaining -= new Segment(fitted).CellCount();
        }
        return line;
    }
    internal static string Fit(string value, int width, bool right = false)
    {
        var text = TerminalText.Fit(value, width);
        var padding = new string(' ', Math.Max(0, width - new Segment(text).CellCount()));
        return right ? padding + text : text + padding;
    }
    internal static string Pan(string value, int cells)
    {
        var elements = StringInfo.GetTextElementEnumerator(value); var offset = 0;
        while (cells > 0 && elements.MoveNext())
        { var element = elements.GetTextElement(); cells -= new Segment(element).CellCount(); offset = elements.ElementIndex + element.Length; }
        return value[offset..];
    }
    internal static string Raw(double? value) => value is { } n && double.IsFinite(n) ? n.ToString("0.##", CultureInfo.InvariantCulture) : "—";
    internal static string Number(double? value) => value is { } n && double.IsFinite(n) ? n.ToString("0.#", CultureInfo.CurrentCulture) : "—";
    internal static string Bytes(double? value, bool binary = true)
    {
        if (value is not { } number || !double.IsFinite(number)) return "—";
        string[] units = binary ? ["B", "KiB", "MiB", "GiB", "TiB"] : ["B", "KB", "MB", "GB", "TB"];
        var divisor = binary ? 1024 : 1000; var unit = 0;
        while (Math.Abs(number) >= divisor && unit < units.Length - 1) { number /= divisor; unit++; }
        return number.ToString("0.#", CultureInfo.CurrentCulture) + " " + units[unit];
    }
    internal static string Rate(double? value) => value is null ? "—" : Bytes(value, false) + "/s";
    private static readonly HashSet<string> RateColumns = new(StringComparer.Ordinal) { "RX B/s", "TX B/s" };
    private static readonly HashSet<string> ByteColumns = new(StringComparer.Ordinal) { "Received B", "Sent B" };
    private static readonly HashSet<string> CountColumns = new(StringComparer.Ordinal) { "Threads", "Workers", "Lifetimes", "Members", "Running", "TCP", "UDP" };
    private static readonly HashSet<string> TextColumns = new(StringComparer.Ordinal) { "Name", "Label", "Protocol", "State", "Local", "Remote", "Specification", "Value", "Status", "Metric", "Unit" };

    internal static string Value(string column, string value)
    {
        if (column == "State") return CliText.Get(value);
        if (!double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number)) return value;
        if (column.Contains("ticks", StringComparison.Ordinal)) return (number / TimeSpan.TicksPerSecond).ToString("0.#", CultureInfo.CurrentCulture) + " s";
        if (column.Contains("bytes/s", StringComparison.Ordinal) || RateColumns.Contains(column)) return Rate(number);
        if (column.Contains("bytes", StringComparison.OrdinalIgnoreCase) || ByteColumns.Contains(column)) return Bytes(number, column.StartsWith("Resident", StringComparison.Ordinal) || column == "Memory bytes");
        if (CountColumns.Contains(column)) return number.ToString("N0", CultureInfo.CurrentCulture);
        if (column.Contains("CPU", StringComparison.Ordinal) || column == "Share %") return Number(number);
        return value;
    }

    internal static void RenderReport(TerminalTable report, TextWriter output, bool noColor)
    {
        var redirected = Console.IsOutputRedirected || !ReferenceEquals(output, Console.Out);
        var console = AnsiConsole.Create(new AnsiConsoleSettings
        {
            Out = new AnsiConsoleOutput(output),
            Ansi = redirected ? AnsiSupport.No : AnsiSupport.Detect,
            ColorSystem = noColor || Environment.GetEnvironmentVariable("NO_COLOR") is not null ? ColorSystemSupport.NoColors : ColorSystemSupport.Detect
        });
        var table = new Table();
        foreach (var column in report.Columns)
        {
            var label = column.Replace("CPU ticks (100 ns)", "CPU time", StringComparison.Ordinal).Replace("Resident sum bytes", "Resident sum", StringComparison.Ordinal)
                .Replace("Resident bytes", "Resident", StringComparison.Ordinal).Replace("I/O bytes/s", "I/O/s", StringComparison.Ordinal).Replace("I/O bytes", "I/O", StringComparison.Ordinal);
            var color = column.StartsWith("CPU", StringComparison.Ordinal) ? Resources[0] : column.StartsWith("Resident", StringComparison.Ordinal) ? Resources[1] : column.StartsWith("I/O", StringComparison.Ordinal) ? Resources[2] : Key.Foreground;
            var heading = new TableColumn(new Text(CliText.Translate(label), new Style(color))).NoWrap();
            if (!TextColumns.Contains(column)) heading.RightAligned();
            table.AddColumn(heading);
        }
        foreach (var row in report.Rows) table.AddRow(row.Cells.Select((cell, i) => (IRenderable)new Text(Value(report.Columns[i], TerminalText.SafeText(cell)))).ToArray());
        console.Write(table); console.WriteLine(TerminalText.SafeText(report.Note));
    }

    internal static int SummaryHeight(int width, int height) => width >= 120 && height >= 24 ? 7 : height >= 24 ? 5 : height >= 16 ? 3 : 2;

    internal static IReadOnlyList<IRenderable> Summary(MonitorSample? current, IReadOnlyList<MonitorSample> history, int width, int height, bool unicode)
    {
        var lines = SummaryHeight(width, height);
        if (current is null) return Enumerable.Range(0, lines).Select(i => (IRenderable)Line(i == 0 ? "Resources unavailable · waiting for baseline" : "", width)).ToArray();
        var r = current.Resources;
        var visible = history.Where(s => ProcessRanking.Moment(s) <= ProcessRanking.Moment(current) && ProcessRanking.Moment(s) >= ProcessRanking.Moment(current) - 60).ToArray();
        var scale = Math.Max(1000, visible.Select(s => SummaryValues(s, current)[3] ?? 0).DefaultIfEmpty(0).Max() * 1.1);
        var values = SummaryValues(current, current);
        string[] titles = ["CPU", "Memory", $"Disk {r.DiskName}", "Network · download", "GPU · device"];
        string[] readouts = [Number(values[0]) + "%", Number(values[1]) + "%", Number(values[2]) + "%", Rate(values[3]), Number(values[4]) + "%"];
        string[] details = [r.CpuClockMhz is { } mhz ? (mhz / 1000).ToString("0.##", CultureInfo.InvariantCulture) + " GHz estimate" : "Clock unavailable",
            Bytes(r.UsedMemoryBytes) + " / " + Bytes(r.TotalMemoryBytes), Rate(r.DiskReadBytesPerSecond) + " / " + Rate(r.DiskWriteBytesPerSecond),
            "↑ " + Rate(r.SendBytesPerSecond) + " · " + r.NetworkName, MacMon.Runtime.MacText.Safe(r.GpuName)];
        if (lines <= 3)
        {
            var summary = new List<IRenderable>
            {
                ColoredLine(width, ($"CPU {readouts[0]}", new(Resources[0])), (" · ", Style.Plain), ($"RAM {details[1]}", new(Resources[1])), (" · ", Style.Plain), ($"GPU {readouts[4]} device", new(Resources[4]))),
                Line($"Disk {r.DiskName} {readouts[2]} est I/O · R/W {details[2]}", width, new Style(Resources[2])),
                Line($"Network RX {readouts[3]} · TX {Rate(r.SendBytesPerSecond)} · {r.NetworkName}", width, new Style(Resources[3]))
            };
            if (lines == 2) return [ColoredLine(width, ($"CPU {readouts[0]} · ", new(Resources[0])), ($"RAM {details[1]}", new(Resources[1]))), ColoredLine(width, ($"GPU {readouts[4]} · ", new(Resources[4])), ($"Disk {readouts[2]} est · ", new(Resources[2])), ($"RX {readouts[3]}", new(Resources[3])))];
            return summary;
        }
        if (lines == 5)
            return Enumerable.Range(0, 5).Select(i => (IRenderable)Line($"{Fit(titles[i], 20)} {Fit(readouts[i], 12, true)} {TerminalChartPrimitives.Gauge(i == 3 ? values[i] / scale * 100 : values[i], 10, unicode, "—")} {details[i]}", width, new Style(Resources[i]))).ToArray();
        var cells = Enumerable.Range(0, 5).Select(i => SummaryPanel(i, width, visible, current, values, titles, readouts, details, scale, unicode)).ToArray();
        return RenderSummaryPanels(cells, unicode);
    }

    private static IReadOnlyList<IRenderable> RenderSummaryPanels(string[][] cells, bool unicode)
    {
        return Enumerable.Range(0, 7).Select(line =>
        {
            var paragraph = new Paragraph();
            for (var i = 0; i < 5; i++)
            {
                if (i > 0) paragraph.Append(" "); var cell = cells[i][line];
                if (!unicode) cell = cell.Replace('╭', '+').Replace('╮', '+').Replace('╰', '+').Replace('╯', '+').Replace('─', '-').Replace('│', '|');
                if (line == 0) paragraph.Append(cell[..1]).Append(cell[1..^1], new Style(Resources[i])).Append(cell[^1..]);
                else if (line == 6) paragraph.Append(cell);
                else paragraph.Append(cell[..1]).Append(cell[1..^1], line is 1 or 2 or 4 ? new Style(Resources[i]) : Style.Plain).Append(cell[^1..]);
            }
            return (IRenderable)paragraph;
        }).ToArray();
    }
    private static double?[] SummaryValues(MonitorSample sample, MonitorSample current) =>
        [sample.TotalCpuPercent, sample.Resources.MemoryPercent, sample.Resources.DiskName == current.Resources.DiskName ? sample.Resources.DiskActivePercent : null,
            sample.Resources.NetworkId == current.Resources.NetworkId ? sample.Resources.ReceiveBytesPerSecond : null,
            sample.Resources.GpuId == current.Resources.GpuId ? sample.Resources.GpuPercent : null];

    private static string[] SummaryPanel(int i, int width, MonitorSample[] visible, MonitorSample current, double?[] values, string[] titles, string[] readouts, string[] details, double scale, bool unicode)
    {
        var panelWidth = (width - 4) / 5;
        var inner = panelWidth - 2;
        var series = visible.Select(sample => SummaryValues(sample, current)[i]).ToArray();
        var memory = series.OfType<double>().ToArray();
        var min = i == 1 && memory.Length > 0 ? Math.Max(0, Math.Min(95, Math.Floor(memory.Min()))) : 0;
        var max = i == 1 && memory.Length > 0 ? Math.Min(100, Math.Max(min + 5, Math.Ceiling(memory.Max()))) : i == 3 ? scale : 100;
        string Box(string text) => "│ " + Fit(text, inner - 2) + " │";
        var caption = i == 1 ? $"60s {min:0.#}–{max:0.#}%" : i == 3 ? $"60s · max {Rate(scale)}" : i == 2 ? "60s · est I/O activity" : "60 seconds";
        return ["╭" + Fit(" " + CliText.Translate(titles[i]) + " ", inner).TrimEnd().PadRight(inner, '─') + "╮",
                Box(readouts[i]), Box(TerminalChartPrimitives.Gauge(i == 3 ? values[i] / scale * 100 : values[i], inner - 2, unicode, "—")),
                Box(details[i]), Box(TerminalChartPrimitives.Sparkline(visible, series, max, inner - 2, unicode, min)),
                Box(caption), "╰" + new string('─', inner) + "╯"];

    }

}

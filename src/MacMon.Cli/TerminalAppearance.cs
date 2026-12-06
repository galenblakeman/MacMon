using System.Globalization;
using System.Reflection;
using MonCore.Monitoring;
using MonCore.Terminal;
using Spectre.Console;
using Spectre.Console.Rendering;

namespace MacMon.Cli;

internal static class TerminalAppearance
{
    internal static readonly Color[] Resources = [new(0xFD, 0x6C, 0x0F), new(0x11, 0x95, 0xFD), new(0xFC, 0xEA, 0x1D), new(0xDC, 0x77, 0xFB), new(0x00, 0xF2, 0xC3)];
    internal static readonly Style Selected = new(new Color(0xE6, 0xED, 0xF3), new Color(0x26, 0x4F, 0x78), Decoration.Bold);
    internal static readonly Style Key = new(new Color(0x00, 0xD8, 0xDB));
    internal static readonly Style Live = new(new Color(0x3F, 0xB9, 0x50));
    internal static readonly Style Warning = new(new Color(0xD2, 0x99, 0x22));
    internal static readonly Style Error = new(new Color(0xFF, 0x7B, 0x72));
    internal static readonly string Version = typeof(TerminalAppearance).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion?.Split('+')[0] ?? "";
    internal static Text Line(string value, int width, Style? style = null) => new(TerminalText.Fit(value, Math.Max(1, width)), style);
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
    internal static string Number(double? value) => value is { } n && double.IsFinite(n) ? n.ToString("0.#", CultureInfo.InvariantCulture) : "—";
    internal static string Bytes(double? value, bool binary = true)
    {
        if (value is not { } number || !double.IsFinite(number)) return "—";
        string[] units = binary ? ["B", "KiB", "MiB", "GiB", "TiB"] : ["B", "KB", "MB", "GB", "TB"];
        var divisor = binary ? 1024 : 1000; var unit = 0;
        while (Math.Abs(number) >= divisor && unit < units.Length - 1) { number /= divisor; unit++; }
        return number.ToString("0.#", CultureInfo.InvariantCulture) + " " + units[unit];
    }
    internal static string Rate(double? value) => value is null ? "—" : Bytes(value, false) + "/s";
    internal static string Value(string column, string value)
    {
        if (!double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number)) return value;
        if (column.Contains("ticks", StringComparison.Ordinal)) return (number / TimeSpan.TicksPerSecond).ToString("0.#", CultureInfo.InvariantCulture) + " s";
        if (column.Contains("bytes/s", StringComparison.Ordinal) || column is "RX B/s" or "TX B/s") return Rate(number);
        if (column.Contains("bytes", StringComparison.OrdinalIgnoreCase) || column is "Received B" or "Sent B") return Bytes(number, column.StartsWith("Resident", StringComparison.Ordinal) || column == "Memory bytes");
        return value;
    }

    internal static void RenderReport(TerminalTable report, TextWriter output, bool noColor)
    {
        var redirected = Console.IsOutputRedirected || !ReferenceEquals(output, Console.Out);
        var console = AnsiConsole.Create(new AnsiConsoleSettings
        {
            Out = new AnsiConsoleOutput(output), Ansi = redirected ? AnsiSupport.No : AnsiSupport.Detect,
            ColorSystem = noColor || Environment.GetEnvironmentVariable("NO_COLOR") is not null ? ColorSystemSupport.NoColors : ColorSystemSupport.Detect
        });
        var table = new Table();
        foreach (var column in report.Columns)
        {
            var label = column.Replace("CPU ticks (100 ns)", "CPU time", StringComparison.Ordinal).Replace("Resident sum bytes", "Resident sum", StringComparison.Ordinal)
                .Replace("Resident bytes", "Resident", StringComparison.Ordinal).Replace("I/O bytes/s", "I/O/s", StringComparison.Ordinal).Replace("I/O bytes", "I/O", StringComparison.Ordinal);
            var color = column.StartsWith("CPU", StringComparison.Ordinal) ? Resources[0] : column.StartsWith("Resident", StringComparison.Ordinal) ? Resources[1] : column.StartsWith("I/O", StringComparison.Ordinal) ? Resources[2] : Key.Foreground;
            var heading = new TableColumn(new Text(label, new Style(color))).NoWrap();
            if (column is not ("Name" or "Label" or "Protocol" or "State" or "Local" or "Remote" or "Specification" or "Value" or "Status" or "Metric" or "Unit")) heading.RightAligned();
            table.AddColumn(heading);
        }
        foreach (var row in report.Rows) table.AddRow(row.Cells.Select((cell, i) => (IRenderable)new Text(Value(report.Columns[i], TerminalText.SafeText(cell)))).ToArray());
        console.Write(table); console.WriteLine(TerminalText.SafeText(report.Note));
    }

    internal static int SummaryHeight(int width, int height) => width >= 120 && height >= 24 ? 7 : height >= 24 ? 5 : 2;

    internal static IReadOnlyList<IRenderable> Summary(MonitorSample? current, IReadOnlyList<MonitorSample> history, int width, int height, bool unicode)
    {
        var lines = SummaryHeight(width, height);
        if (current is null) return Enumerable.Range(0, lines).Select(i => (IRenderable)Line(i == 0 ? "Resources unavailable · waiting for baseline" : "", width)).ToArray();
        var r = current.Resources;
        var visible = history.Where(s => ProcessRanking.Moment(s) <= ProcessRanking.Moment(current) && ProcessRanking.Moment(s) >= ProcessRanking.Moment(current) - 60).ToArray();
        double?[] Values(MonitorSample sample) => [sample.TotalCpuPercent, sample.Resources.MemoryPercent, sample.Resources.DiskName == r.DiskName ? sample.Resources.DiskActivePercent : null,
            sample.Resources.NetworkId == r.NetworkId ? sample.Resources.ReceiveBytesPerSecond : null, sample.Resources.GpuId == r.GpuId ? sample.Resources.GpuPercent : null];
        var scale = Math.Max(1000, visible.Select(s => Values(s)[3] ?? 0).DefaultIfEmpty(0).Max() * 1.1);
        var values = Values(current);
        string[] titles = ["CPU", "Memory", "Disk · est I/O", "Network · download", "GPU · device"];
        string[] readouts = [Number(values[0]) + "%", Number(values[1]) + "%", Number(values[2]) + "%", Rate(values[3]), Number(values[4]) + "%"];
        string[] details = [r.CpuClockMhz is { } mhz ? (mhz / 1000).ToString("0.##", CultureInfo.InvariantCulture) + " GHz estimate" : "Clock unavailable",
            Bytes(r.UsedMemoryBytes) + " / " + Bytes(r.TotalMemoryBytes), Rate(r.DiskReadBytesPerSecond) + " / " + Rate(r.DiskWriteBytesPerSecond),
            "↑ " + Rate(r.SendBytesPerSecond) + " · " + r.NetworkName, MacMon.Runtime.MacText.Safe(r.GpuName)];
        if (lines == 2)
        {
            var first = new Paragraph().Append("CPU " + readouts[0], new Style(Resources[0])).Append(" · ")
                .Append("RAM " + Bytes(r.UsedMemoryBytes), new Style(Resources[1])).Append(" · ").Append("GPU " + readouts[4] + " device", new Style(Resources[4]));
            var second = new Paragraph().Append("Disk " + readouts[2] + " est I/O", new Style(Resources[2])).Append(" · ")
                .Append("RX " + readouts[3] + " · TX " + Rate(r.SendBytesPerSecond), new Style(Resources[3]));
            // Short layouts must never wrap a summary into the table's row budget.
            if (width < 80) return [Line("CPU " + readouts[0] + " · RAM " + Bytes(r.UsedMemoryBytes), width, new Style(Resources[0])), Line("RX " + readouts[3] + " · GPU " + readouts[4], width, new Style(Resources[3]))];
            return [first, second];
        }
        if (lines == 5)
            return Enumerable.Range(0, 5).Select(i => (IRenderable)Line($"{Fit(titles[i], 20)} {Fit(readouts[i], 12, true)} {TerminalChartPrimitives.Gauge(i == 3 ? values[i] / scale * 100 : values[i], 10, unicode, "—")} {details[i]}", width, new Style(Resources[i]))).ToArray();
        var panelWidth = (width - 4) / 5;
        var cells = new string[5][];
        for (var i = 0; i < 5; i++)
        {
            var inner = panelWidth - 2;
            var series = visible.Select(sample => Values(sample)[i]).ToArray();
            var memory = series.OfType<double>().ToArray();
            var min = i == 1 && memory.Length > 0 ? Math.Max(0, memory.Min() - 1) : 0;
            var max = i == 1 && memory.Length > 0 ? Math.Min(100, Math.Max(min + 1, memory.Max() + 1)) : i == 3 ? scale : 100;
            cells[i] = ["┌" + new string('─', inner) + "┐", "│" + Fit(titles[i], inner) + "│", "│" + Fit(readouts[i], inner) + "│",
                "│" + TerminalChartPrimitives.Gauge(i == 3 ? values[i] / scale * 100 : values[i], inner, unicode, "—").PadRight(inner) + "│",
                "│" + Fit(details[i], inner) + "│", "│" + TerminalChartPrimitives.Sparkline(visible, series, max, inner, unicode, min) + "│",
                "└" + Fit(i == 1 ? $"60s {min:0.#}–{max:0.#}%" : "60 seconds", inner).TrimEnd().PadRight(inner, '─') + "┘"];
        }
        return Enumerable.Range(0, 7).Select(line =>
        {
            var paragraph = new Paragraph();
            for (var i = 0; i < 5; i++) { if (i > 0) paragraph.Append(" "); var cell = cells[i][line];
                if (!unicode) cell = cell.Replace('┌', '+').Replace('┐', '+').Replace('└', '+').Replace('┘', '+').Replace('─', '-').Replace('│', '|');
                paragraph.Append(cell, new Style(Resources[i])); }
            return (IRenderable)paragraph;
        }).ToArray();
    }
}

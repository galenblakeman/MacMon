using MacMon.Runtime;
using MonCore.Headless;
using MonCore.Terminal;
using Spectre.Console;
using Spectre.Console.Rendering;

namespace MacMon.Cli;

public static partial class InteractiveWatch
{
    internal sealed partial class WatchView
    {
        internal int PageRows { get; private set; } = 1;
        internal bool SettingsSaveFailed { get; set; }
        internal IRenderable Render(int width, int height, bool unicode = true)
        {
            width = Math.Max(1, width);
            if (width < 48 || height < 13) return TerminalAppearance.Line("MacMon · enlarge terminal to 48×13 · Q quit", width);
            ApplyHistoryNavigation();
            var current = Displayed;
            var live = current is not null && (state.HistoricalSequence is not null || state.Paused || monitor.Runtime.IsFresh(current));
            _notice = ObservationNotice(current, live);
            var header = RenderHeader(width);
            var lines = new List<IRenderable> { header };
            lines.Add(RenderTabs(width));
            if (state.Help || state.Details) return RenderDetails(lines, width, height);
            lines.AddRange(TerminalAppearance.Summary(live ? current?.Frame.Full : null,
                _history.Select(frame => frame.Frame.Full).ToArray(), width, height, unicode));
            var sensorText = SensorText(current);
            lines.Add(TerminalAppearance.Line($"{sensorText} · Traffic {(monitor.Options.Traffic ? "on" : "off")}", width));
            var controls = ViewControls();
            lines.Add(TerminalAppearance.Keys(unicode ? controls : controls.Replace("✓", "x", StringComparison.Ordinal), width));
            AddSearchLine(lines, width);
            // Keep the footer visible even at the minimum size while editing a filter.
            if (height - lines.Count < 7 && lines.Count > 4) lines.RemoveAt(2 + TerminalAppearance.SummaryHeight(width, height));
            var pageSize = Math.Max(1, height - lines.Count - 6);
            PageRows = pageSize;
            var report = BuildTable(current, live);
            state.SetTable(report, pageSize);
            report = state.Table;
            lines.AddRange(RenderTable(report, pageSize, width, out var hidden));
            return RenderFooter(lines, report, width, height, hidden);
        }

        private void AddSearchLine(List<IRenderable> lines, int width)
        {
            if (state.Editing || state.Filter.Length > 0) lines.Add(TerminalAppearance.LiteralLine(state.Editing ? CliText.Get("Search") + ": /" + state.Draft + " · [Enter] " + CliText.Get("apply") + " · [Esc] " + CliText.Get("cancel") : CliText.Get("Filter") + ": " + state.Filter, width));
        }

        private IRenderable RenderFooter(List<IRenderable> lines, TerminalTable report, int width, int height, bool hidden)
        {
            while (lines.Count < height - 4) lines.Add(new Text(""));
            lines.Add(TerminalAppearance.Line($"{(SettingsSaveFailed ? "Settings save failed; retrying · " : "")}{report.Rows.Count} rows · {state.Tab} · {report.Note}", width, state.PinNotice is null && !SettingsSaveFailed ? TerminalAppearance.ReportStyle(report.Note) : TerminalAppearance.Warning));
            lines.Add(TerminalAppearance.Keys(hidden ? "←/→ more columns · Enter full details · [ / ] history · Space live/pause" : "Enter details · [ / ] history · Alt+←/→ 60 samples · Space live/pause", width));
            lines.Add(TerminalAppearance.Keys((width >= 130 ? "F1–F5 views · 1–6 sort · / search · T top · G group · P pin · ? help · Q quit" : width >= 90 ? "F1–F5 views · / search · Enter details · ? help · Q quit" : "Tab views · ? help · Q quit"), width));
            return new Rows(lines.Take(height - 1));
        }

        private Paragraph RenderHeader(int width)
        {
            var statusStyle = _notice.StartsWith("FAILED", StringComparison.Ordinal) ? TerminalAppearance.Error : _notice == "LIVE" ? TerminalAppearance.Live : TerminalAppearance.Warning;
            var status = _notice.StartsWith("HISTORY ", StringComparison.Ordinal) ? CliText.Get("History").ToUpper(System.Globalization.CultureInfo.CurrentUICulture) + _notice[7..] : CliText.Get(_notice);
            if (_notice == "LIVE") status += $" {DateTime.Now:T}";
            var statusWidth = _notice == "LIVE" ? Math.Max(17, status.Length) : 17;
            var header = new Paragraph().Append(TerminalText.Fit($"MacMon {TerminalAppearance.Version} · {MacText.Safe(Environment.MachineName)} · ", Math.Max(1, width - statusWidth - 1)), TerminalAppearance.Accent)
                .Append(TerminalText.Fit(status, statusWidth), statusStyle);
            if (recording is not null) header.Append(" · " + recording.Status, recording.Failure is null ? TerminalAppearance.Accent : TerminalAppearance.Error);
            return header;
        }

        private Paragraph RenderTabs(int width)
        {
            var tabs = new Paragraph(); var tabWidth = width / WatchState.Tabs.Length;
            string[] shortTabs = ["Proc", "Jobs", "Conn", "Usage", "H/W"];
            foreach (var (tab, index) in WatchState.Tabs.Select((tab, i) => (tab, i)))
            {
                var label = width < 72 ? shortTabs[index] : CliText.Translate(char.ToUpperInvariant(tab[0]) + tab[1..]);
                var active = tab == state.Tab; var style = active ? TerminalAppearance.Selected : TerminalAppearance.Accent;
                tabs.Append(active ? ">" : " ", TerminalAppearance.Accent).Append($"F{index + 1}", active ? new Style(TerminalAppearance.Key.Foreground, TerminalAppearance.Selected.Background) : TerminalAppearance.Key)
                    .Append(TerminalAppearance.Fit(" " + label, Math.Max(1, tabWidth - 3)), style);
            }
            return tabs;
        }

        private IRenderable RenderDetails(List<IRenderable> lines, int width, int height)
        {
            var fullContent = state.Help ? HelpLines() : state.DetailLines;
            state.SetDetailViewport(height - 5, fullContent.Length);
            PageRows = Math.Max(1, height - 5);
            var content = fullContent.Skip(state.DetailOffset).Select(line => TerminalAppearance.Pan(line, state.DetailPan));
            lines.AddRange(content.Take(height - 5).Select(line => (IRenderable)(state.Help ? TerminalAppearance.Keys(line, width) : TerminalAppearance.LiteralLine(CliText.DetailLine(line), width))));
            while (lines.Count < height - 2) lines.Add(new Text(""));
            lines.Add(TerminalAppearance.Keys("↑↓ PgUp/PgDn scroll · ←→ pan · Esc back · Q quit", width));
            return new Rows(lines);
        }

        private string SensorText(PublishedFrame? current)
        {
            var sensors = current is null || !monitor.Options.Sensors ? null : monitor.SensorReading(current);
            var sensorText = !monitor.Options.Sensors ? "Sensors off" : state.HistoricalSequence is not null ? $"Recorded CPU {Number(current?.Frame.Full.Resources.CpuTemperature?.Celsius)}°C · Disk {Number(current?.Frame.Full.Resources.DiskTemperatureCelsius)}°C" :
                sensors is null ? "Sensors unavailable" : $"CPU {Number(sensors.Cpu?.Celsius)}°C · GPU {Number(sensors.Gpu?.Celsius)}°C · " +
                    (sensors.Fanless == true ? "Fanless" : $"Fan {Number(sensors.Fans.Count > 0 ? sensors.Fans.Max(f => f.Rpm) : null)} RPM");
            return sensorText;
        }

        private string ViewControls()
        {
            var sort = ActiveSort("fixed");
            var controls = state.Tab == "hardware" ? "R refresh · Enter specification details" :
                $"Sort {CliText.SortLabel(sort)} · Top {(state.Top == 0 ? "All" : state.Top)}" + (state.Tab == "processes" ?
                    $" · {(state.Grouped ? "grouped" : "individual")} · G group [{(state.Grouped ? "✓" : " ")}]" : "") +
                (WatchState.AppTabs.Contains(state.Tab) ? $" · A apps [{(state.AppsOnly ? "✓" : " ")}]" : "") +
                (WatchState.PinTabs.Contains(state.Tab) ? $" · N pins [{(state.PinnedOnly ? "✓" : " ")}]" : "") +
                (state.Tab == "jobs" ? $" · S {(state.JobStatus == 0 ? "All" : state.JobStatus == 1 ? "Running" : "Not running")} · W workers [{(state.IncludeWorkers ? "✓" : " ")}]" : "");
            return controls;
        }

        private string ObservationNotice(PublishedFrame? current, bool live)
        {
            return state.HistoricalSequence is not null ? $"HISTORY {current?.Frame.Full.Timestamp.ToLocalTime():T}" : state.Paused ? "DISPLAY PAUSED · sampling continues" : current is null ? "Warming up" :
                current.Frame.Error is not null ? "FAILED · collection unavailable" : !live ? "STALE · waiting for a fresh observation" : current.Frame.Full.IsGap ? "Baseline/gap · rates may be unavailable" : "LIVE";
        }

        private string ActiveSort(string fallback = "") => state.Tab switch
        {
            "processes" => state.ProcessSort,
            "usage" => state.UsageSort,
            "jobs" => state.JobSort,
            "connections" => state.ConnectionSort,
            _ => fallback
        };

        private Paragraph RenderHeading(TerminalTable report, int[] indices, int nameWidth, int numericWidth, string activeSort)
        {
            var heading = new Paragraph().Append("   ");
            for (var i = 0; i < indices.Length; i++)
            {
                var label = DisplayHeading(report.Columns[indices[i]]);
                TerminalAppearance.AppendHeading(heading, CliText.Translate(label), i == 0 ? nameWidth : numericWidth, i != 0 && IsNumericColumn(report.Columns[indices[i]]), ColumnSort(report.Columns[indices[i]]) == activeSort && activeSort.Length > 0);
                if (i + 1 < indices.Length) heading.Append(" ");
            }
            return heading;
        }

        private Paragraph RenderRow(TerminalTable report, TerminalRow row, int[] indices, int nameWidth, int numericWidth)
        {
            var selected = row.Key == state.SelectedKey;
            var pinned = state.IsPinned(row);
            var style = selected ? TerminalAppearance.Selected : Style.Plain;
            var line = new Paragraph().Append(selected ? ">" : " ", style)
                .Append(pinned ? "*" : " ", pinned ? new Style(TerminalAppearance.Warning.Foreground, style.Background, style.Decoration) : style).Append(" ", style);
            for (var i = 0; i < indices.Length; i++)
            {
                var column = indices[i]; var value = TerminalAppearance.Value(report.Columns[column], row.Cells[column]);
                if (i == 0 && pinned && value.StartsWith("* ", StringComparison.Ordinal)) value = value[2..];
                line.Append(TerminalAppearance.Fit(value, i == 0 ? nameWidth : numericWidth, i != 0 && IsNumericColumn(report.Columns[indices[i]])) + (i + 1 < indices.Length ? " " : ""), style);
            }
            return line;
        }

        private string? _lastColumnSort;
        private IReadOnlyList<IRenderable> RenderTable(TerminalTable report, int pageSize, int width, out bool hidden)
        {
            var result = new List<IRenderable>();
            var nameIndex = Array.FindIndex(report.Columns, column => column is "Name" or "Label" or "Specification");
            if (nameIndex < 0) nameIndex = 0;
            var others = Enumerable.Range(0, report.Columns.Length).Where(i => i != nameIndex).ToArray();
            var connections = state.Tab == "connections";
            var cellWidth = connections && width < 128 ? 12 : 16;
            var slots = connections ? Math.Max(1, (width - 22) / (cellWidth + 1)) : Math.Max(1, (width - 26) / 16);
            var activeSort = ActiveSort("");
            var signature = state.Tab + ":" + state.Grouped + ":" + activeSort + ":" + width;
            if (_lastColumnSort != signature)
            {
                var position = Array.FindIndex(others, index => ColumnSort(report.Columns[index]) == activeSort);
                if (position >= 0) state.RevealColumn(position, slots);
                _lastColumnSort = signature;
            }
            var indices = new[] { nameIndex }.Concat(others.Skip(Math.Min(state.ColumnOffset, Math.Max(0, others.Length - 1))).Take(slots)).ToArray();
            hidden = indices.Length < report.Columns.Length;
            var hardware = state.Tab == "hardware";
            var nameWidth = hardware ? Math.Min(25, width / 3) : width - 3 - (indices.Length - 1) * (cellWidth + 1);
            var numericWidth = hardware ? width - nameWidth - 4 : cellWidth;
            var heading = RenderHeading(report, indices, nameWidth, numericWidth, activeSort);
            result.Add(heading);
            result.Add(TerminalAppearance.Line(new string('─', width), width));
            foreach (var row in report.Rows.Skip(state.Offset).Take(pageSize))
                result.Add(RenderRow(report, row, indices, nameWidth, numericWidth));
            if (report.Rows.Count == 0) result.Add(TerminalAppearance.Line("  —", width));
            return result;
        }

        private static readonly HashSet<string> TextColumns = new(StringComparer.Ordinal)
            { "Name", "Label", "Specification", "Summary", "State", "Protocol", "Local", "Remote", "Last active" };
        private static bool IsNumericColumn(string column) => !TextColumns.Contains(column);

        private static readonly Dictionary<string, string> ColumnSortLabels = new(StringComparer.Ordinal)
        {
            ["PID"] = "pid",
            ["Name"] = "name",
            ["CPU % machine"] = "cpu",
            ["Resident bytes"] = "memory",
            ["Resident sum bytes"] = "memory",
            ["I/O bytes/s"] = "io",
            ["I/O sum bytes/s"] = "io",
            ["Threads"] = "threads",
            ["CPU ticks (100 ns)"] = "cpu-time",
            ["I/O bytes"] = "io",
            ["Lifetimes"] = "processes",
            ["Last active"] = "last-active",
            ["TCP"] = "tcp",
            ["UDP"] = "udp",
            ["RX B/s"] = "receive",
            ["TX B/s"] = "send",
            ["Received B"] = "received",
            ["Sent B"] = "sent",
        };
        private static string ColumnSort(string column) => ColumnSortLabels.GetValueOrDefault(column, "");

        private static readonly Dictionary<string, (string Label, string Sort)> HeadingLabels = new(StringComparer.Ordinal)
        {
            ["Last active"] = ("4 Last active", "last-active"),
            ["CPU % machine"] = ("1 CPU %", "cpu"),
            ["Resident bytes"] = ("2 Resident", "memory"),
            ["Resident sum bytes"] = ("2 Resident", "memory"),
            ["I/O bytes/s"] = ("3 I/O/s", "io"),
            ["I/O sum bytes/s"] = ("3 I/O/s", "io"),
            ["Threads"] = ("4 Threads", "threads"),
            ["CPU ticks (100 ns)"] = ("1 CPU time", "cpu-time"),
            ["I/O bytes"] = ("2 I/O", "io"),
            ["Lifetimes"] = ("3 Lives", "processes"),
            ["TCP"] = ("5 TCP", "tcp"),
            ["UDP"] = ("6 UDP", "udp"),
            ["RX B/s"] = ("1 RX/s", "receive"),
            ["TX B/s"] = ("2 TX/s", "send"),
            ["Received B"] = ("3 Received", "received"),
            ["Sent B"] = ("4 Sent", "sent"),
        };

        private string DisplayHeading(string column)
        {
            var active = ActiveSort("");
            var (label, sort) = column == "Name" && state.Tab == "connections" ? ("Name (PIDs)", "name") :
                column == "Label" && state.Tab == "jobs" ? ("4 Label", "name") : HeadingLabels.GetValueOrDefault(column, (column, ""));
            return label + (sort.Length > 0 && sort == active ? sort is "pid" or "name" ? " ↑" : " ↓" : "");
        }

        private static string[] HelpLines()
        {
            string T(string text) => CliText.Get(text);
            return ["MacMon · " + T("CLI keyboard help"),
                $"F1–F5 / Tab / Shift+Tab: {T("Switch views")}",
                $"↑↓ PgUp/PgDn Home/End: {T("Select rows and scroll")}",
                $"←→: {T("Reveal columns")} · Enter: {T("Open full details")} · Esc: {T("Return")}",
                $"/: {T("Edit search")} · Enter: {T("Apply")} · Esc: {T("Cancel")}",
                $"1–6 / S: {T("Sort")} · G: {T("Group executable paths")} · A: {T("Only application bundles")}",
                $"T: {T("Cycle row limit")} · P: {T("Pin selected row")} · N: {T("Only pinned rows")}",
                $"Jobs S: {T("Cycle job status")} · O: {T("Sort")} · W: {T("Observed workers")}",
                $"[ / ]: {T("Previous/next retained observation")} · Alt+←/→: {T("Move 60 observations")}",
                $"U: {T("Historical Usage period")} · Space: {T("Pause/live display")}",
                $"B: {T("Toggle native traffic")} · R: {T("Traffic period")} / {T("Refresh jobs/hardware")}",
                $"Q / Ctrl+C: {T("Quit")} · ?: {T("Help")}",
                T("CPU uses machine capacity; memory is resident bytes."), T("Disk is estimated I/O activity; GPU is device-wide."),
                T("Sensors and endpoints require explicit opt-in."), T("Collection and recording continue during pause."),
                T("Individual pins follow exact executable paths when known."), T("CLI settings and recordings are separate from the GUI.")];
        }

    }
}

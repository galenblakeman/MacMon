using MacMon.Runtime;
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
            _notice = state.HistoricalSequence is not null ? $"HISTORY {current?.Frame.Full.Timestamp.ToLocalTime():T}" : state.Paused ? "DISPLAY PAUSED · sampling continues" : current is null ? "Warming up" :
                current.Frame.Error is not null ? "FAILED · collection unavailable" : !live ? "STALE · waiting for a fresh observation" : current.Frame.Full.IsGap ? "Baseline/gap · rates may be unavailable" : "LIVE";
            var statusStyle = _notice.StartsWith("FAILED", StringComparison.Ordinal) ? TerminalAppearance.Error : _notice == "LIVE" ? TerminalAppearance.Live : TerminalAppearance.Warning;
            var lines = new List<IRenderable> { TerminalAppearance.Line($"MacMon {TerminalAppearance.Version} · {_notice}" + (recording is null ? "" : " · " + recording.Status), width, statusStyle) };
            var tabs = new Paragraph();
            foreach (var (tab, index) in WatchState.Tabs.Select((tab, i) => (tab, i)))
                tabs.Append($"{(tab == state.Tab ? ">" : " ")}F{index + 1} {tab} ", tab == state.Tab ? TerminalAppearance.Selected : TerminalAppearance.Key);
            // Fit tabs as a whole at small sizes while retaining active-tab visibility.
            lines.Add(width >= 100 ? tabs : TerminalAppearance.Line($"F1–F6 / Tab · [{state.Tab}]", width, TerminalAppearance.Key));
            if (state.Help || state.Details)
            {
                var content = state.Help ? HelpLines : state.DetailLines.Skip(state.DetailOffset).Select(line => TerminalAppearance.Pan(line, state.DetailPan)).ToArray();
                lines.AddRange(content.Take(height - 5).Select(line => (IRenderable)TerminalAppearance.Line(line, width)));
                while (lines.Count < height - 2) lines.Add(new Text(""));
                lines.Add(TerminalAppearance.Line("↑↓ PgUp/PgDn scroll · ←→ pan · Esc back · Q quit", width, TerminalAppearance.Key));
                return new Rows(lines);
            }
            lines.AddRange(TerminalAppearance.Summary(live ? current?.Frame.Full : null,
                _history.Select(frame => frame.Frame.Full).ToArray(), width, height, unicode));
            var sensors = current is null || !monitor.Options.Sensors ? null : monitor.SensorReading(current);
            var sensorText = !monitor.Options.Sensors ? "Sensors off" : state.HistoricalSequence is not null ? $"Recorded CPU {Number(current?.Frame.Full.Resources.CpuTemperature?.Celsius)}°C · Disk {Number(current?.Frame.Full.Resources.DiskTemperatureCelsius)}°C" :
                sensors is null ? "Sensors unavailable" : $"CPU {Number(sensors.Cpu?.Celsius)}°C · GPU {Number(sensors.Gpu?.Celsius)}°C · " +
                    (sensors.Fanless == true ? "Fanless" : $"Fan {Number(sensors.Fans.Count > 0 ? sensors.Fans.Max(f => f.Rpm) : null)} RPM");
            var sort = state.Tab == "processes" ? state.ProcessSort : state.Tab == "usage" ? state.UsageSort : state.Tab == "traffic" ? state.TrafficSort : state.Tab == "jobs" ? state.JobSort : state.Tab == "connections" ? state.ConnectionSort : "fixed";
            lines.Add(TerminalAppearance.Line($"{sensorText} · Traffic {(monitor.Options.Traffic ? "on" : "off")}", width));
            var controls = state.Tab == "hardware" ? "R refresh · Enter specification details" :
                $"Sort {sort} · Top {(state.Top == 0 ? "All" : state.Top)}" + (state.Tab == "processes" ?
                    $" · {(state.Grouped ? "grouped" : "individual")} · G group [{(state.Grouped ? "✓" : " ")}]" : "") +
                (state.Tab is "processes" or "connections" or "usage" or "traffic" ? $" · A apps [{(state.AppsOnly ? "✓" : " ")}]" : "") +
                (state.Tab is "processes" or "jobs" ? $" · N pins [{(state.PinnedOnly ? "✓" : " ")}]" : "") +
                (state.Tab == "jobs" ? $" · S {(state.JobStatus == 0 ? "All" : state.JobStatus == 1 ? "Running" : "Not running")} · W workers [{(state.IncludeWorkers ? "✓" : " ")}]" : "");
            lines.Add(TerminalAppearance.Line(controls, width, TerminalAppearance.Key));
            if (state.Editing || state.Filter.Length > 0) lines.Add(TerminalAppearance.Line(state.Editing ? $"Search: /{state.Draft} · Enter apply · Esc cancel" : "Filter: " + state.Filter, width));
            var pageSize = Math.Max(1, height - lines.Count - 6);
            PageRows = pageSize;
            var report = BuildTable(current, live);
            state.SetTable(report, pageSize);
            report = state.Table;
            lines.AddRange(RenderTable(report, pageSize, width, out var hidden));
            while (lines.Count < height - 4) lines.Add(new Text(""));
            lines.Add(TerminalAppearance.Line($"{(SettingsSaveFailed ? "Settings save failed; retrying · " : "")}{report.Rows.Count} rows · {state.Tab} · {report.Note}", width, state.PinNotice is null && !SettingsSaveFailed ? Style.Plain : TerminalAppearance.Warning));
            lines.Add(TerminalAppearance.Line(hidden ? "←/→ more columns · Enter full details · [ / ] history · Space live/pause" : "Enter details · [ / ] history · Alt+←/→ 60 samples · Space live/pause", width, TerminalAppearance.Key));
            lines.Add(TerminalAppearance.Line((width >= 100 ? "F1–F6 views · 1–4 sort · / search · T top · G group · P pin · ? help · Q quit" : width >= 80 ? "F1–F6 views · 1–4 sort · / search · Enter details · ? help · Q quit" : "Tab views · / search · ? help · Q quit"), width, TerminalAppearance.Key));
            return new Rows(lines.Take(height - 1));
        }

        private string? _lastColumnSort;
        private IReadOnlyList<IRenderable> RenderTable(TerminalTable report, int pageSize, int width, out bool hidden)
        {
            var result = new List<IRenderable>();
            var nameIndex = Array.FindIndex(report.Columns, column => column is "Name" or "Label" or "Specification");
            if (nameIndex < 0) nameIndex = 0;
            var others = Enumerable.Range(0, report.Columns.Length).Where(i => i != nameIndex).ToArray();
            var slots = Math.Max(1, (width - 26) / 16);
            var activeSort = state.Tab == "processes" ? state.ProcessSort : state.Tab == "usage" ? state.UsageSort : state.Tab == "traffic" ? state.TrafficSort : state.Tab == "jobs" ? state.JobSort : state.Tab == "connections" ? state.ConnectionSort : "";
            var signature = state.Tab + ":" + state.Grouped + ":" + activeSort;
            if (_lastColumnSort != signature)
            {
                var position = Array.FindIndex(others, index => ColumnSort(report.Columns[index]) == activeSort);
                if (position >= 0) state.RevealColumn(position, slots);
                _lastColumnSort = signature;
            }
            var indices = new[] { nameIndex }.Concat(others.Skip(Math.Min(state.ColumnOffset, Math.Max(0, others.Length - 1))).Take(slots)).ToArray();
            hidden = indices.Length < report.Columns.Length;
            var numericWidth = Math.Min(16, Math.Max(9, (width - 24) / Math.Max(1, indices.Length - 1)));
            var nameWidth = width - 2 - (indices.Length - 1) * (numericWidth + 1);
            var heading = new Paragraph().Append("  ");
            for (var i = 0; i < indices.Length; i++)
            {
                var label = DisplayHeading(report.Columns[indices[i]]);
                heading.Append(TerminalAppearance.Fit(label, i == 0 ? nameWidth : numericWidth, i != 0) + (i + 1 < indices.Length ? " " : ""), TerminalAppearance.Key);
            }
            result.Add(heading);
            result.Add(TerminalAppearance.Line(new string('─', width), width));
            foreach (var row in report.Rows.Skip(state.Offset).Take(pageSize))
            {
                var selected = row.Key == state.SelectedKey;
                var style = selected ? TerminalAppearance.Selected : row.Key.StartsWith("pin:", StringComparison.Ordinal) ? TerminalAppearance.Warning : Style.Plain;
                var line = new Paragraph().Append(selected ? "> " : "  ", style);
                for (var i = 0; i < indices.Length; i++)
                {
                    var column = indices[i]; var value = TerminalAppearance.Value(report.Columns[column], row.Cells[column]);
                    line.Append(TerminalAppearance.Fit(value, i == 0 ? nameWidth : numericWidth, i != 0) + (i + 1 < indices.Length ? " " : ""), style);
                }
                result.Add(line);
            }
            if (report.Rows.Count == 0) result.Add(TerminalAppearance.Line("  —", width));
            return result;
        }

        private static string ColumnSort(string column) => column switch
        {
            "PID" => "pid", "Name" => "name", "CPU % machine" => "cpu", "Resident bytes" or "Resident sum bytes" => "memory", "I/O bytes/s" or "I/O sum bytes/s" => "io", "Threads" => "threads",
            "CPU ticks (100 ns)" => "cpu-time", "I/O bytes" => "io", "Lifetimes" => "processes", "Last active" => "last-active",
            "RX B/s" => "receive", "TX B/s" => "send", "Received B" => "received", "Sent B" => "sent", _ => ""
        };

        private string DisplayHeading(string column)
        {
            var active = state.Tab == "processes" ? state.ProcessSort : state.Tab == "usage" ? state.UsageSort : state.Tab == "traffic" ? state.TrafficSort : state.Tab == "jobs" ? state.JobSort : state.Tab == "connections" ? state.ConnectionSort : "";
            var (label, sort) = column switch
            {
                "PID" when state.Tab == "connections" => ("1 PID", "pid"), "Name" when state.Tab == "connections" => ("2 Name", "name"),
                "Label" when state.Tab == "jobs" => ("4 Label", "name"), "Last active" => ("4 Last active", "last-active"),
                "CPU % machine" => ("1 CPU %", "cpu"), "Resident bytes" or "Resident sum bytes" => ("2 Resident", "memory"),
                "I/O bytes/s" or "I/O sum bytes/s" => ("3 I/O/s", "io"), "Threads" => ("4 Threads", "threads"),
                "CPU ticks (100 ns)" => ("1 CPU time", "cpu-time"), "I/O bytes" => ("2 I/O", "io"), "Lifetimes" => ("3 Lives", "processes"),
                "RX B/s" => ("1 RX/s", "receive"), "TX B/s" => ("2 TX/s", "send"), "Received B" => ("3 Received", "received"), "Sent B" => ("4 Sent", "sent"),
                _ => (column, "")
            };
            return label + (sort.Length > 0 && sort == active ? sort is "pid" or "name" ? " ↑" : " ↓" : "");
        }

        private static readonly string[] HelpLines = [
            "MacMon watch · keyboard help", "F1 Processes · F2 Jobs · F3 Connections · F4 Usage · F5 Hardware · F6 Traffic",
            "Tab / Shift+Tab: next / previous view · 1–4: sort by numbered column", "↑↓ / Page Up/Down / Home/End: select rows · ←→: reveal columns",
            "Enter: frozen full row details · details ↑↓ scroll, ←→ pan, Esc back", "/: edit public-name/PID search · Enter apply · Esc cancel",
            "G: group executable paths · A: macOS app bundles (includes helpers)", "T: Top 5/10/15/20/50/All · P: pin process/group · N: pinned only",
            "Jobs S: all/running/not running · O: sort · W: observed workers", "[ / ]: previous/next retained observation · Alt+←/→: 60 observations",
            "U: historical Usage 60/300/1800 seconds · Space: live/pause", "R: refresh jobs/hardware · ?: help · Q: quit · Ctrl+C: cancel",
            "CPU: machine capacity · memory: resident bytes (groups may double-count)", "Disk: estimated I/O activity · GPU: device-wide, no per-process GPU",
            "B: toggle native traffic · Traffic R: since start / 1 / 5 / 30 minutes", "Sensors require --sensors; endpoints require --include-endpoints.", "Collection/optional recording continue during pause and history browsing.",
            "Individual pins follow a lifetime; group pins follow exact executable paths.", "CLI settings and recordings remain separate from GUI preferences/evidence."
        ];
    }
}

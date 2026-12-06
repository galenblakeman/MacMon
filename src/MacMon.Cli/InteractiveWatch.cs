using System.CommandLine;
using System.Diagnostics;
using System.Globalization;
using MacMon.Runtime;
using MonCore.Headless;
using MonCore.Monitoring;
using MonCore.Terminal;
using Spectre.Console;
using Spectre.Console.Rendering;

namespace MacMon.Cli;

public static class InteractiveWatch
{
    internal static Command CreateCommand(Func<MacMonitor> createMonitor, TextWriter output, TextWriter error,
        Func<WatchOptions, CancellationToken, Task<int>>? runWatch)
    {
        var command = new Command("watch", "Interactive monitor with CLI-only saved views and pins; requires a terminal. Press ? for keys.");
        var monitoring = new MonitoringOptions(command);
        var top = TerminalCommandSupport.Count("--top", "Maximum unpinned process rows; other tabs use a total row limit", 20, 1, 200);
        var sort = new Option<string>("--sort") { DefaultValueFactory = _ => "auto", Description = "Initial sort for Processes or Usage" };
        sort.AcceptOnlyFromAmong("auto", "cpu", "memory", "io", "threads", "cpu-time", "processes", "last-active", "receive", "send", "received", "sent");
        var filter = new Option<string>("--filter") { DefaultValueFactory = _ => "", Description = "Initial public name/PID filter" };
        var tab = new Option<string>("--tab") { DefaultValueFactory = _ => "processes" };
        tab.AcceptOnlyFromAmong(WatchState.Tabs);
        var settingsPath = new Option<string?>("--settings") { Description = "CLI-only preferences .json path; defaults to MacMon/Cli/preferences.json" };
        var noSave = new Option<bool>("--no-save") { Description = "Use defaults plus explicit flags without reading or writing preferences" };
        var pinnedOnly = new Option<bool>("--pinned-only") { Description = "Show only process/group pins" };
        command.Add(settingsPath); command.Add(noSave); command.Add(pinnedOnly);
        var recordDirectory = new Option<string?>("--record-directory") { Description = "Explicit CLI-owned folder for resumable resource/process checkpoints and resource trends" };
        var recordRetention = TerminalCommandSupport.Count("--record-retention", "Detailed recording seconds (also bounded by rows/bytes)", 3600, 1, 3600);
        var checkpoint = TerminalCommandSupport.Count("--checkpoint-interval", "Recording checkpoint interval in seconds", 30, 1, 300);
        command.Add(recordDirectory); command.Add(recordRetention); command.Add(checkpoint);
        var group = new Option<bool>("--group") { Description = "Initially group the Processes view by exact executable path" };
        command.Add(group);
        var noColor = new Option<bool>("--no-color");
        var endpoints = new Option<bool>("--include-endpoints") { Description = "Disclose connection addresses and ports" };
        command.Add(top); command.Add(sort); command.Add(filter); command.Add(tab); command.Add(noColor); command.Add(endpoints);
        TerminalCommandSupport.SetAction(command, error, async (parsed, token) =>
        {
            if (parsed.GetValue(recordDirectory) is null && new Option[] { recordRetention, checkpoint }.Any(option => parsed.GetResult(option) is { Implicit: false }))
                throw new ArgumentException("Recording options require --record-directory.");
            var recordingOptions = parsed.GetValue(recordDirectory) is { } folder ?
                new MacWatchRecordingOptions(folder, parsed.GetValue(recordRetention), parsed.GetValue(checkpoint)).Validated() : null;
            var store = parsed.GetValue(noSave) ? null : new CliSettingsStore(parsed.GetValue(settingsPath));
            var loaded = store?.Load(); var saved = loaded?.Preferences ?? new CliPreferences();
            if (loaded is { Writable: false }) await error.WriteLineAsync("CLI preferences unavailable or invalid; original preserved and saving disabled. Use settings reset to replace them with a backup.");
            bool Explicit(Option option) => parsed.GetResult(option) is { Implicit: false };
            T Pick<T>(Option<T> option, T value) => Explicit(option) ? parsed.GetValue(option)! : value;
            var activeTab = Pick(tab, saved.Tab);
            var initialSort = Pick(sort, loaded?.Status == "ok" ? activeTab switch
                { "processes" => saved.ProcessSort, "usage" => saved.UsageSort, "traffic" => saved.TrafficSort, _ => "auto" } : "auto");
            if (Explicit(sort) && initialSort == "auto") initialSort = activeTab switch
                { "processes" => "cpu", "usage" => "cpu-time", "traffic" => "receive", _ => "auto" };
            var configuration = monitoring.Read(parsed);
            // Restoring a view must not silently activate an optional provider.
            if (Explicit(tab) && activeTab == "traffic") configuration = configuration with { Traffic = true };
            var options = new WatchOptions(Pick(top, saved.Top), initialSort, Pick(filter, saved.Filter),
                activeTab, Pick(noColor, saved.NoColor), parsed.GetValue(endpoints), configuration == new MacMonitorOptions() ? null : configuration,
                Pick(group, saved.Grouped), Pick(pinnedOnly, saved.PinnedOnly), recordingOptions);
            _ = new WatchState(options, saved);
            return runWatch is not null ? await runWatch(options, token) :
                await RunConfiguredAsync(options, createMonitor, output, error, token, store, loaded);
        }, _ => "MacMon watch failed. Check --help, tab sorts and recording-directory ownership; existing evidence is preserved.");
        return command;
    }

    public static Task<int> RunAsync(WatchOptions options, Func<MacMonitor> createMonitor,
        TextWriter output, TextWriter error, CancellationToken token) => RunConfiguredAsync(options, createMonitor, output, error, token, null, null);

    private static async Task<int> RunConfiguredAsync(WatchOptions options, Func<MacMonitor> createMonitor,
        TextWriter output, TextWriter error, CancellationToken token, CliSettingsStore? store, CliSettingsSnapshot? loaded)
    {
        // Return control so System.CommandLine can install signal cancellation before the synchronous input loop.
        await Task.Yield();
        if (!ReferenceEquals(output, Console.Out) || Console.IsOutputRedirected || Console.IsInputRedirected ||
            Environment.GetEnvironmentVariable("TERM") == "dumb")
        {
            await error.WriteLineAsync("MacMon watch requires an interactive terminal. Use snapshot --format json for redirected output.");
            return 1;
        }
        var console = AnsiConsole.Create(new AnsiConsoleSettings
        {
            Out = new AnsiConsoleOutput(output), Ansi = AnsiSupport.Detect,
            ColorSystem = options.NoColor || Environment.GetEnvironmentVariable("NO_COLOR") is not null
                ? ColorSystemSupport.NoColors : ColorSystemSupport.Detect,
            Interactive = InteractionSupport.Yes
        });
        if (!console.Profile.Capabilities.Ansi || !console.Profile.Capabilities.Interactive)
        {
            await error.WriteLineAsync("MacMon watch requires an ANSI interactive terminal.");
            return 1;
        }
        await using var monitor = createMonitor();
        monitor.Configure(options.Monitoring ?? new());
        await using var recording = options.Recording is { } capture ? await MacWatchRecorder.OpenAsync(monitor, capture, token) : null;
        await using var lease = await monitor.Runtime.AcquireAsync(token);
        recording?.Start();
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(token);
        var state = new WatchState(options, loaded?.Preferences);
        var view = new WatchView(monitor, state, options.IncludeEndpoints, recording);
        try
        {
            TerminalLiveLoop.Run(console, new Text("MacMon · warming up…"), token, () => state.Quit,
                _ => view.Poll(stop.Token),
                (key, size) => key is { } value && state.Handle(value, PageSize(size.Height)),
                () => false, size => view.Render(size.Width, size.Height));
        }
        finally
        {
            try { await stop.CancelAsync(); await view.FinishAsync(); }
            finally
            {
                if (recording is not null)
                {
                    await recording.DisposeAsync();
                    if (recording.Failure is not null) await error.WriteLineAsync("CLI recording failed; committed evidence was preserved.");
                }
                if (store is not null && loaded is { Writable: true })
                {
                    try { var saved = state.CapturePreferences(); await Task.Run(() => store.Save(saved, loaded)); }
                    catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or System.Text.Json.JsonException or ArgumentException)
                    { await error.WriteLineAsync("CLI preferences were not saved; the existing file is preserved. Check the settings path, size or another watch session."); }
                }
            }
        }
        token.ThrowIfCancellationRequested();
        return recording?.Failure is null ? 0 : 1;
    }

    internal static int PageSize(int height) => Math.Max(1, height - 13);

    internal static MacProcess[] Processes(IReadOnlyList<PublishedFrame> history, PublishedFrame current,
        string sort, string filter, int top)
    {
        var currentIdentities = current.Frame.Full.Processes.Select(process => process.Identity).ToHashSet();
        var query = HeadlessQueries.ListProcesses(history.Select(frame => frame.Frame.Full).ToArray(),
            MacMonitor.ParseSort(sort), filter, 0, ProcessIdentityPolicy.ExactPaths);
        return query.Processes.Where(process => currentIdentities.Contains(process.Identity))
            .Take(top == 0 ? int.MaxValue : top).Select(MacProcess.From).ToArray();
    }

    internal static ConnectionObservationQueryResult Connections(PublishedFrame current, string filter, int top)
    {
        var frame = current.Frame;
        if (filter.Length > 0 && frame.Connections is { } inventory)
        {
            var names = frame.Full.Processes.ToLookup(process => process.Identity, process => MacText.Safe(process.Name));
            var matches = inventory.Connections.Where(connection =>
                connection.ProcessId.ToString(CultureInfo.InvariantCulture).Contains(filter, StringComparison.Ordinal) ||
                connection.ProcessCreationTicks is { } start && names[new(connection.ProcessId, start, connection.LifetimeDomain)]
                    .Any(name => name.Contains(filter, StringComparison.OrdinalIgnoreCase))).ToArray();
            frame = frame with { Connections = inventory with { Connections = matches } };
        }
        return HeadlessQueries.GetConnections(frame, null, null, top);
    }

    internal sealed class WatchView(MacMonitor monitor, WatchState state, bool includeEndpoints, MacWatchRecorder? recording = null)
    {
        private PublishedFrame? _current;
        private PublishedUsage? _usage;
        private PublishedFrame[] _history = [];
        private MacResult? _jobs, _hardware;
        private Task<MacResult>? _jobsRead, _hardwareRead;
        private long _jobsAttempt;
        private string? _jobsFilter;
        private long _lastTick;
        private string _notice = "Warming up: waiting for a rate baseline";

        internal bool Poll(CancellationToken token)
        {
            if (state.Paused) return false;
            var dirty = Complete(ref _jobsRead, ref _jobs) | Complete(ref _hardwareRead, ref _hardware);
            var refresh = state.RefreshRequested;
            state.RefreshRequested = false;
            if (state.Tab == "jobs" && _jobsRead is null && (refresh || state.Filter != _jobsFilter || _jobsAttempt == 0 ||
                Stopwatch.GetElapsedTime(_jobsAttempt).TotalSeconds >= 5))
            {
                _jobsAttempt = Stopwatch.GetTimestamp();
                _jobsFilter = state.Filter;
                _jobsRead = monitor.JobsAsync(state.Filter, state.Top, token);
                dirty = true;
            }
            if (state.Tab == "hardware" && _hardwareRead is null && (_hardware is null || refresh))
            { _hardwareRead = monitor.HardwareAsync(token); dirty = true; }
            var frames = monitor.Runtime.ReadAfter(_current?.Sequence ?? 0);
            if (frames.Length > 0)
            {
                _current = frames[^1];
                _history = monitor.Runtime.ReadAfter(0);
                _usage = monitor.Runtime.ReadUsage();
                dirty = true;
            }
            var tick = Stopwatch.GetTimestamp();
            if (_lastTick == 0 || Stopwatch.GetElapsedTime(_lastTick, tick).TotalSeconds >= 1)
            { _lastTick = tick; dirty = true; }
            return dirty || refresh;
        }

        private bool Complete(ref Task<MacResult>? task, ref MacResult? result)
        {
            if (task?.IsCompleted != true) return false;
            try { result = task.GetAwaiter().GetResult(); }
            catch (OperationCanceledException) { result = new(null, null, "unavailable"); }
            catch { result = new(null, null, "unavailable"); }
            task = null;
            return true;
        }

        internal async Task FinishAsync()
        {
            foreach (var pending in new[] { _jobsRead, _hardwareRead })
            {
                if (pending is null) continue;
                try { await pending; }
                catch (OperationCanceledException) { }
                catch { /* Failure is represented as unavailable in the view; shutdown still releases the runtime. */ }
            }
        }

        internal IRenderable Render(int width, int height)
        {
            width = Math.Max(1, width);
            if (width < 48 || height < 13)
                return new Text(TerminalText.Fit("MacMon · enlarge terminal to 48×13 · Q quit", width));
            var current = _current;
            var live = current is not null && monitor.Runtime.IsFresh(current);
            _notice = state.Paused ? "DISPLAY PAUSED · sampling continues" : current is null ? "Warming up" :
                !live ? "STALE · waiting for a fresh observation" : current.Frame.Full.IsGap ? "Baseline/gap · rates may be unavailable" : "LIVE";
            if (state.Help) return Help(width);
            var report = Adapt(BuildTable(current, live), width);
            var pageSize = PageSize(height);
            state.SetTable(report, pageSize);
            report = state.Table;
            var table = new Table().Border(TableBorder.Simple).Expand();
            table.AddColumn("");
            foreach (var column in report.Columns) table.AddColumn(new TableColumn(new Text(column)).NoWrap());
            foreach (var row in report.Rows.Skip(state.Offset).Take(pageSize))
                table.AddRow(new IRenderable[] { new Text(row.Key == state.SelectedKey ? ">" : " ") }
                    .Concat(row.Cells.Select(cell => (IRenderable)new Text(TerminalText.Fit(cell, Math.Max(1, (width - 6 - 3 * report.Columns.Length) / report.Columns.Length))))).ToArray());
            if (report.Rows.Count == 0) table.AddRow(Enumerable.Repeat<IRenderable>(new Text("—"), report.Columns.Length + 1).ToArray());
            var resources = current is null ? null : MacSystem.From(current.Frame.Full);
            var header = $"MacMon watch · {_notice}" + (recording is null ? "" : " · " + recording.Status);
            var summary = resources is null ? "Resources unavailable" :
                $"CPU {Number(resources.CpuPercent)}% · RAM {Bytes(resources.MemoryUsedBytes)} · GPU {Number(resources.GpuDevicePercent)}% device · Disk {Number(resources.DiskEstimatedActivityPercent)}% est I/O";
            var network = resources is null ? "" : $"Network RX {Number(resources.ReceiveBytesPerSecond)} B/s · TX {Number(resources.SendBytesPerSecond)} B/s · {resources.NetworkName}";
            var tabs = string.Join("  ", WatchState.Tabs.Select((tab, i) => $"{i + 1}:{(tab == state.Tab ? "[" + tab + "]" : tab)}"));
            var sort = state.Tab == "processes" ? state.ProcessSort : state.Tab == "usage" ? state.UsageSort : state.Tab == "traffic" ? state.TrafficSort : "fixed";
            var sensors = current is null || !monitor.Options.Sensors ? null : monitor.SensorReading(current);
            var sensorLine = !monitor.Options.Sensors ? "Sensors off" : sensors is null ? "Sensors unavailable" :
                $"Sensors {sensors.Status} · CPU {Number(sensors.Cpu?.Celsius)}°C · GPU {Number(sensors.Gpu?.Celsius)}°C · " +
                (sensors.Fanless == true ? "Fanless" : $"fan {Number(sensors.Fans.Count > 0 ? sensors.Fans.Max(fan => fan.Rpm) : null)} RPM");
            var features = $"{sensorLine} · traffic {(monitor.Options.Traffic ? "on (all interfaces)" : "off")}";
            var mode = state.Tab == "processes" ? state.Grouped ? " · grouped" : " · individual" : "";
            var filter = state.Editing ? $"Search: /{state.Draft} (Enter apply · Esc cancel)" : $"Sort {sort}{mode} · Filter {state.Filter} · {report.Rows.Count} rows · top {state.Top}";
            return new Rows(new IRenderable[]
            {
                new Text(TerminalText.Fit(header, width)), new Text(TerminalText.Fit(summary, width)),
                new Text(TerminalText.Fit(network, width)), new Text(TerminalText.Fit(tabs, width)),
                new Text(TerminalText.Fit(features, width)),
                new Text(TerminalText.Fit(filter, width)), table,
                new Text(TerminalText.Fit(report.Note, width)),
                new Text(TerminalText.Fit("Tab views · / search · S sort · G group · P pin · N pinned · ↑↓ PgUp/PgDn · Space pause · R refresh · ? help · Q quit", width))
            });
        }

        private TerminalTable BuildTable(PublishedFrame? current, bool live)
        {
            if (state.Tab == "hardware") return CliCommand.Table(_hardware?.Data, _hardwareRead is not null ? "Loading hardware…" : _hardware?.Status ?? "unavailable");
            if (state.Tab == "jobs")
            {
                if (_jobs?.Data is not MacJobs jobs) return CliCommand.Table(null, _jobsRead is not null ? "Loading jobs…" : "unavailable");
                if (!jobs.Available) return CliCommand.Table(null, "Jobs unavailable in the caller's bootstrap context");
                var stale = (monitor.Runtime.UtcNow - jobs.ObservedAtUtc).TotalSeconds is < 0 or >= 15;
                var selected = jobs.Jobs.Where(job => job.Label.Contains(state.Filter, StringComparison.OrdinalIgnoreCase) ||
                    job.Pid?.ToString(CultureInfo.InvariantCulture).Contains(state.Filter, StringComparison.Ordinal) == true).Take(state.Top).ToArray();
                return CliCommand.Table(jobs with { Jobs = selected }, _jobs.Status) with
                    { Note = $"Caller's bootstrap context only · {(stale ? "STALE" : "observed " + jobs.ObservedAtUtc.ToLocalTime().ToString("T"))} · {(jobs.Truncated ? "more matches than row limit" : "no job controls")}" };
            }
            if (current is null || !live && !state.Paused)
            {
                var unavailable = current is null ? "Warming up…" : "Live readings unavailable (stale)";
                if (state.Tab == "processes")
                    return CliCommand.Table(state.Grouped ? new MacGroupedProcesses("", []) : Array.Empty<MacProcess>(), "unavailable") with { Note = unavailable };
                return CliCommand.Table(null, unavailable);
            }
            if (state.Tab == "traffic")
            {
                if (!monitor.Options.Traffic) return CliCommand.Table(null, "Traffic disabled · start watch --traffic or --tab traffic");
                var traffic = monitor.ProjectTraffic(current, state.TrafficSort, state.Filter, state.Top);
                return CliCommand.Table(traffic.Data, traffic.Status);
            }
            if (state.Tab == "processes")
            {
                if (state.Grouped)
                {
                    var groups = monitor.ProjectProcessGroups(_history.Select(frame => frame.Frame.Full).ToArray(), current.Frame.Full,
                        state.ProcessSort, "", state.Top, includeAll: true);
                    var members = current.Frame.Full.Processes.GroupBy(monitor.ProcessGroupId)
                        .ToDictionary(group => group.Key, group => group.ToArray(), StringComparer.Ordinal);
                    var table = CliCommand.Table(groups.Data, groups.Status);
                    state.SetProcessSearch(members.ToDictionary(pair => pair.Key, pair => pair.Value.SelectMany(process =>
                        new[] { MacText.Safe(process.Name), process.ProcessId.ToString(CultureInfo.InvariantCulture) }).ToArray(), StringComparer.Ordinal));
                    return table with { Rows = table.Rows.Select(row => row with { Grouped = true,
                        PinIdentity = ProcessIdentityPolicy.ExactPaths.ExecutableKey(members[row.Key][0]),
                        PinName = row.Cells[0] }).ToArray() };
                }
                var processes = Processes(_history, current, state.ProcessSort, "", 0);
                var report = CliCommand.Table(processes, "ok");
                var processRows = report.Rows.Select((row, i) => row with
                { Key = $"{processes[i].Identity.Domain}:{processes[i].Identity.Pid}:{processes[i].Identity.StartToken}",
                    PinIdentity = $"{processes[i].Identity.Domain}:{processes[i].Identity.Pid}:{processes[i].Identity.StartToken}",
                    PinName = processes[i].Name }).ToArray();
                state.SetProcessSearch(processRows.Select((row, index) => (row.Key, Terms: new[] { processes[index].Name,
                    processes[index].Identity.Pid.ToString(CultureInfo.InvariantCulture) })).ToDictionary(row => row.Key, row => row.Terms, StringComparer.Ordinal));
                return report with { Rows = processRows,
                    Note = "CPU/I/O: observed 5-second averages · resident bytes · unavailable — · full lifetime identity" };
            }
            if (state.Tab == "usage")
            {
                if (_usage is null) return CliCommand.Table(null, "Usage unavailable");
                var query = HeadlessQueries.GetUsage(_usage, Array.IndexOf(WatchState.UsageSorts, state.UsageSort) switch
                    { 2 => 3, 3 => 4, var index => index }, state.Filter, state.Top);
                var apps = query.Apps.Select(app => new MacUsageEntry(MacText.Safe(app.AppName.Length > 0 ? app.AppName : app.Name),
                    app.CpuTicks, app.IoBytes, app.Lifetimes, app.Running)).ToArray();
                var table = CliCommand.Table(new MacUsage(query.SinceUtc, "Observed by this watch session; excludes GUI totals", apps), "ok");
                return table with { Rows = table.Rows.Select((row, i) => row with { Key = query.Apps[i].Key }).ToArray() };
            }
            var connections = Connections(current, state.Filter, state.Top);
            if (!connections.Available) return CliCommand.Table(null, "Connections unavailable");
            var rows = connections.Connections.Select(entry =>
            {
                var c = entry.Connection;
                return new TerminalRow($"{c.LifetimeDomain}:{c.ProcessId}:{c.ProcessCreationTicks}:{c.Protocol}:{c.LocalEndpoint}:{c.RemoteEndpoint}",
                    [c.ProcessId.ToString(), MacText.Safe(entry.Owner?.Name), c.Protocol.ToString(), c.State?.ToString() ?? "—",
                        includeEndpoints ? c.LocalEndpoint.ToString() : "omitted", includeEndpoints ? c.RemoteEndpoint?.ToString() ?? "—" : "omitted"], "");
            }).ToArray();
            return new(["PID", "Name", "Protocol", "State", "Local", "Remote"], rows,
                $"Socket observations · incomplete: {connections.PartiallyAvailable} · failed processes: {current.Frame.Connections?.UnavailableProcesses ?? 0} · scan limited: {current.Frame.Connections?.LimitReached == true} · endpoints: {(includeEndpoints ? "included" : "omitted")} · no traffic counters");
        }

        private TerminalTable Adapt(TerminalTable table, int width)
        {
            var count = state.Tab switch
            { "processes" when width < 85 => 4, "processes" when width < 120 => 6,
                "connections" when width < 100 => 4, "jobs" when width < 100 => 3,
                "usage" when width < 100 => 3, "traffic" when width < 100 => 4, _ => table.Columns.Length };
            count = Math.Min(count, table.Columns.Length);
            var columns = table.Columns.Take(count).Select(column => column switch
            { "CPU % machine" => "CPU %", "Resident bytes" => "RSS B", "I/O bytes/s" => "I/O B/s",
                "CPU ticks (100 ns)" => "CPU ticks", "Lifetimes" => "Lives", _ => column }).ToArray();
            return table with { Columns = columns, Rows = table.Rows.Select(row => row with { Cells = row.Cells.Take(count).ToArray() }).ToArray() };
        }

        private static IRenderable Help(int width) => new Rows(new[]
        {
            "MacMon watch · keyboard help", "Tab / Shift+Tab or 1–6: switch views", "↑/↓, Page Up/Down, Home/End: select and scroll",
            "/: edit public-name/PID search; Enter applies; Escape cancels", "S: cycle Processes or Usage sort", "Space: pause the display; collection and Usage continue",
            "G: toggle executable grouping in Processes", "P: pin/unpin selected process/group; N: pinned only", "R: refresh jobs/hardware", "Q or Escape: quit (close this help first)", "?: close help", "CPU is machine capacity; memory is resident bytes; disk is estimated I/O activity.",
            "CLI pins/views save on exit; --no-save ignores preferences. GUI history is not written.",
            "Sensors/traffic and endpoint disclosure require explicit startup choices.",
            "--record-directory checkpoints independently of display pause; recordings are not saved preferences."
        }.Select(line => (IRenderable)new Text(TerminalText.Fit(line, width))));

        private static string Number(double? number) => number?.ToString("0.#", CultureInfo.InvariantCulture) ?? "—";
        private static string Bytes(ulong? bytes) => bytes is { } value ? $"{value / (1024d * 1024 * 1024):0.0} GiB" : "—";
    }
}

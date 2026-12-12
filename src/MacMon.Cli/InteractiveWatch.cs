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

public static partial class InteractiveWatch
{
    internal static Command CreateCommand(Func<MacMonitor> createMonitor, TextWriter output, TextWriter error,
        Func<WatchOptions, CancellationToken, Task<int>>? runWatch)
    {
        var command = new Command("watch", "Interactive monitor with CLI-only saved views and pins; requires a terminal. Press ? for keys.");
        var monitoring = new MonitoringOptions(command, traffic: true);
        var top = TerminalCommandSupport.Count("--top", "Maximum unpinned process rows; other tabs use a total row limit", 10, 0, 1000);
        var sort = new Option<string>("--sort") { DefaultValueFactory = _ => "auto", Description = "Initial sort for Processes, Jobs, Connections or Usage" };
        sort.AcceptOnlyFromAmong("auto", "cpu", "memory", "io", "threads", "cpu-time", "processes", "last-active", "receive", "send", "received", "sent", "pid", "name", "tcp", "udp");
        var filter = new Option<string>("--filter") { DefaultValueFactory = _ => "", Description = "Initial public name/PID filter" };
        var tab = new Option<string>("--tab") { DefaultValueFactory = _ => "processes" };
        tab.AcceptOnlyFromAmong([.. WatchState.Tabs, "traffic"]);
        var settingsPath = new Option<string?>("--settings") { Description = "CLI-only preferences .json path; defaults to MacMon/Cli/preferences.json" };
        var noSave = new Option<bool>("--no-save") { Description = "Load saved preferences without saving interactive changes" };
        var defaults = new Option<bool>("--no-settings") { Description = "Use defaults and explicit flags without reading or writing preferences" };
        command.Add(defaults);
        var includePaths = new Option<bool>("--include-paths") { Description = "Include executable paths in local process details" };
        command.Add(includePaths);
        var pinnedOnly = new Option<bool>("--pinned-only") { Description = "Show only process/group pins" };
        command.Add(settingsPath); command.Add(noSave); command.Add(pinnedOnly);
        var recordDirectory = new Option<string?>("--record-directory") { Description = "Explicit CLI-owned folder for resumable resource/process checkpoints and resource trends" };
        var recordRetention = TerminalCommandSupport.Count("--record-retention", "Detailed recording seconds (also bounded by rows/bytes)", 3600, 1, 3600);
        var checkpoint = TerminalCommandSupport.Count("--checkpoint-interval", "Recording checkpoint interval in seconds", 30, 1, 300);
        command.Add(recordDirectory); command.Add(recordRetention); command.Add(checkpoint);
        var appsOnly = new Option<bool>("--apps-only") { Description = "Only executables inside macOS application bundles (including helpers)" };
        command.Add(appsOnly);
        var group = new Option<bool>("--group") { Description = "Initially group the Processes view by exact executable path" };
        group.Aliases.Add("--grouped"); command.Add(group);
        var noColor = new Option<bool>("--no-color");
        var endpoints = new Option<bool>("--include-endpoints") { Description = "Disclose connection addresses and ports" };
        command.Add(top); command.Add(sort); command.Add(filter); command.Add(tab); command.Add(noColor); command.Add(endpoints);
        TerminalCommandSupport.SetAction(command, error, async (parsed, token) =>
        {
            if (parsed.GetValue(recordDirectory) is null && new Option[] { recordRetention, checkpoint }.Any(option => parsed.GetResult(option) is { Implicit: false }))
                throw new ArgumentException("Recording options require --record-directory.");
            var recordingOptions = parsed.GetValue(recordDirectory) is { } folder ?
                new MacWatchRecordingOptions(folder, parsed.GetValue(recordRetention), parsed.GetValue(checkpoint), parsed.GetValue(endpoints)).Validated() : null;
            var store = parsed.GetValue(defaults) ? null : new CliSettingsStore(parsed.GetValue(settingsPath));
            var loaded = store?.Load(); var saved = loaded?.Preferences ?? new CliPreferences();
            if (loaded is { Writable: false }) await error.WriteLineAsync("CLI preferences unavailable or invalid; original preserved and saving disabled. Use settings reset to replace them with a backup.");
            bool Explicit(Option option) => parsed.GetResult(option) is { Implicit: false };
            T Pick<T>(Option<T> option, T value) => Explicit(option) ? parsed.GetValue(option)! : value;
            var activeTab = Pick(tab, saved.Tab);
            if (activeTab == "traffic") activeTab = "connections"; // Legacy launch alias.
            var initialSort = Pick(sort, loaded?.Status == "ok" ? activeTab switch
            { "processes" => saved.ProcessSort, "usage" => saved.UsageSort, "jobs" => saved.JobSort, "connections" => saved.ConnectionSort, _ => "auto" } : "auto");
            if (Explicit(sort) && initialSort == "auto") initialSort = activeTab switch
            { "processes" => "cpu", "usage" => "cpu-time", "jobs" => "cpu", "connections" => "receive", _ => "auto" };
            var configuration = monitoring.Read(parsed);
            if (!monitoring.TrafficExplicit(parsed)) configuration = configuration with { Traffic = saved.TrafficEnabled };
            var options = new WatchOptions(Pick(top, saved.Views.GetValueOrDefault(activeTab)?.Top ?? saved.Top), initialSort, Pick(filter, saved.Views.GetValueOrDefault(activeTab)?.Filter ?? saved.Filter),
                activeTab, Pick(noColor, saved.NoColor), parsed.GetValue(endpoints), configuration == new MacMonitorOptions() ? null : configuration,
                Pick(group, saved.Grouped), Pick(pinnedOnly, saved.Views.GetValueOrDefault(activeTab)?.PinnedOnly ?? saved.PinnedOnly), recordingOptions, Pick(appsOnly, saved.Views.GetValueOrDefault(activeTab)?.AppsOnly ?? saved.AppsOnly), parsed.GetValue(includePaths));
            _ = new WatchState(options, saved);
            return runWatch is not null ? await runWatch(options, token) :
                await RunConfiguredAsync(options, createMonitor, output, error, token, parsed.GetValue(noSave) ? null : store, loaded);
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
        if (!HasInteractiveTerminal(output))
        {
            await error.WriteLineAsync("MacMon watch requires an interactive terminal. Use snapshot --format json for redirected output.");
            return 1;
        }
        var console = CreateConsole(options, output);
        if (!console.Profile.Capabilities.Ansi || !console.Profile.Capabilities.Interactive)
        {
            await error.WriteLineAsync("MacMon watch requires an ANSI interactive terminal.");
            return 1;
        }
        return await RunSessionAsync(options, createMonitor, console, error, token, store, loaded);
    }

    private static bool HasInteractiveTerminal(TextWriter output) => ReferenceEquals(output, Console.Out) &&
        !Console.IsOutputRedirected && !Console.IsInputRedirected && Environment.GetEnvironmentVariable("TERM") != "dumb";

    internal static async Task<int> RunSessionAsync(WatchOptions options, Func<MacMonitor> createMonitor,
        IAnsiConsole console, TextWriter error, CancellationToken token, CliSettingsStore? store = null, CliSettingsSnapshot? loaded = null,
        Action<IAnsiConsole, WatchState, WatchView, WatchSettingsSession?, CancellationToken>? runLoop = null)
    {
        await using var monitor = createMonitor();
        monitor.Configure(options.Monitoring ?? new());
        await using var recording = options.Recording is { } capture ? await MacWatchRecorder.OpenAsync(monitor, capture, token) : null;
        await using var lease = await monitor.Runtime.AcquireAsync(token);
        recording?.Start();
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(token);
        var state = new WatchState(options, loaded?.Preferences);
        var preferences = store is not null && loaded is { Writable: true } ? new WatchSettingsSession(store, state) : null;
        var view = new WatchView(monitor, state, options.IncludeEndpoints, recording, options.IncludePaths);
        try
        {
            (runLoop ?? RunLiveLoop)(console, state, view, preferences, stop.Token);
        }
        finally
        {
            try { await stop.CancelAsync(); await view.FinishAsync(); }
            finally
            {
                await FinishPersistence(recording, preferences, error);
            }
        }
        token.ThrowIfCancellationRequested();
        return recording?.Failure is null ? 0 : 1;
    }

    private static void RunLiveLoop(IAnsiConsole console, WatchState state, WatchView view, WatchSettingsSession? preferences, CancellationToken token)
    {
        TerminalLiveLoop.Run(console, new Text("MacMon · warming up…"), token, () => state.Quit,
            _ => view.Poll(token),
            (key, size) => key is { } value && state.Handle(value, view.PageRows),
            () => FlushPreferences(preferences, view), size => view.Render(size.Width, size.Height, console.Profile.Capabilities.Unicode));
    }

    internal static bool FlushPreferences(WatchSettingsSession? preferences, WatchView view)
    {
        var changed = preferences?.Flush() ?? false;
        view.SettingsSaveFailed = preferences?.Failed == true;
        return changed;
    }

    private static IAnsiConsole CreateConsole(WatchOptions options, TextWriter output)
    {
        var console = AnsiConsole.Create(new AnsiConsoleSettings
        {
            Out = new AnsiConsoleOutput(output),
            Ansi = AnsiSupport.Detect,
            ColorSystem = options.NoColor || Environment.GetEnvironmentVariable("NO_COLOR") is not null
                ? ColorSystemSupport.NoColors : ColorSystemSupport.Detect,
            Interactive = InteractionSupport.Yes
        });
        return console;
    }

    private static async Task FinishPersistence(MacWatchRecorder? recording, WatchSettingsSession? preferences, TextWriter error)
    {
        if (recording is not null)
        {
            await recording.DisposeAsync();
            if (recording.Failure is not null) await error.WriteLineAsync("CLI recording failed; committed evidence was preserved.");
        }
        await FinishPreferences(preferences, error);
    }

    private static async Task FinishPreferences(WatchSettingsSession? preferences, TextWriter error)
    {
        if (preferences is not null)
        {
            preferences.Flush(force: true);
            if (preferences.Failed) await error.WriteLineAsync("CLI preferences were not saved; the existing file is preserved. Check the settings path, size or another watch session.");
        }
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

    internal static ConnectionObservationQueryResult Connections(PublishedFrame current, string filter, int top, bool includeEndpoints = false, bool appsOnly = false, string sort = "pid")
    {
        var frame = MacMonitor.FilterConnections(current.Frame, filter, appsOnly, includeEndpoints, sort);
        return HeadlessQueries.GetConnections(frame, null, null, top == 0 ? Math.Max(1, frame.Connections?.Connections.Count ?? 0) : top);
    }

    internal sealed partial class WatchView(MacMonitor monitor, WatchState state, bool includeEndpoints, MacWatchRecorder? recording = null, bool includePaths = false)
    {
        private PublishedFrame? _current;
        private PublishedUsage? _usage;
        private PublishedFrame[] _history = [];
        private MacResult? _jobs, _displayedJobs, _hardware;
        private Task<MacResult>? _jobsRead, _hardwareRead;
        private long _jobsAttempt;
        private string? _jobsFilter;
        private long _lastTick;
        private string _notice = "Warming up: waiting for a rate baseline";

        internal bool Poll(CancellationToken token)
        {
            var nativeDetails = PollNativeDetails();
            var observed = ObserveFrames();
            if (state.TrafficToggleRequested)
            { state.TrafficToggleRequested = false; monitor.SetTrafficEnabled(state.TrafficEnabled); }
            var jobsCompleted = Complete(ref _jobsRead, ref _jobs);
            if (jobsCompleted && _jobs is not null)
            {
                // An inventory completed after the latest frame must not be assigned to that older frame.
                var sequence = _jobs.Data is MacJobs jobs
                    ? _history.FirstOrDefault(frame => frame.Frame.Full.Timestamp >= jobs.ObservedAtUtc)?.Sequence ?? _latestSequence + 1
                    : _latestSequence + 1;
                _jobHistory.Add((sequence, _jobs));
                if (_jobHistory.Count > 360) _jobHistory.RemoveAt(0);
            }
            if (!state.Paused) _displayedJobs = _jobs;
            var dirty = nativeDetails | (!state.Paused && observed) | jobsCompleted | Complete(ref _hardwareRead, ref _hardware);
            var refresh = state.RefreshRequested;
            state.RefreshRequested = false;
            dirty |= ScheduleQueries(token, refresh);
            var tick = Stopwatch.GetTimestamp();
            if (_lastTick == 0 || Stopwatch.GetElapsedTime(_lastTick, tick).TotalSeconds >= 1)
            { _lastTick = tick; if (!state.Paused) dirty = true; }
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

        private TerminalTable CurrentHardwareTable() => _hardware?.Data is MacHardware hardware ? HardwareTable(hardware) : CliCommand.Table(null, _hardwareRead is not null ? "Loading hardware…" : _hardware?.Status ?? "unavailable");

        private TerminalTable BuildTable(PublishedFrame? current, bool live)
        {
            if (state.Tab == "hardware") return CurrentHardwareTable();
            if (state.Tab == "jobs")
            {
                var inventory = state.HistoricalSequence is { } sequence ? _jobHistory.LastOrDefault(item => item.Sequence <= sequence).Result : state.Paused ? _displayedJobs : _jobs;
                return JobTable(inventory, current);
            }
            if (current is null || !live && !state.Paused)
            {
                var unavailable = current is null ? "Warming up…" : "Live readings unavailable (stale)";
                if (state.Tab == "processes")
                    return CliCommand.Table(state.Grouped ? new MacGroupedProcesses("", []) : Array.Empty<MacProcess>(), "unavailable") with { Note = unavailable };
                return CliCommand.Table(null, unavailable);
            }
            if (state.Tab == "connections") return ConnectionGroups(current);
            if (state.Tab == "processes") return ProcessTable(current);
            if (state.Tab == "usage") return UsageTable(current);
            return CliCommand.Table(null, "Unavailable view");
        }

        private TerminalTable GroupedProcessTable(PublishedFrame current)
        {
            var groups = monitor.ProjectProcessGroups(_history.Where(frame => frame.Sequence <= current.Sequence).Select(frame => frame.Frame.Full).ToArray(), current.Frame.Full,
                state.ProcessSort, "", 200, includeAll: true);
            var members = current.Frame.Full.Processes.GroupBy(monitor.ProcessGroupId)
                .ToDictionary(group => group.Key, group => group.ToArray(), StringComparer.Ordinal);
            var table = CliCommand.Table(groups.Data, groups.Status);
            state.SetProcessSearch(members.ToDictionary(pair => pair.Key, pair => pair.Value.SelectMany(process =>
                new[] { MacText.Safe(process.Name), process.ProcessId.ToString(CultureInfo.InvariantCulture) }).ToArray(), StringComparer.Ordinal));
            return table with
            {
                Rows = table.Rows.Where(row => !state.AppsOnly || members[row.Key].Any(IsApp)).Select(row => row with
                {
                    Grouped = true,
                    Details = "Members: " + string.Join(", ", members[row.Key].Select(p => p.ProcessId)) + "\nResident sum can double-count shared pages.",
                    PinIdentity = ProcessIdentityPolicy.ExactPaths.ExecutableKey(members[row.Key][0]),
                    PinName = row.Cells[0]
                }).ToArray()
            };
        }

        private TerminalTable ProcessTable(PublishedFrame current)
        {
            if (state.Grouped) return GroupedProcessTable(current);
            var processHistory = _history.Where(frame => frame.Sequence <= current.Sequence).ToArray();
            var processes = Processes(processHistory, current, state.ProcessSort, "", 0);
            if (state.AppsOnly)
            {
                var apps = current.Frame.Full.Processes.Where(IsApp).Select(p => p.Identity).ToHashSet();
                processes = processes.Where(p => apps.Contains(new(p.Identity.Pid, long.Parse(p.Identity.StartToken, CultureInfo.InvariantCulture), ProcessLifetimeDomain.UnixMicroseconds))).ToArray();
            }
            var report = CliCommand.Table(processes, "ok");
            var processRows = report.Rows.Select((row, i) => row with
            {
                Key = $"{processes[i].Identity.Domain}:{processes[i].Identity.Pid}:{processes[i].Identity.StartToken}",
                PinIdentity = current.Frame.Full.Processes.FirstOrDefault(p => p.ProcessId == processes[i].Identity.Pid && p.CreationTicks.ToString(CultureInfo.InvariantCulture) == processes[i].Identity.StartToken) is { ImagePath.Length: > 0 } owner ? ProcessIdentityPolicy.ExactPaths.ExecutableKey(owner) : $"{processes[i].Identity.Domain}:{processes[i].Identity.Pid}:{processes[i].Identity.StartToken}",
                PinName = processes[i].Name,
                Process = current.Frame.Full.Processes.FirstOrDefault(p => p.ProcessId == processes[i].Identity.Pid && p.CreationTicks.ToString(CultureInfo.InvariantCulture) == processes[i].Identity.StartToken && p.LifetimeDomain.ToString() == processes[i].Identity.Domain),
                Details = ProcessDetails(current.Frame.Full.Processes.FirstOrDefault(p => p.Identity == new ProcessLifetimeIdentity(processes[i].Identity.Pid, long.Parse(processes[i].Identity.StartToken, CultureInfo.InvariantCulture), ProcessLifetimeDomain.UnixMicroseconds)), current.Frame.Full.Timestamp, includePaths)
            }).ToArray();
            state.SetProcessSearch(processRows.Select((row, index) => (row.Key, Terms: new[] { processes[index].Name,
                    processes[index].Identity.Pid.ToString(CultureInfo.InvariantCulture) })).ToDictionary(row => row.Key, row => row.Terms, StringComparer.Ordinal));
            return report with
            {
                Rows = processRows,
                Note = "CPU/I/O: observed 5-second averages · resident bytes · unavailable — · full lifetime identity"
            };
        }

        private TerminalTable UsageTable(PublishedFrame current)
        {
            var usage = DisplayUsage(current, out var scope);
            if (usage is null) return CliCommand.Table(null, scope);
            if (state.AppsOnly) usage = usage with { Apps = usage.Apps.Where(app => app.ImagePath.Contains(".app/Contents/MacOS/", StringComparison.Ordinal)).ToArray() };
            var query = HeadlessQueries.GetUsage(usage, Array.IndexOf(WatchState.UsageSorts, state.UsageSort) switch
            { 2 => 3, 3 => 4, var index => index }, state.Filter, state.Top == 0 ? Math.Max(1, usage.Apps.Count) : state.Top);
            var apps = query.Apps.Select(app => new MacUsageEntry(MacText.Safe(app.AppName.Length > 0 ? app.AppName : app.Name),
                app.CpuTicks, app.IoBytes, app.Lifetimes, app.Running)).ToArray();
            var table = CliCommand.Table(new MacUsage(query.SinceUtc, scope, apps), "ok");
            return table with
            {
                Columns = table.Columns.Concat(["Share %", "Last active"]).ToArray(),
                Rows = table.Rows.Select((row, i) => row with
                {
                    Key = query.Apps[i].Key,
                    Cells = row.Cells.Concat([query.MachineBusyTicks > 0 ? Number(query.Apps[i].CpuTicks * 100d / query.MachineBusyTicks) : "—",
                        query.Apps[i].LastActive?.Timestamp.ToLocalTime().ToString("T", CultureInfo.InvariantCulture) ?? "—"]).ToArray()
                }).ToArray()
            };
        }

        private bool ScheduleQueries(CancellationToken token, bool refresh)
        {
            var dirty = false;
            if (state.Tab == "jobs" && _jobsRead is null && (refresh || state.Filter != _jobsFilter || _jobsAttempt == 0 ||
                Stopwatch.GetElapsedTime(_jobsAttempt).TotalSeconds >= 5))
            {
                _jobsAttempt = Stopwatch.GetTimestamp();
                _jobsFilter = state.Filter;
                _jobsRead = monitor.JobsAsync("", 200, token, includeAll: true);
                dirty = true;
            }
            if (state.Tab == "hardware" && _hardwareRead is null && (_hardware is null || refresh))
            { _hardwareRead = monitor.HardwareAsync(token); dirty = true; }
            return dirty;
        }

        private static string Number(double? number) => number?.ToString("0.#", CultureInfo.InvariantCulture) ?? "—";
    }
}

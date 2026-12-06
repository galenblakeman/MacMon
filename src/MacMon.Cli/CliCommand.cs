using System.CommandLine;
using System.Globalization;
using System.Text.Json;
using MacMon.Runtime;
using MonCore.Terminal;

namespace MacMon.Cli;

public static class CliCommand
{
    public static RootCommand Create(Func<MacMonitor>? createMonitor = null, TextWriter? output = null, TextWriter? error = null,
        Func<WatchOptions, CancellationToken, Task<int>>? runWatch = null)
    {
        output ??= Console.Out; error ??= Console.Error;
        createMonitor ??= () => new MacMonitor();
        var root = new RootCommand("MacMon macOS monitoring. Null readings are unavailable; CPU uses total machine capacity. Watch preferences are CLI-only. Global --language LANG selects terminal labels/help (en, es, de, fr, ja, ko, pl, pt-BR, ru, zh-Hans).");
        root.Add(InteractiveWatch.CreateCommand(createMonitor, output, error, runWatch));
        foreach (var name in new[] { "snapshot", "processes", "process", "connections", "usage", "hardware", "sample", "devices", "sensors", "traffic" })
        {
            var command = new Command(name, Description(name));
            var monitoring = new MonitoringOptions(command, sensors: name == "sensors", traffic: name == "traffic");
            var format = CliCsv.Format();
            var group = new Option<bool>("--group") { Description = "Combine exact executable paths; resident bytes are a sum, not unique physical memory" };
            if (name is "snapshot" or "processes") command.Add(group);
            var appsOnly = new Option<bool>("--apps-only") { Description = "Only executables in macOS application bundles, including helpers" };
            if (name is "snapshot" or "processes" or "connections" or "usage" or "traffic") command.Add(appsOnly);
            group.Aliases.Add("--grouped");
            var noColor = new Option<bool>("--no-color") { Description = "Disable terminal colors" };
            command.Add(format); command.Add(noColor);
            var top = TerminalCommandSupport.Count("--top", "Maximum rows", name == "connections" ? 20 : name == "snapshot" ? 10 : 20, 0, 1000);
            var filter = new Option<string>("--filter") { DefaultValueFactory = _ => "", Description = "Public name or PID filter (up to 256 characters)" };
            var sort = new Option<string>("--sort") { DefaultValueFactory = _ => name == "usage" ? "cpu-time" : name == "traffic" ? "receive" : name == "connections" ? "pid" : "cpu" };
            sort.AcceptOnlyFromAmong(name == "usage" ? ["cpu-time", "io", "processes", "last-active"] :
                name == "traffic" ? ["receive", "send", "received", "sent"] : name == "connections" ? ["pid", "name"] : ["cpu", "memory", "io", "threads"]);
            var pid = new Option<int?>("--pid") { Description = "Positive process ID" };
            var start = new Option<string?>("--expected-start-token") { Description = "Opaque token from a prior process result" };
            var domain = new Option<string?>("--expected-domain") { Description = "UnixMicroseconds, paired with expected start token" };
            var endpoints = new Option<bool>("--include-endpoints") { Description = "Disclose connection addresses and ports" };
            var duration = TerminalCommandSupport.Count("--duration", "Observation duration in seconds", 5, 1, 60);
            var interval = TerminalCommandSupport.Count("--interval", "Output interval dividing duration", 1, 1, 10);
            var wait = TerminalCommandSupport.Count("--wait", "Seconds to allow native sensor acquisition", 3, 0, 10);
            if (name is "snapshot" or "processes" or "connections" or "usage" or "jobs" or "traffic") command.Add(top);
            if (name is "snapshot" or "processes" or "connections" or "usage" or "jobs" or "traffic") command.Add(filter);
            if (name is "snapshot" or "processes" or "connections" or "usage" or "traffic") command.Add(sort);
            if (name is "process" or "connections" or "sample" or "traffic")
            { command.Add(pid); command.Add(start); command.Add(domain); }
            if (name == "process") pid.Required = true;
            if (name == "connections") command.Add(endpoints);
            if (name is "usage" or "sample" or "traffic") command.Add(duration);
            if (name == "sensors") command.Add(wait);
            if (name == "sample") command.Add(interval);
            TerminalCommandSupport.SetAction(command, error, async (parsed, token) =>
            {
                await using var monitor = createMonitor();
                monitor.Configure(monitoring.Read(parsed));
                var result = name switch
                {
                    "snapshot" or "processes" when parsed.GetValue(group) => await monitor.GroupedSnapshotAsync(parsed.GetValue(sort)!, parsed.GetValue(filter)!, parsed.GetValue(top), token, terminal: true, appsOnly: parsed.GetValue(appsOnly)),
                    "snapshot" or "processes" => await monitor.SnapshotAsync(parsed.GetValue(sort)!, parsed.GetValue(filter)!, parsed.GetValue(top), token, terminal: true, appsOnly: parsed.GetValue(appsOnly)),
                    "process" => await monitor.ProcessAsync(parsed.GetValue(pid)!.Value, parsed.GetValue(start), parsed.GetValue(domain), token),
                    "connections" => await monitor.ConnectionsAsync(parsed.GetValue(pid), parsed.GetValue(start), parsed.GetValue(domain), parsed.GetValue(top), parsed.GetValue(endpoints), token, terminal: true, appsOnly: parsed.GetValue(appsOnly), filter: parsed.GetValue(filter)!, sort: parsed.GetValue(sort)!),
                    "usage" => await monitor.UsageAsync(parsed.GetValue(sort)!, parsed.GetValue(filter)!, parsed.GetValue(top), parsed.GetValue(duration), token, terminal: true, appsOnly: parsed.GetValue(appsOnly)),
                    "jobs" => await monitor.JobsAsync(parsed.GetValue(filter)!, parsed.GetValue(top), token, terminal: true),
                    "hardware" => await monitor.HardwareAsync(token),
                    "devices" => await monitor.DevicesAsync(token),
                    "sensors" => await monitor.SensorsAsync(parsed.GetValue(wait), token),
                    "traffic" => await monitor.TrafficAsync(parsed.GetValue(sort)!, parsed.GetValue(filter)!, parsed.GetValue(top),
                        parsed.GetValue(duration), parsed.GetValue(pid), parsed.GetValue(start), parsed.GetValue(domain), token, terminal: true, appsOnly: parsed.GetValue(appsOnly)),
                    _ => await monitor.PerformanceAsync(parsed.GetValue(duration), parsed.GetValue(interval), parsed.GetValue(pid), parsed.GetValue(start), parsed.GetValue(domain), token)
                };
                if (name == "processes") result = result with { Data = result.Data switch
                { MacGroupedSnapshot grouped => grouped.Processes, MacSnapshot snapshot => snapshot.Processes, _ => null } };
                return await WriteAsync(result, monitor, output, parsed.GetValue(format)!, parsed.GetValue(noColor));
            }, _ => "MacMon: invalid input or collection failed. Use --help for supported options.");
            root.Add(command);
        }
        EvidenceCommands.Add(root, createMonitor, output, error);
        ArchiveCommands.Add(root, createMonitor, output, error);
        ExportCommand.Add(root, createMonitor, output, error);
        SettingsCommand.Add(root, output, error);
        JobsCommand.Add(root, createMonitor, output, error);
        RecordCommand.Add(root, createMonitor, output, error);
        UpdateCommand.Add(root, output, error);
        CrashCommand.Add(root, createMonitor, output, error);
        InvestigationCommands.Add(root, createMonitor, output, error);
        root.Add(new Option<string?>("--language") { Recursive = true, Description = "Display language; command names and stored identifiers remain invariant" });
        CliCommandLocalization.Apply(root);
        return root;
    }

    internal static async Task<int> WriteAsync(MacResult result, MacMonitor monitor, TextWriter output, string format, bool noColor)
    {
        var fresh = result.Publication is { } p && monitor.Runtime.IsFresh(p);
        var data = fresh || result.Historical ? result.Data : null;
        var status = !fresh && !result.Historical && result.Status == "ok" ? "unavailable" : result.Status;
        var observedAt = data switch
        { MacHardware hardware => hardware.ObservedAtUtc, MacJobs jobs => jobs.ObservedAtUtc, MacJobMetricsReport jobs => jobs.ObservedAtUtc,
            _ => result.Publication?.Frame.Full.Timestamp ?? monitor.Runtime.UtcNow };
        var freshness = result.Freshness ?? (result.Historical && result.Publication is null ? "onDemand" :
            fresh ? "current" : result.Publication is null ? "unavailable" : "stale");
        if (format == "csv")
            CliCsv.Write(output, result with { Data = data, Status = status }, observedAt, freshness);
        else if (format == "json")
            await output.WriteLineAsync(JsonSerializer.Serialize(new
            {
                schemaVersion = 1, source = "MacMon.Cli", timestampUtc = observedAt.ToUniversalTime(),
                status, freshness,
                collectionIntervalSeconds = result.Publication?.Frame.Full.IntervalSeconds ?? 0,
                isGap = result.IsGap ?? result.Publication?.Frame.Full.IsGap ?? !result.Historical,
                unavailableProcesses = result.Publication?.Frame.Full.UnavailableProcesses ?? 0,
                collectionError = result.Publication?.Frame.Error?.ToString(),
                result.Truncated, returnedCount = data is null ? 0 : result.Count, data
            }, new JsonSerializerOptions(JsonSerializerDefaults.Web) { WriteIndented = true }));
        else if (data is MacHardware hardware)
        {
            var report = InteractiveWatch.HardwareTable(hardware);
            TerminalAppearance.RenderReport(report, output, noColor);
            foreach (var row in report.Rows)
            {
                await output.WriteLineAsync(row.Cells[0]);
                foreach (var line in row.Details.Split('\n')) await output.WriteLineAsync(TerminalText.SafeText(line));
            }
        }
        else if (data is MacInvestigation investigation) InvestigationReport.Render(investigation, output, noColor);
        else TerminalAppearance.RenderReport(Table(data, status), output, noColor);
        return status == "ok" ? 0 : 1;
    }

    private static string Description(string name) => name switch
    {
        "snapshot" => "Current resources and processes; disk percent is estimated I/O activity, GPU is device-wide",
        "processes" => "Current process lifetimes with resident memory and CPU as percent of machine capacity",
        "process" => "One PID; expected identity rejects PID reuse",
        "connections" => "Partial TCP/UDP inventory; endpoints omitted by default",
        "usage" => "Observe host-local CPU time and I/O; not GUI or lifetime totals",
        "jobs" => "Launchd jobs in the caller's bootstrap context only",
        "hardware" => "Mac hardware specifications without volume labels, paths or addresses",
        "devices" => "Discover stable disk, network and GPU selection IDs; unavailable manual choices do not fall back",
        "sensors" => "Read native hardware temperatures and fan RPM; starts read-only helpers for this command",
        "traffic" => "Observe native per-app TCP/UDP bytes across all interfaces; not lifetime or selected-adapter totals",
        _ => "Bounded performance observation with weighted coverage"
    };

    internal static TerminalTable Table(object? data, string status)
    {
        if (data is MacRecordingSummary recording) return new(["Output", "Mode", "Metric", "Observations", "Limited"],
            [new("recording", [recording.OutputPath, recording.Mode, recording.Metric, recording.Observations.ToString(CultureInfo.InvariantCulture),
                recording.Limited.ToString()], "")], recording.Scope);
        if (data is MacCrashReport crashes) return new(["Application", "Kind", "Category", "Count", "First UTC", "Last UTC"],
            crashes.Groups.Select(group => new TerminalRow(group.Signature, [group.Application, group.Kind, group.Category, group.Count.ToString(), group.FirstUtc.ToString("O"), group.LastUtc.ToString("O")], "")).ToArray(),
            $"Native diagnostic reports · limited: {crashes.Limited} · coverage: {string.Join(", ", crashes.Coverage.Select(c => c.Source + " " + c.Status))}");
        if (data is MacInvestigation investigation) return new(["Metric", "Selected UTC", "Value", "Peak", "Observations", "Gaps"],
            [new("selection", [investigation.Metric, investigation.SelectedUtc.ToString("O"), Number(investigation.SelectedValue), Number(investigation.Peak), investigation.Observations.ToString(), investigation.Gaps.ToString()], "")],
            "Historical before/during/after and process changes are available in JSON/CSV.");
        if (data is MacIncidentComparison comparison) return new(["Metric", "First average", "Second average", "Average change", "Peak change"],
            [new("comparison", [comparison.Metric, Number(comparison.First.Average), Number(comparison.Second.Average), Number(comparison.AverageChange), Number(comparison.PeakChange)], "")]);
        if (data is CsvExportSummary export) return new(["Output", "Kind", "Observations", "Rows"],
            [new TerminalRow("export", [export.OutputPath, export.Kind, export.Observations.ToString(CultureInfo.InvariantCulture),
                export.Rows.ToString(CultureInfo.InvariantCulture)], "")], "CSV committed atomically; source evidence preserved.");
        if (data is MacGroupedSnapshot groupedSnapshot) return Table(groupedSnapshot.Processes, status) with
        { Note = $"CPU {Number(groupedSnapshot.System.CpuPercent)}% machine · " + groupedSnapshot.Processes.Scope };
        if (data is MacGroupedProcesses grouped) return new(["Name", "Members", "CPU % machine", "Resident sum bytes", "I/O sum bytes/s", "Threads"],
            grouped.Groups.Select(group => new TerminalRow(group.GroupId, [group.Name, group.MemberCount.ToString(CultureInfo.InvariantCulture),
                Number(group.CpuPercent), group.ResidentBytes?.ToString(CultureInfo.InvariantCulture) ?? "—", Number(group.IoBytesPerSecond),
                group.Threads?.ToString(CultureInfo.InvariantCulture) ?? "—"], "")).ToArray(), grouped.Scope);
        if (data is MacDetailedHistory history) return new(["Index", "UTC", "Gap", "CPU % machine", "Retained processes"],
            history.Points.Select(point => new TerminalRow(point.Index.ToString(), [point.Index.ToString(), point.TimestampUtc.ToString("O"),
                point.IsGap.ToString(), Number(point.System.CpuPercent), point.RetainedProcessCount.ToString()], "")).ToArray(),
            $"Historical · next offset {history.NextOffset?.ToString() ?? "none"} · investigation {history.InvestigationStatus}. {history.OmittedData}");
        if (data is MacHistoricalEvents events) return new(["UTC", "Source", "Kind", "Application"],
            events.Events.Select((item, index) => new TerminalRow(index.ToString(), [item.TimestampUtc.ToString("O"), item.Source,
                item.Kind, item.Application ?? "—"], "")).ToArray(),
            $"Coverage {string.Join(", ", events.Coverage.Select(row => row.Source + ": " + row.Status))}; source limited {events.SourceLimited}; next offset {events.NextOffset?.ToString() ?? "none"}");
        if (data is MacDiagnosis diagnosis) return new(["Finding", "Evidence", "Next check"],
            diagnosis.Findings.Select(item => new TerminalRow(item.Code, [item.Code, item.Summary, item.NextCheck], "")).ToArray(),
            $"{diagnosis.Verdict} · {diagnosis.Source} · {diagnosis.Observations} observations · {diagnosis.GapObservations} gaps. Coverage: {string.Join(", ", diagnosis.Coverage.Select(row => row.Source + ": " + row.Status))}. {diagnosis.Limitations}");
        if (data is MacDevices devices) return new(["Kind", "ID", "Name"],
            devices.Disks.Select(device => (Kind: "Disk", Device: device)).Concat(devices.Interfaces.Select(device => (Kind: "Interface", Device: device)))
                .Concat(devices.Gpus.Select(device => (Kind: "GPU", Device: device))).Select(pair => new TerminalRow(pair.Device.Id,
                    [pair.Kind, pair.Device.Id, pair.Device.Name], "")).ToArray(),
            $"Primary {devices.PrimaryMode}; second {devices.SecondaryMode}; interface {devices.ObservedInterfaceId ?? "unavailable"}; GPU {devices.ObservedGpuId ?? "unavailable"}");
        if (data is MacSensors sensors) return new(["Sensor", "Reading", "State"],
            new[] { new TerminalRow("cpu", ["CPU °C", Number(sensors.Cpu?.Celsius), sensors.Status], ""),
                new TerminalRow("gpu", ["GPU °C", Number(sensors.Gpu?.Celsius), sensors.GpuAssociation], ""),
                new TerminalRow("disk", ["Disk °C", Number(sensors.PrimaryDisk.Celsius), sensors.PrimaryDisk.Status], ""),
                new TerminalRow("disk2", ["Disk 2 °C", Number(sensors.SecondaryDisk.Celsius), sensors.SecondaryDisk.Status], "") }
                .Concat(sensors.Fans.Select(fan => new TerminalRow(fan.Id, [fan.Name + " RPM", Number(fan.Rpm), "observed"], ""))).ToArray(),
            $"Sensor state {sensors.Status}; fresh {sensors.Fresh}; fanless {(sensors.Fanless.HasValue ? sensors.Fanless.Value.ToString() : "unknown")}; acquired {sensors.ObservedAtUtc:O}");
        if (data is MacTraffic traffic) return new(["PID", "Name", "Current", "Received B", "Sent B", "RX B/s", "TX B/s"],
            traffic.Processes.Select(entry => new TerminalRow(entry.SegmentId, [entry.Identity.Pid.ToString(), entry.Name,
                entry.IsCurrent.ToString(), entry.ReceivedBytes.ToString(), entry.SentBytes.ToString(), Number(entry.ReceiveBytesPerSecond), Number(entry.SendBytesPerSecond)], "")).ToArray(),
            $"Session {traffic.SessionId}; fresh {traffic.Fresh}; {traffic.Quality}; gaps {traffic.IncompleteReasons}. {traffic.Scope}");
        if (data is MacArchivedUsage archived) return new(["Name", "CPU ticks (100 ns)", "I/O bytes", "Daily lifetimes"],
            archived.Apps.Select((app, i) => new TerminalRow(i.ToString(), [app.Name, app.CpuTicks.ToString(), app.IoBytes.ToString(), app.DailyLifetimeObservations.ToString()], "")).ToArray(),
            $"Historical {archived.StartDate}–{archived.EndDate} ({archived.TimeZone}) · observed {archived.ObservedSeconds:0.#} s · coverage {archived.Coverage:P1}");
        if (data is MacResourceTrends trends) return new(["UTC minute", "Average", "Peak", "Observed s", "Continuity"],
            trends.Points.Select(point => new TerminalRow(point.MinuteUtc.ToString("O"), [point.MinuteUtc.ToString("O"), Number(point.Average), Number(point.Peak), Number(point.ObservedSeconds), point.Continuity], "")).ToArray(),
            $"Historical {trends.Metric} · {trends.Unit} · {trends.Aggregation} · coverage {trends.Coverage:P1} · next before {trends.NextBeforeUtc:O}");
        if (data is MacIncidentList library) return new(["Filename", "Modified UTC", "Bytes"],
            library.Files.Select(file => new TerminalRow(file.FileName, [file.FileName, file.ModifiedAtUtc.ToString("O"), file.Bytes.ToString()], "")).ToArray(),
            $"Historical incident library · scan limited: {library.ScanLimited} · omitted unsafe names: {library.OmittedNames}");
        if (data is MacIncident incident) return new(["Index", "UTC", "Gap", "CPU % machine", "Process rows"],
            incident.Points.Select(point => new TerminalRow(point.Index.ToString(), [point.Index.ToString(), point.TimestampUtc.ToString("O"), point.IsGap.ToString(), Number(point.System.CpuPercent), point.Processes.Count.ToString()], "")).ToArray(),
            $"Historical {incident.TotalObservations} observations · saved selection {incident.SavedSelectedIndex} · next offset {incident.NextOffset?.ToString() ?? "none"}. Use JSON for process details. {incident.OmittedData}");
        if (data is MacSnapshot snapshot)
            return Processes(snapshot.Processes) with { Note = $"CPU {Number(snapshot.System.CpuPercent)}% · Memory {snapshot.System.MemoryUsedBytes} bytes · GPU {Number(snapshot.System.GpuDevicePercent)}% device · Disk {Number(snapshot.System.DiskEstimatedActivityPercent)}% estimated I/O activity" };
        if (data is IReadOnlyList<MacProcess> processes) return Processes(processes);
        if (data is MacProcess process) return Processes([process]);
        if (data is MacJobs jobs) return new(["Label", "PID", "Last exit", "Start token"],
            jobs.Jobs.Select(job => new TerminalRow(job.Label, [job.Label, job.Pid?.ToString() ?? "—", job.LastExitStatus.ToString(), job.Identity?.StartToken ?? "—"], "")).ToArray(), jobs.Scope);
        if (data is MacConnections connections) return new(["PID", "Name", "Protocol", "State", "Local", "Remote"],
            connections.Connections.Select((c, i) => new TerminalRow(i.ToString(), [c.Pid.ToString(), c.Name ?? "—", c.Protocol, c.State ?? "—", Endpoint(c.LocalAddress, c.LocalPort), Endpoint(c.RemoteAddress, c.RemotePort)], "")).ToArray(),
            $"Incomplete: {connections.Incomplete}; scan limited: {connections.ScanLimitReached}; endpoints included: {connections.EndpointsIncluded}");
        if (data is MacUsage usage) return new(["Name", "CPU ticks (100 ns)", "I/O bytes", "Lifetimes", "Running"],
            usage.Apps.Select((app, i) => new TerminalRow(i.ToString(), [app.Name, app.CpuTicks.ToString(), app.IoBytes.ToString(), app.Lifetimes.ToString(), app.Running.ToString()], "")).ToArray(), usage.Scope);
        if (data is MacPerformance performance) return new(["Metric", "Average", "Unit", "Coverage"], performance.Metrics.Select(pair => new TerminalRow(pair.Key,
            [pair.Key, Number(pair.Value.Average), pair.Value.Unit, Number(pair.Value.Coverage)], "")).ToArray(), $"Observed {performance.ActualDurationSeconds:F1} seconds");
        if (data is MacHardware hardware) return new(["Specification", "Value"],
            new[] { ("Model", hardware.Model), ("Processor", hardware.Processor), ("Logical cores", hardware.LogicalCores?.ToString()),
                ("Memory bytes", hardware.MemoryBytes?.ToString()), ("macOS", hardware.OsVersion) }
                .Select(pair => new TerminalRow(pair.Item1, [pair.Item1, pair.Item2 ?? "—"], "")).ToArray(),
            "Unavailable sections: " + string.Join(", ", hardware.UnavailableSections));
        return new(["Status"], [new TerminalRow("status", [status], "")]);
    }

    private static TerminalTable Processes(IReadOnlyList<MacProcess> processes) => new(
        ["PID", "Name", "CPU % machine", "Resident bytes", "I/O bytes/s", "Threads", "Start token"],
        processes.Select(p => new TerminalRow(p.Identity.Pid.ToString(), [p.Identity.Pid.ToString(), p.Name,
            Number(p.CpuPercent), p.ResidentBytes?.ToString() ?? "—", Number(p.IoBytesPerSecond), p.Threads?.ToString() ?? "—", p.Identity.StartToken], "")).ToArray(),
        "Null/unavailable readings show —. Identity domain: UnixMicroseconds.");

    private static string Number(double? value) => value?.ToString("0.##", CultureInfo.InvariantCulture) ?? "—";
    private static string Endpoint(string? address, int? port) => address is null ? "—" :
        address.Contains(':') ? $"[{address}]:{port}" : $"{address}:{port}";
}

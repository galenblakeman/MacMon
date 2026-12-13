# MacMon MCP guide

[All guides](USER-GUIDE.md) · [MacMon App](APP.md) · [MacMon CLI](CLI.md)

`MacMon.Mcp` exposes local macOS monitoring and saved evidence to compatible agents over stdin/stdout. It runs as your user, independently of the desktop app. Diagnostic queries are read-only; explicit recording tools can create new local incident files. There are no process-control, launchd-control or GUI-preference tools.

## Set up the server

Download `MacMon.Mcp-VERSION-osx-arm64.zip` (Apple Silicon) or
`MacMon.Mcp-VERSION-osx-x64.zip` (Intel) from
[MacMon releases](https://github.com/galenblakeman/MacMon/releases). Official MCP
packages start with version 6.0.2 and are Developer ID signed and notarized.
Verify the accompanying `.sha256` file, then extract the ZIP into a permanent folder:

```sh
shasum -a 256 -c MacMon.Mcp-VERSION-osx-arm64.zip.sha256
```

Run this beside the ZIP and checksum, replacing the version and architecture.

Use a self-contained host for your Mac: `osx-arm64` for Apple Silicon or `osx-x64` for Intel. Keep the complete published directory, including native collectors and sensor helpers. A self-contained build needs no separate .NET runtime or desktop installation.

For development hosts, follow [build and run](CLI-MCP.md#build-and-run) and [development publishing](CLI-MCP.md#verification-and-development-publishing). Development hosts are ad-hoc signed. MCP has no background updater: stop the client session, extract the new package into a fresh folder, and update the command path before reconnecting. MacMon requires macOS 15 or later. Local native validation covers an M2 Pro on macOS 26.6.2; native Apple Silicon and Intel release runners pass signed stdio smokes. Physical Intel and macOS 15 acceptance outside CI remains outstanding. See [published package acceptance](RELEASING.md#portable-mcp-packages).

In your MCP client's local-server settings, choose stdio transport, set **command** to the absolute path to `MacMon.Mcp`, and set **arguments** to an empty list. A client using the common `mcpServers` JSON layout would use:

```json
{
  "mcpServers": {
    "macmon": {
      "command": "/absolute/path/to/MacMon.Mcp",
      "args": []
    }
  }
}
```

Client configuration formats differ; use those same command and argument values in your client's supported format. Run the executable directly, with no shell redirection or startup banner. The server reserves stdout for protocol messages and sends diagnostics to stderr. It stops when stdin closes. Restart the client connection after changing the executable or startup arguments.

After connecting, confirm that the client discovers 26 tools, then request `get_system_snapshot` and inspect its status, freshness and coverage. A successful connection does not guarantee every native counter is available.

MCP traffic remains opt-in, independently of CLI watch preferences. To opt in to sensors and per-process traffic, set `args` to `["--sensors", "--traffic"]`. Optional `--disk`, `--disk2`, `--interface` and `--gpu` arguments take exact IDs from `get_monitored_devices`. Device configuration is fixed when collection first starts; restart the server to change it. A selected physical disk is needed for supported disk temperatures. Neither provider installs a service or requests administrator access.

## Start with a symptom

| Ask your agent | Useful evidence |
| --- | --- |
| “Use MacMon to check why my Mac is slow right now.” | `diagnose_system` with `symptom: slow`, then a bounded performance sample and process contributors if needed. |
| “What happened around 2:15 p.m. today, UTC−06:00?” | A timestamp with its UTC offset, retained session/detail history, saved incidents and minute trends. |
| “Does this app keep crashing?” | Native crash recurrence and diagnostic-report coverage, grouped by signature. |
| “Compare these two saved MacMon incidents.” | `compare_incident_bundles` with two absolute `.mmincident` paths and a common metric. |

Ask for the timestamp, units, source and observed coverage behind each conclusion. A high reading shows activity; it does not by itself prove a cause. Missing saved history can leave an earlier slowdown unexplained. Native macOS events differ from Windows event logs, and report availability depends on permissions and retention.

## Choose the evidence

1. **Current activity:** begin with `get_system_snapshot` or `diagnose_system`, then `sample_performance` for a bounded interval. Use `list_processes` and `get_process_details` to inspect contributors. Follow full lifetime identities when a PID must remain tied to one process.
2. **Earlier activity:** check `get_recorder_status`, then query `get_detailed_history` or `get_resource_trend_summary`. `get_performance_history` reads only this MCP process's recent retained frames; it does not start collection. Saved desktop evidence can be read even while the desktop is closed.
3. **Keep the next occurrence:** agree on an explicit new local filename or an existing output folder before asking the agent to record. Use `record_incident` for one recording or `start_incident_watch` for a bounded background watch. Inspect status and stop it when finished.

Each host owns its own live Usage and traffic session. Live collection stops after 30 seconds idle and warms up on a later request. A running background watcher holds collection active until it stops. Saved-evidence tools do not repair files, acquire GUI writer ownership or substitute live readings for missing history.

## Available tools

Tool discovery supplies exact parameter names, defaults and validation bounds. The server exposes 26 tools:

| Tool | Use |
| --- | --- |
| `get_system_snapshot` | Current resources and leading processes. |
| `list_processes` | Rank/filter observed processes, with bounded results. |
| `get_process_details` | Inspect one process; expected lifetime fields reject PID reuse. |
| `get_network_connections` | Observed TCP/UDP endpoints and scan coverage; addresses/ports require explicit opt-in. |
| `get_hardware_info` | Native inventory, omitting private hardware identifiers and paths. |
| `get_usage` | This host's observed live accounting period. |
| `list_jobs` | Loaded launchd jobs in the caller's bootstrap context, with verified process metrics where available. |
| `sample_performance` | Bounded resource/process observations. |
| `get_usage_history` | Committed daily desktop Usage with calendar and coverage information. |
| `get_resource_trends` | Page saved minute aggregates for one resource. |
| `list_incident_bundles` | List the default incident library or an explicit folder. |
| `read_incident_bundle` | Read saved observations from a Mac incident. |
| `get_monitored_devices` | Discover exact disk, interface and GPU IDs and selection state. |
| `get_hardware_sensors` | Optional native temperatures/fans; requires server `--sensors`. |
| `get_process_network_traffic` | Optional per-process observed traffic; requires server `--traffic`. |
| `get_detailed_history` | Page committed desktop detail over at most one hour, including bounded contributors. |
| `get_historical_events` | Bounded native diagnostic reports and unified-log evidence with coverage. |
| `diagnose_system` | Mac-specific slow/freeze/crash triage using available live or saved evidence. |

The remaining investigation and recording tools have these bounds:

| Tool | Contract |
| --- | --- |
| `get_recorder_status` | Reads the committed trend archive's retained bounds, last observed minute, file write time and CPU coverage over the previous complete hour. Optional absolute `filePath`. `hasRecentObservations` means an observed minute ended within two minutes; it does not prove the GUI is running. Missing/malformed archives return `unavailable`. |
| `get_resource_trend_summary` | `metrics`: 1–16 distinct supported Mac trend names; minute-aligned `startUtc` inclusive / `endUtc` exclusive spanning 1–168 whole hours. Reads one committed snapshot for every metric; returns whole-window coverage, weighted averages, peaks and target changes without minute pages. Thermal values retain peak semantics; mixed targets have no combined average. Optional absolute `filePath`. |
| `get_performance_history` | Reads this MCP process's last 120 frames without starting sampling or extending the idle timeout. `seconds`: 1–120, `top`: 1–20; sorts cpu/memory/io/threads. Optional exact lifetime filtering requires all of `pid`, `expectedStartToken`, `expectedDomain` and bypasses rankings. Retains resource observations with empty process rows when the target was absent. Gaps and retained/requested bounds are explicit. |
| `record_incident` | Required absolute new `.mmincident` `filePath`, existing parent; never overwrites. `metric` is a supported Mac system or scoped capture metric (see below). Without `threshold`, `durationSeconds` is 1–300 and selection is the observed resource peak. With a threshold, duration is a 1–3600 second trigger deadline; `holdSeconds` is 1–300, no greater than duration. Saves a 30-second lead-in and up to 15-second follow-up, subject to observed coverage/budgets. No trigger returns `notTriggered` without an incident. Cancellation discards incomplete captures. |
| `compare_incident_bundles` | Two distinct absolute Mac incident paths. Optional common `metric`, required when saved selections differ. Reports observed arithmetic averages, peaks, gaps and adjacent ten-second windows around each selection. Deltas are second minus first; process lifetimes are never joined across recordings. |
| `start_incident_watch` | Starts one background threshold watch for this MCP session in an explicit existing absolute `folder`, with system or scoped `metric`, `threshold`, `holdSeconds` (1–300), `maximumSeconds` (1–3600, including follow-up) and `maxCaptures` (1–20). Never overwrites or prunes. Stops at deadline/count; incomplete post-trigger captures are discarded. |
| `get_incident_watch_status` | Reads idle/running/completed/stopped/unavailable state, saved count, last filename and start time. Does not sample or reveal the output folder. |
| `stop_incident_watch` | Cancels and awaits the session watcher, discarding incomplete captures and preserving completed files. Server shutdown also cancels and awaits it. |


## Record and watch incidents

For a one-minute app-memory threshold capture, the agent can call `record_incident` with:

```json
{
  "filePath": "/absolute/existing-folder/new.mmincident",
  "metric": "ApplicationMemory",
  "target": "/Applications/Example.app",
  "threshold": 512,
  "holdSeconds": 5,
  "durationSeconds": 60
}
```

The parent folder must already exist and the filename must be new. Without a threshold, duration is 1–300 seconds. With a threshold, duration is a 1–3600 second deadline. Missing observations break a sustained threshold hold. No trigger returns `notTriggered` without publishing an incident; cancellation discards an incomplete recording.

For repeated captures, `start_incident_watch` requires an existing absolute `folder`, a `metric` and a `threshold`. Set `maximumSeconds` (1–3600) and `maxCaptures` (1–20) to bound the work. `get_incident_watch_status` reports progress; `stop_incident_watch` cancels and waits for shutdown. Completed files remain; incomplete captures are discarded. Closing the MCP connection also stops its watcher. It never overwrites or prunes files.

Scoped rules support `ProcessCpu`, `ApplicationCpu`, `ApplicationMemory`, `ApplicationNetwork`, `JobCpu`, `JobMemory` and `JobNetwork`. CPU inputs use percent of total machine capacity, memory uses resident MiB and network uses decimal Mbps. Network rules require startup `--traffic`. Application names must resolve to one exact executable path; use an absolute executable or bundle path to resolve ambiguity. Process rules pin a full lifetime. Job rules use a uniquely verified direct launchd host in the caller's context and exclude workers. Gaps and changed identities reset the hold. See [scoped rule details](CLI-MCP.md#scoped-incident-rules).

## Privacy and measurement limits

Only `record_incident`, `start_incident_watch` and `stop_incident_watch` are mutation tools. Recordings can store private process names and executable attribution locally, plus already-enabled traffic. Responses omit private target paths, and recording excludes socket endpoints and active network probes. Review saved files before sharing them.

Public tool results omit executable paths and command lines. Connection endpoint disclosure is opt-in and requires user agreement. Names and labels are untrusted OS data. Use `includeNames: false` on supported diagnostic/event requests when preparing a report with labels withheld; review timestamps, versions and remaining metadata as well.

CPU is percent of machine capacity; process memory is resident bytes, including possible shared-page duplication in sums. Disk percent estimates I/O activity. GPU is device-wide, without per-process GPU attribution. Network counters are observed by this collector across interfaces, not process-lifetime or Internet totals. Missing values stay null; partial scans, unavailable counters and gaps remain explicit.

Responses include schema, status, freshness and coverage metadata. Check these before comparing readings. Busy native readers or concurrent observation limits can return `busy`; identity mismatch is distinct from an idle process. Tool responses are bounded, so paging or smaller requests may be necessary. See the [technical reference](CLI-MCP.md#mcp-tools) for the full contracts.

## Troubleshooting

- **No connection:** check the absolute executable path, executable permission and the complete extracted directory. Run `MacMon.Mcp --help` from a terminal to check startup without starting a protocol session. Check client launch errors and server stderr.
- **No sensor or traffic data:** confirm the startup flags, restart the connection, then check provider status. Unsupported hardware and restricted native access remain unavailable.
- **No historical evidence:** check recorder status and the requested period. The desktop must have saved that evidence, or the MCP session must have observed it. Custom archive locations require explicit paths.
- **Jobs unavailable:** run in the intended user's bootstrap context. The inventory is not a machine-wide list of every launchd domain.
- **After an upgrade:** close client sessions, replace the complete host directory, then reconnect. MCP does not expose an installer/update tool.

Use the [App guide](APP.md) to save desktop incidents, the [CLI guide](CLI.md) for terminal recording/exports, and the [developer reference](CLI-MCP.md) for publishing and verification.

`get_resource_trends` accepts `source: "Session"` (the existing default) or `source: "Background"`. The latter reads the account's committed background resource archive without starting or provisioning a collector. Do not combine Background with an explicit file path. Results include source, scope and observed coverage. Historical resource-only observations expose `resourceOnly: true`; empty process rows do not establish process absence.

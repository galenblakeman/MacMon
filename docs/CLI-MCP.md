# MacMon CLI and MCP development

## WinMon readiness review — December 5, 2026

Reviewed WinMon `6fec2a16deefb0e7e72975e7cfac23d3e7035158` against
[the shared design](../SHARED-CLI-MCP-DESIGN.md). The portable runtime, query,
terminal and MCP boundaries are ready for an initial Mac host implementation.
The narrower shared MCP boundary is acceptable: common models, response gates,
budgeting and queries are shared; platform tool descriptions and schemas remain
in their hosts. Windows services, native commands and diagnosis advice therefore
do not leak into the Mac tool set.

| Review area | Finding and integration decision |
| --- | --- |
| Sampling ownership | Shared leases, serialized collection, cancellation and idle restart are reusable. Host processes each own one runtime; there is no GUI IPC. |
| Identity | Exact-path policy is required in Mac composition. Shared connection queries join PID, token and lifetime domain. Expected identity rejects reused PIDs. |
| Core compatibility | Upstream handoff uses an older core package identity. Rebuild the unchanged shared sources against MacMon's pinned patched core, with distinct package versions. Do not downgrade MonCore. |
| Measurements | Shared performance GPU units describe busiest-engine utilization. Mac composition overrides device-GPU and estimated disk-activity units. Process memory is named resident bytes. |
| Network coverage | Shared query models omit some native scan coverage fields. Mac projection preserves incomplete scans, failed processes/sockets and scan-limit state from the native frame. |
| Archives | The generic committed Usage reader defaults to Windows identity policy. This slice does not expose archive readers; later Mac providers must explicitly use exact-path archive policy. |
| Boundaries | Portable assemblies have no desktop/native-adapter references. The 39 upstream portable tests pass on this Mac against the retained core. |
| Windows evidence | Upstream records full normal/Store checks and CLI/MCP package smokes. Clean-VM installer lifecycle acceptance remains outstanding; it does not block consuming the portable libraries here. Those Windows results were not rerun on macOS. |

## Implemented first slice

`MacMon.Runtime` composes `MacFrameSource`, `MacHardwareInventoryReader`,
`MacLaunchdReader` and `HeadlessRuntime`. `MacMon.Cli` uses shared parser actions
and terminal rendering. `MacMon.Mcp` uses shared response envelopes and the
complete-result 256 KiB budget. Native code remains in `MonCore.MacOS`.
None of these projects references the Avalonia application.

The hosts are read-only and independent of the GUI. They do not open GUI settings,
write restart history, reset GUI Usage, or install helpers/services. Each running
host observes its own Usage while sampling; MCP stops collection after the shared
30-second idle timeout and warms up when a new request arrives. Process traffic,
active network probes and sensor polling are not enabled in this slice.

CPU is percent of machine capacity. Process memory is resident bytes; process
I/O is bytes/s across devices. GPU is device-wide utilization. Disk percent is
estimated I/O activity, not Windows active time or capacity used. Missing readings
remain null. Connections disclose partial scan coverage and omit addresses/ports
unless explicitly requested. Hardware output excludes volume labels, mount paths,
serial numbers, addresses and user-assigned adapter names.

Jobs are loaded jobs in the caller's bootstrap context only. A reported PID does
not imply verified ownership; the optional native lifetime identity is returned
separately. There are no job-control tools. Job labels and process/device names
are untrusted OS data and are sanitized for output.

## Build and run

```sh
bash tools/bootstrap-moncore.sh
bash tools/bootstrap-headless.sh
dotnet restore MacMon.slnx --locked-mode
dotnet run --project src/MacMon.Cli -c Release -- snapshot --format json
dotnet run --project src/MacMon.Mcp -c Release --no-build
```

For MCP client configuration, use the published executable as the command with
an empty argument list. Run without arguments to serve MCP over stdio; `--help`
prints usage and exits. Diagnostics go to stderr; stdout is reserved for protocol
messages in server mode. EOF on stdin shuts down the server.

## CLI commands

| Command | Options beyond `--format table\|json` and `--no-color` |
| --- | --- |
| `snapshot`, `processes` | `--top 1..200`, `--sort cpu\|memory\|io\|threads`, `--filter TEXT` |
| `process` | Required `--pid PID`; optional paired `--expected-start-token TOKEN --expected-domain UnixMicroseconds` |
| `connections` | `--top 1..200`, optional PID/expected identity, `--include-endpoints` |
| `usage` | `--duration 1..60`, `--top 1..200`, `--sort cpu-time\|io\|processes\|last-active`, `--filter TEXT` |
| `jobs` | `--top 1..200`, `--filter TEXT` |
| `hardware` | No further options |
| `sample` | `--duration 1..60`, `--interval 1..10` dividing duration; optional PID/expected identity |

Usage and sample default to five seconds. Process lists default to 20 rows;
connections/jobs default to 50. Filters are limited to 256 characters. Expected
tokens are opaque canonical positive decimal strings, never converted from
Windows FILETIME. Use both expected fields from a previous process result when
following a specific lifetime. PID-only performance requests pin the lifetime
found at the start of the observation.

CLI JSON uses schema 1, observation metadata, status, row count, truncation and
`data`. On-demand jobs/hardware include their own acquisition time. Exit zero
means `ok`; unavailable/mismatched/failed queries exit nonzero, parser errors
follow System.CommandLine, and cancellation returns 130. Grouping, pins, saved
preferences, exports and archive commands are not yet exposed.

## Interactive watch

```sh
dotnet run --project src/MacMon.Cli -c Release -- watch
dotnet run --project src/MacMon.Cli -c Release -- watch --tab usage --sort io --top 50
```

`watch` requires an ANSI terminal with interactive stdin and stdout. Redirected
output is rejected before creating a collector; use `snapshot --format json`
for scripts. Options are `--top 1..200`, `--tab processes|jobs|connections|usage|hardware`,
`--filter TEXT`, `--sort auto|cpu|memory|io|threads|cpu-time|processes|last-active`,
`--no-color`, and `--include-endpoints`. A non-auto initial sort must be valid for
Processes or Usage; Jobs, Connections and Hardware use fixed ordering.

The watch session holds one lease on the existing shared headless runtime and
uses `MonCore.Terminal.TerminalLiveLoop` for bounded input, resize handling,
alternate-screen rendering and restoration. It does not create a second sampler
or write preferences/history. The retained publication window remains bounded at
120 frames. Display pause freezes observations while collection and Usage continue.
Resuming reads the latest publication rather than replaying missed frames.

Live resource summaries show machine CPU, physical memory use, device GPU,
estimated disk activity and network rates. Processes use observed five-second
CPU/I/O averages, latest resident bytes, and full-lifetime selection keys. Exited
lifetimes are removed before the row limit is applied. Usage is local to this
watch session. Connection search matches public owner names or PID text before
applying the row limit, with full-identity owner joins and explicit partial coverage.
Endpoints remain omitted unless requested on startup.

Jobs refresh every five seconds while visible, in the caller's bootstrap context.
Search is applied before their row limit; observations older than 15 seconds are
labeled stale. Hardware reads on first opening its tab and on explicit refresh.
These reads run asynchronously, so native discovery does not block terminal input.
Hardware is an unfiltered specification view. Narrow terminals show fewer columns;
below 48 columns or 12 rows a resize notice replaces the view.

| Key | Action |
| --- | --- |
| Tab / Shift+Tab, 1–5 | Switch tabs |
| Up / Down, Page Up / Down, Home / End | Select rows and scroll |
| `/`, Enter, Escape | Edit search, apply, or discard the draft |
| S | Cycle the Processes or Usage sort independently |
| Space | Pause/resume displayed observations; collection continues |
| R | Refresh jobs/hardware |
| ? | Toggle keyboard help |
| Q / Escape | Quit, or close help first |
| Ctrl+C | Cancel and exit 130 |

The cursor and previous terminal screen are restored on quit, cancellation or
render failure. `NO_COLOR` and `--no-color` suppress colors; ANSI cursor controls
are still needed for interactive rendering.

## MCP tools

The eight initial tools are `get_system_snapshot`, `list_processes`,
`get_process_details`, `get_network_connections`, `get_hardware_info`,
`get_usage`, `list_jobs`, and `sample_performance`.

All are annotated read-only and return schema-1 diagnostic envelopes. Supported
sorts, bounds, measurement semantics and identity parameters are described in tool
discovery. Invalid arguments, busy native readers and identity mismatch have
explicit statuses. Stale live readings are withheld; completed observations may
return retained evidence with freshness metadata. Long observations are limited
to four concurrent requests, with one hardware and one jobs read at a time.

MCP does not expose executable paths or command lines. Endpoint disclosure is
opt-in and its tool description requires user agreement before requesting it.
Usage filtering checks public names, excluding hidden executable paths.

## Verification and development publishing

```sh
bash tools/verify.sh
bash tools/publish-hosts.sh osx-arm64
python3 tools/smoke-hosts.py --cli /absolute/published/MacMon.Cli --mcp /absolute/published/MacMon.Mcp
python3 tools/smoke-watch.py --cli /absolute/published/MacMon.Cli
```

Publishing writes fresh self-contained development directories under
`artifacts/hosts/<rid>/`, pins runtime 10.0.14, carries native collectors and helper
executables, and ad-hoc signs the hosts and native helpers. It accepts `osx-x64`
for cross-publishing; executing Intel builds still requires Intel hardware.
Official signing, notarization, installers and release distribution remain later
work. Generated artifacts are ignored by git.

The native smoke runs seven CLI commands and all eight MCP tools, validates
discovery schemas/read-only hints, protocol-only stdout, endpoint omission, response
budgets, native lifetime matching/mismatch and EOF shutdown, all from a temporary directory outside the checkout.
Run it in the normal user's context: sandbox restrictions can make launchd
discovery unavailable. It does not modify jobs or process state.

Host boundary tests cover CLI/MCP measurement agreement, identity rejection,
incomplete connection scans, endpoint opt-in, validation before collection,
hardware concurrency, job scope, hardware redaction, hidden-path Usage filtering,
Mac performance units and assembly boundaries.

### Recorded acceptance — December 5, 2026

On this Apple Silicon Mac:

- The pinned WinMon portable suite passed 39 tests against MacMon's existing core.
- `bash tools/verify.sh` passed: zero-warning Release solution build, 987 Mac
  tests passed (one skipped), nine host boundary tests passed, 15 tooling tests
  passed, native C syntax checks passed for both architectures, and the localization
  audit reported zero errors. The host suite was rerun after final projection edits
  and all nine tests passed.
- All new dependency-lock content hashes match the local MonCore package files;
  existing GUI/core locks and the WinMon working tree remain unchanged.
- Self-contained arm64 CLI and MCP development builds published with runtime
  10.0.14, native assets and ad-hoc signatures. Native smokes run outside sandbox
  restrictions validate CLI commands, MCP discovery/tool calls, endpoint omission,
  response budgeting, native expected-identity handling and EOF shutdown from an
  unrelated working directory. Launchd discovery is unavailable in the restricted
  sandbox and works in the normal caller context.

Intel execution, macOS 15 execution, official distribution signing/notarization,
and WinMon's outstanding clean-VM installer acceptance are not claimed here.

### Interactive watch acceptance — December 5, 2026

The initial-host implementation was committed and pushed as `148ee6b` before
watch development. Watch adds 11 tests to the nine existing host tests: parser
validation, redirected-output rejection before collection, search editing,
independent tab state, lifetime-safe selection, exited-process filtering,
connection filtering before row limits, and rendering/pause at four terminal sizes.

`bash tools/verify.sh` passed with zero build warnings, 987 Mac tests passed
(one skipped), all 20 host/watch tests passed, 15 tooling tests passed, native
syntax checks passed and the localization audit reported zero errors.

The published self-contained arm64 CLI passed `tools/smoke-watch.py` in a real
user PTY: all five views, search, sort, pause/resume, help, shrink/restore resize,
Q exit zero, and Ctrl+C exit 130. Both exit paths restored the cursor and alternate
screen. A direct development PTY run also displayed native resource/process data
and restored the terminal after Q.

## Next slices

1. Extract Mac persistence and nonvisual launchd attribution from the GUI as needed;
   add read-only consistent archive/incident providers with exact-path identity policy.
2. Add explicitly configured device selection, sensors and source-owned per-app
   traffic with native coverage/session semantics.
3. Add Mac-specific historical evidence and diagnosis, then distribution and
   additional hardware/macOS acceptance. Do not copy Windows diagnosis advice.

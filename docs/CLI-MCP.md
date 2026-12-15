# MacMon CLI and MCP development

For usage instructions, start with the [CLI guide](CLI.md) or [MCP guide](MCP.md).
This page retains implementation details, contracts and acceptance evidence.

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
| Archives | The generic committed Usage reader defaults to Windows identity policy. `MacArchives` explicitly requires exact-path archive policy and reads committed files without writer ownership. |
| Boundaries | Portable assemblies have no desktop/native-adapter references. The 39 upstream portable tests pass on this Mac against the retained core. |
| Windows evidence | Upstream records full normal/Store checks and CLI/MCP package smokes. Clean-VM installer lifecycle acceptance remains outstanding; it does not block consuming the portable libraries here. Those Windows results were not rerun on macOS. |

## Current package handoff (December 15, 2026)

MacMon consumes the four canonical WinMon packages at **6.1.1-shared.2**. Run `bash tools/bootstrap-shared.sh` before locked restore. The [package manifest](../dependencies/shared-packages.json) records the source commit and archive hashes. See [native acceptance and upstream candidates](shared-baseline-2026-12-15.md).

## Earlier package handoff (December 6, 2026)

MacMon now pins MonCore 6.0.2-macos.3 and shared host packages 0.1.0-preview.4-macos.7. `bash tools/bootstrap-shared.sh [WINMON_CHECKOUT]` builds both from pinned sources; [the manifest](../dependencies/shared-packages.json) records package bytes and source revisions. The earlier readiness review above describes the previous patched-core handoff. Native macOS verification remains required for these packages; the obsolete legacy patch/bootstrap scripts have been removed.

## Implemented first slice

`MacMon.Runtime` composes `MacFrameSource`, `MacHardwareInventoryReader`,
`MacLaunchdReader` and `HeadlessRuntime`. `MacMon.Cli` uses shared parser actions
and terminal rendering. `MacMon.Mcp` uses shared response envelopes and the
complete-result 256 KiB budget. Native code remains in `MonCore.MacOS`.
None of these projects references the Avalonia application.

Monitoring and saved-evidence queries are read-only and independent of the GUI.
MCP also exposes opt-in incident recording and a bounded session watcher; these
write only new files at explicit caller-selected destinations.
CLI export/record writes explicitly chosen files; watch/settings write CLI-specific preferences, with separate opt-in CLI recording directories. These commands do not open GUI settings,
write restart history, reset GUI Usage, or install helpers/services. Each running
host observes its own Usage while sampling; MCP stops collection after the shared
30-second idle timeout and warms up when a new request arrives. Hardware sensors are opt-in. Interactive watch enables per-process traffic by default. MCP requires explicit opt-in. Active network probes remain off.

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
dotnet restore MacMon.slnx --locked-mode
dotnet run --project src/MacMon.Cli -c Release -- snapshot --format json
dotnet run --project src/MacMon.Mcp -c Release --no-build
```

For MCP client configuration, use the published executable as the command with
an empty argument list. Run without arguments to serve MCP over stdio; `--help`
prints usage and exits. Diagnostics go to stderr; stdout is reserved for protocol
messages in server mode. EOF on stdin shuts down the server.

## CLI commands

| Command | Options beyond `--format table\|json\|csv` and `--no-color` |
| --- | --- |
| `snapshot`, `processes` | `--top 0..1000` (0 is All), `--sort cpu\|memory\|io\|threads`, `--filter TEXT`, `--group` |
| `process` | Required `--pid PID`; optional paired `--expected-start-token TOKEN --expected-domain UnixMicroseconds` |
| `connections` | `--top 0..1000` (0 is All), optional PID/expected identity, `--include-endpoints`, `--filter`, `--sort pid\|name` |
| `usage` | `--duration 1..60`, `--top 0..1000` (0 is All), `--sort cpu-time\|io\|processes\|last-active`, `--filter TEXT` |
| `jobs` | `--duration 1..60`, `--top 0..1000`, `--filter TEXT`, `--sort cpu\|memory\|io\|name`, `--status all\|running\|stopped`, `--workers` |
| `hardware` | No further options |
| `sample` | `--duration 1..60`, `--interval 1..10` dividing duration; optional PID/expected identity |
| `devices` | Discover disk, interface and GPU IDs plus the requested and observed selections |
| `sensors` | `--wait 0..10` (default 3); enables sensors for this command |
| `traffic` | `--duration 1..60` (default 5), `--top 0..1000` (0 is All), `--sort receive\|send\|received\|sent`, `--filter`, optional PID/expected identity; enables native traffic |

Usage and sample default to five seconds. Process lists default to 20 rows; snapshot defaults to 10.
Connections and Jobs default to 20. Watch defaults to Top 10. CLI live lists accept All (0) or 1–1000 rows;
MCP retains its separate 1–200 response bounds. Snapshot/process, Connections,
Usage and Traffic queries also accept `--apps-only`. Filters are limited to 256 characters. Expected
tokens are opaque canonical positive decimal strings, never converted from
Windows FILETIME. Use both expected fields from a previous process result when
following a specific lifetime. PID-only performance requests pin the lifetime
found at the start of the observation.

CLI JSON uses schema 1, observation metadata, status, row count, truncation and
`data`. On-demand jobs/hardware include their own acquisition time. Exit zero
means `ok`; unavailable/mismatched/failed queries exit nonzero, parser errors
follow System.CommandLine, and cancellation returns 130. Grouping, watch pins, CLI-only saved view preferences and CSV export are described below.

## CLI grouping and CSV export

`snapshot --group` and `processes --group` combine exact case-sensitive executable
paths. Processes with unreadable paths remain separate by full lifetime identity.
Groups expose an opaque host-local `groupId`, member count and up to 200 full
member identities with an explicit truncation flag. A group does not acquire a
synthetic PID or a representative process-action target. JSON defaults remain
individual rows unless `--group` is requested. Grouped snapshot JSON has `system`
and `processes.groups`; grouped processes JSON has `groups` and a scope description.

Memory sorting uses current resident-byte sums. Shared pages may be counted by
several members, so this is not unique physical memory. If any current member's
resident reading is unknown, the sum stays null. CPU and I/O use shared observed
window aggregation; I/O may be a partial observed sum. A public-name or member-PID
filter selects the whole group before the row limit, preserving all member totals.
Exited groups are excluded from watch before limiting; old exec-segment activity
stays with its original executable and never supplies the new group's memory.

`watch --group` starts its Processes tab grouped. `G` toggles individual/grouped
rows on that tab, clearing its selection so an old process identity cannot become
a group selection. The choice persists across tab switches and is saved with CLI watch preferences.
No GUI preferences are written.

All noninteractive query commands accept `--format csv` in addition to table/JSON.
CSV uses invariant raw numbers, UTC timestamps, quoted text and empty unavailable
fields. Opaque lifetime tokens retain their exact decimal text. Public labels are
sanitized and formula-like text is prefixed with an apostrophe for spreadsheet
imports. CPU is machine capacity; process memory is resident bytes; disk activity
remains explicitly estimated. Private executable paths, boot IDs, hidden keys and
event text remain omitted, and endpoints still require `--include-endpoints`.

CSV headers use snake case: `query_*` columns carry status, freshness, truncation,
observation time and row counts; `context_*` carries query-wide scope/coverage;
row fields follow the public result model, such as `identity_start_token` or
`resident_bytes`. Nested scalar records flatten into columns; nested lists and
dictionaries remain quoted JSON cells. An empty/unavailable query emits a single
metadata row with `row_present=false`; it does not invent a process or a reading.
CSV query output obeys the same filter, top and paging bounds as JSON.

```sh
dotnet run --project src/MacMon.Cli -c Release -- processes --group --sort memory --format csv > groups.csv
dotnet run --project src/MacMon.Cli -c Release -- watch --group
dotnet run --project src/MacMon.Cli -c Release -- usage --duration 5 --format csv > usage.csv
dotnet run --project src/MacMon.Cli -c Release -- export --kind resources --output resources.csv --format json
dotnet run --project src/MacMon.Cli -c Release -- export --source incident --file /absolute/example.mmincident --kind processes --output processes.csv
```

`export` reads the entire bounded committed GUI checkpoint by default. Select
`--source history|incident`; an incident requires an absolute `--file`. Choose
`--kind resources|processes|usage|jobs|connections|traffic` and a required `.csv` `--output` (relative or absolute,
existing parent folder). Optional paired `--start-utc`/`--end-utc` select an inclusive
start/exclusive end of at most 24 hours. Without an interval, every retained
observation is exported; query paging/top/filter/grouping limits are not applied.
Resource exports use the public `MacSystem` projection; process exports include
every retained process row, full identity, interval/gap and compaction metadata.
Samples with no process rows retain a row with empty process fields. They are
retained evidence, not a complete process census or a resumed recording.

The export reads without sampling or GUI writer ownership. It writes UTF-8 CSV
with a BOM to a sibling temporary file, flushes it and atomically replaces the
chosen destination only after a complete, uncancelled write. Missing, corrupt or
empty source evidence and cancellation preserve an existing destination. Source,
sidecar and writer-lock aliases (including symbolic-link parents and case aliases)
are rejected. Export creates no parent directories. Its `--format table|json`
controls the completion summary; the destination file is always CSV. Shell
redirection of `--format csv` is ordinary stdout output, without this atomic-file
publication guarantee.

## Device selection, sensors and process traffic

Live CLI commands and `watch` accept these host-local startup options:

| Option | Meaning |
| --- | --- |
| `--disk ID` | Select one primary disk ID from `devices`; `auto` or omission uses aggregate block-storage counters |
| `--disk2 ID` | Select a distinct second disk; `none` or omission disables it |
| `--interface ID` | Select one network interface; `auto` or omission uses native active-adapter selection |
| `--gpu ID` | Select one GPU; `auto` or omission uses the busiest readable native adapter |
| `--sensors` | Enable the read-only sensor helpers |
| `--traffic` | Enable source-owned native per-process TCP/UDP observations |

IDs are opaque, exact, case-sensitive strings. Copy them verbatim from discovery.
Duplicate primary/secondary disk selections and invalid/oversized IDs are rejected.
Disconnected, ambiguous or unreadable manual choices remain selected and unavailable;
they never fall back to a different device. System snapshot JSON includes the
requested configuration and second-disk fields. Discovery also reports observed
interface/GPU IDs; the corresponding presence flags require a resolved selection,
not merely an adapter listed by the OS. Device catalogs are capped and mark truncation.

```sh
dotnet run --project src/MacMon.Cli -c Release -- devices --format json
dotnet run --project src/MacMon.Cli -c Release -- snapshot --disk 'DISK-ID-FROM-DISCOVERY' --interface 'INTERFACE-ID' --format json
dotnet run --project src/MacMon.Cli -c Release -- sensors --disk 'PHYSICAL-DISK-ID' --wait 3 --format json
dotnet run --project src/MacMon.Cli -c Release -- traffic --duration 5 --sort received --format json
dotnet run --project src/MacMon.Cli -c Release -- watch --sensors --tab connections
```

The MCP executable accepts the same startup options. For example, launch the
published `MacMon.Mcp` with `--sensors --traffic`, optionally followed by the
selection flags above. Configuration is frozen when its first collector starts;
restart the host to change it. The three monitoring tools do not mutate GUI
preferences or reconfigure another concurrent request. The default server leaves
both optional providers disabled; their tools return `disabled` / `notRequested`
without starting collection. Device discovery itself does not require either feature.

Sensor readings retain provider/channel names, acquisition time and generation.
CPU core-sensor averages remain labeled averages. CPU/fan readings expire after
five seconds; disk readings expire after thirty. Missing/expired values remain null.
Zero RPM is valid; `fanless` is true only for a confirmed zero fan count and remains
null when the count is unknown. GPU temperature requires the native adapter and
sensor generation/channel association. Disk temperature requires a selected,
readable physical device; aggregate disk selection is not a temperature source.
Unsupported/denied channels are explicit. No fan control, service installation,
administrator prompt, or sensor-setting write is performed.

Traffic uses `MacFrameSource.ObservedNetwork` directly. There is no second counter
baseline or substitution of Windows service snapshots. Counters are observed bytes
since the native collector subscribed, across all interfaces, including loopback
where native accounting observes it. They are not process-lifetime totals, GUI
totals, Internet throughput or totals for the selected interface. The source
session ID, quality flags, incomplete reasons, freshness and observation age are
returned. Native coverage can remain `Provisional, Incomplete` even when useful
readings exist. Loss, warm-up, discontinuity, unavailable and capacity states cannot
produce fabricated zero rates. Observed totals remain distinct from rate availability.

Full lifetime identity and executable attribution are preserved. Exec segments get
separate opaque, host/session-local IDs without revealing executable paths or
image UUIDs. Retained old segments keep totals but have null live rates. Names
are joined using native lifetime and exact attribution path, and search matches
only public names/PID text. PID-only bounded observations pin the initial lifetime;
expected tokens reject reuse. After idle shutdown, a new collector gets a new
traffic session ID and fresh rate baseline. No endpoint addresses are returned by
the traffic tools, and no traffic is generated to test the connection.

## Saved archives and incidents

The read-only archive commands use committed GUI evidence. They do not start
sampling, acquire writer leases, create directories, repair files, prune reports,
or restore live process targets. The GUI may continue recording while they read.
GUI checkpoint/history writer code remains in the application; the new readers
live in `MacMon.Runtime` and reuse MonCore's format validation and identity policy.

```sh
dotnet run --project src/MacMon.Cli -c Release -- usage-history --start-date 2026-12-01 --end-date 2026-12-05 --format json
dotnet run --project src/MacMon.Cli -c Release -- trends --metric Cpu --hours 24 --limit 120 --format json
dotnet run --project src/MacMon.Cli -c Release -- incidents list --format json
dotnet run --project src/MacMon.Cli -c Release -- incidents read --file MacMon-example.mmincident --offset 0 --limit 20 --top 10 --format json
```

| Command | Query options |
| --- | --- |
| `usage-history` | Required `--start-date` / `--end-date` (`yyyy-MM-dd`, inclusive, at most 35 days), `--sort cpu-time\|io\|processes\|last-active`, `--filter`, `--top 0..1000` (0 is All), optional absolute `--file` |
| `trends` | Required `--metric`, `--hours 1..168`, optional `--end-utc`, `--before-utc`, `--limit 1..240`, absolute `--file` |
| `incidents list` | Optional absolute `--folder`, `--limit 1..200` |
| `incidents read` | Required `--file`, `--offset 0..3599`, `--limit 1..120`, `--top 1..100` |

All four accept `--format table|json|csv` and `--no-color`. Defaults read
`~/Library/Application Support/MacMon/usage-history.json`, `resource-trends.json.gz`,
and the manual `Incidents` library. Automatic incidents are also readable: pass
`--folder` pointing to the capture folder's `Incidents` subfolder when listing,
then an absolute incident path when reading. Custom locations are explicit inputs;
the hosts do not open GUI preferences to discover them. An incident filename from
the default library can be passed verbatim to `incidents read`; relative paths with
directory components are rejected.

Historical responses use `freshness: historical` and never substitute current
session totals. Missing, invalid, incompatible or unreadable files return
`unavailable` without modification. An existing archive with no observations in
the requested period returns `notObserved`. A single archive-read slot per host
bounds parsing work. Cancellation stops waiting promptly; an in-progress parser
retains its slot until it actually finishes, so cancellation cannot bypass the bound.

Usage dates use the saved archive's time zone, including daylight-saving day
lengths. Coverage is observed seconds divided by the actual calendar interval;
missing time is excluded. Exact executable paths remain distinct internally,
including case differences, while returned applications expose public names only.
Search never matches hidden paths. Daily lifetime counts are observations per day,
not a deduplicated count across the requested dates.

Trends preserve independent resource availability, continuity breaks and device
changes. CPU, GPU and estimated disk-activity units match Mac semantics. Windows
commit/paging metrics are rejected. Temperature and limit metrics use the
archive's minute-peak semantics; their average is not invented. Disk latency
retains weighted averages and observed peaks in milliseconds. Whole-window
coverage and peak are independent of pagination. Reuse `untilUtc` as `--end-utc`
and `nextBeforeUtc` as `--before-utc` to page backwards through older minutes.
MCP response trimming updates the cursor so trimmed points remain reachable.

Incident listing reads metadata only, without opening recordings. It skips symlink
entries and unsafe display filenames, scans at most 5,000 matching entries, and
reports omitted names, scan limits and truncation. Ordering is newest modification
time first among the scanned entries. Incident reads retain the saved selection,
recording range, original lifetime domains and per-observation gaps. `nextOffset`
advances through observations; process rows are separately limited. Read limits
remain MonCore's 64 MiB compressed / 256 MiB decoded bounds. Foreign Windows
observations are rejected instead of receiving Mac measurement labels.

Paths, executable keys, endpoints, event messages, trigger targets, raw traffic
and disk traces are omitted from incident output. Presence flags and saved event
coverage/counts identify omitted evidence. The event-coverage slots retain the
format's `Application` / `System` identifiers; in Mac recordings these cover
diagnostic reports and unified-log evidence. Raw probe targets from trend archives
are not returned. Restart checkpoints, text capture reports, writes, deletes,
exports and incident recording are outside these commands.

## Mac historical evidence and diagnosis

The shared `MacMon.Runtime` query layer backs three further CLI commands and MCP
tools, bringing discovery to eighteen tools:

| CLI | MCP tool | Query bounds |
| --- | --- | --- |
| `history` | `get_detailed_history` | Required inclusive `--start-utc` and exclusive `--end-utc`, at most one hour; `--sort cpu\|memory\|io\|threads`, `--offset 0..3600`, `--limit 1..30`, `--top 1..5`, optional absolute `--file` |
| `events` | `get_historical_events` | Required start/end, at most 24 hours; public report `--application` filter, `--offset 0..500`, `--limit 1..100`, `--hide-names` |
| `diagnose` | `diagnose_system` | `--symptom slow\|freeze\|crash`, optional `--incident-utc`, `--application`, `--hide-names`, absolute `--history-file` or `--incident-file` |

All support `--format table|json|csv` and `--no-color`. MCP uses corresponding camel-case
parameters and `includeNames` (default true). History uses `filePath`; diagnosis
uses `historyPath` and `incidentPath`. A history path requires an incident time and
cannot be combined with an incident path.

```sh
dotnet run --project src/MacMon.Cli -c Release -- history --start-utc 2026-12-05T12:00:00Z --end-utc 2026-12-05T12:01:00Z --format json
dotnet run --project src/MacMon.Cli -c Release -- events --start-utc 2026-12-05T12:00:00Z --end-utc 2026-12-05T13:00:00Z --hide-names --format json
dotnet run --project src/MacMon.Cli -c Release -- diagnose --symptom slow --format json
dotnet run --project src/MacMon.Cli -c Release -- diagnose --symptom crash --incident-file /absolute/example.mmincident --format json
```

`history` reads the GUI's committed `history.mmh.gz`, preserving original timestamps,
intervals, lifetime identities, gaps and compaction counts. It never calls the GUI
restart/repair path, rebases clocks, takes a writer lease, creates directories or
renames invalid evidence. The versioned codec now lives in `MacMon.Runtime` and is
also used by the GUI; its existing `MacMon` namespace and GUI restoration behavior
are retained. File limits remain 64 MiB compressed, 192 MiB decoded, 3600 samples
and 500,000 retained process rows. Read cancellation is checked during decoding.
The optional investigation sidecar is validated against a SHA-256 of the same open
resource file. Missing, mismatched and invalid sidecars are explicit and do not
prevent reading valid resources. Raw sidecar data and boot identifiers are omitted.
Process rankings use retained individual observations; missing rows are not invented.

`events` uses the existing bounded unprivileged Mac reader: DiagnosticReports and
unified error/fault log entries, with a five-second overall deadline and a shorter
log deadline. It returns timestamps, kinds, public application/version fields for
structured reports, whole-query counts and per-source coverage. Counts cover only
bounded observed evidence and are lower bounds when sources are incomplete or
limited. Raw messages, report reasons, paths, identifiers and process-action targets
are omitted. Application filters use only projected public report names; log text
and unverified producer labels are not searchable. `includeNames=false` removes
application/version labels after filtering. Paging reruns discovery, so changing
native files may change later pages. A complete empty query differs from unreadable,
unknown or timed-out evidence. No absent result proves that no failure occurred.

`diagnose` defaults to a five-second shared-runtime observation for slow/freeze.
Crash, or freeze with an application filter, summarizes native events from the
last 24 hours without starting sampling. An incident time reads a 30-second window
around it from saved history and native evidence; missing/corrupt history remains
preserved and native evidence can still supply context. An explicit incident file
uses frozen resource/process/event evidence only, with its saved selection when
no time is supplied. No current logs are substituted for saved incident coverage.
Repeated wall-clock timelines are ambiguous unless a saved selection identifies
one contiguous segment; boot/clock discontinuities never merge into one diagnosis.

Diagnosis returns `observedSignals`, `contextOnly` or `insufficientEvidence`, weighted
resource coverage, gaps, public process evidence, event counts, findings and next
checks. High observed machine CPU is a triage signal (90% average, at least two
observed seconds and half-window coverage), not a causal conclusion. Native CPU
performance limits are reported directly. Physical memory use does not establish
memory pressure or swapping; estimated disk activity does not establish latency;
no temperature-only overheating verdict is invented. Next checks use macOS Console
and Activity Monitor, with no Windows tracing, commit/paging or per-process GPU
assumptions. The hosts do not run active probes or change system settings.

Historical readers remain serialized and keep their slot until decoding finishes.
Native event queries and diagnosis each have one bounded slot; live diagnosis also
uses the four shared observation slots. A cancelled request cannot stop another
request's sampler or admit overlapping native work. MCP response trimming preserves
history/event paging cursors and reports truncation; query-wide counts remain intact.

## Interactive watch

Run `MacMon.Cli` without arguments to open watch, or use:

```sh
dotnet run --project src/MacMon.Cli -c Release -- watch --sensors --traffic
dotnet run --project src/MacMon.Cli -c Release -- watch --tab usage --sort io --top 50
```

`watch` requires interactive stdin/stdout and ANSI support. Redirected output is
rejected before collection; use table/JSON/CSV query commands in scripts. The
minimum layout is 48×13; smaller terminals show a resize notice. At 120×24 or
larger, five resource panels show CPU, Memory, Disk, Network and GPU, with gauges
and gap-aware 60-second histories. Medium terminals use five compact gauge lines;
short terminals use two numeric summary lines. Memory history shows its observed
range, and network gauges scale to recent download traffic. Device changes break
histories. Summary values, gauges and histories use WinMon's orange CPU, blue
Memory, yellow Disk, orchid Network and turquoise GPU colors. Keyboard hints are
cyan; selected tabs and full rows have a dark-blue background. Live status is
green and paused/gapped/stale status is gold. `--no-color`/`NO_COLOR` preserve
text, arrows and selection markers. Unsupported Unicode uses ASCII gauges.

Tables give the name column spare width and align metrics to the right. Resident
memory uses binary units; I/O and network use decimal rates. CPU time is shown
in seconds. Narrow terminals support horizontal column navigation. Enter opens a
frozen full-row detail view, including hidden columns and grouped member PIDs;
refreshes cannot silently change its target. Status and key hints stay at the
bottom. Hardware exposes seven specification sections with full detail views
and asynchronous refresh; serials, mount paths and network addresses remain
omitted. Endpoint disclosure still requires `--include-endpoints`.

The five views are Processes, Jobs, Connections, Usage and Hardware.
`--top 0` selects All; finite limits accept 1–1000. T cycles 5/10/15/20/50/All.
`--group` (alias `--grouped`), `--apps-only`, `--pinned-only`, `--settings PATH`,
`--no-save`, `--no-color`, `--include-endpoints`, device/sensor/traffic flags and
optional recording flags are supported. App only means executables inside
`.app/Contents/MacOS/`, including helpers; it does not mean visible windows.
Search, Top, App only, Pinned only and sort order are saved per applicable tab.
Jobs supports CPU/memory/I/O/name. Connections supports `receive`, `send`, `received`,
`sent`, `tcp`, `udp`, `pid` and `name`.
Use numbered headings or O to sort Jobs. Endpoint search is enabled only with
`--include-endpoints`; private executable paths never participate in search.

The host owns one sampler. Its watch view retains up to 1,800 observations and
30 elapsed minutes with a combined 500,000 process/socket/traffic/owner-entry budget;
busy systems can have shorter coverage. Space freezes displayed observations
while collection, Usage and optional checkpoint/trend recording continue. `[`/`]`
move through retained observations; Alt+Left/Right moves 60 observations. Space
returns historical views to Live. Historical process averages end at the selected
observation; historical Usage uses uncompacted interval history ending there,
with a 60/300/1800-second requested period and explicit partial coverage. Evicted
history never falls back to live data. Historical Jobs use the last retained job
inventory preceding the selected sample, with the same 15-second freshness bound.

Jobs refresh every five seconds while visible, in the caller's bootstrap context.
CPU/I/O are five-second averages joined by the full Unix-microsecond lifetime;
resident memory is current. A reported PID alone cannot supply metrics. S cycles
all/running/not-running reported states, O cycles CPU/memory/I/O/name, and W
includes observed descendants. Other loaded job hosts, cyclic ancestry and
children older than their parents are excluded. Trees are bounded to 512 nodes
and 16 levels; truncated or missing totals remain unavailable. Worker counts and
full identities are available in details. These are observed approximate sums,
not complete launchd responsibility accounting. There are no job-control actions.

F3 Connections combines TCP/UDP counts with rates and byte totals. B toggles this host's
native subscription; it installs no service and does not affect another host.
R cycles since-start, 1-, 5- and 30-minute counter differences. Missing baselines,
changed sessions or counter rollback remain unavailable. Rates retain their
native current/provisional quality, independently of the selected total period.
Fresh watch preferences enable traffic and select five-minute totals. Watch honors saved opt-outs. Legacy saved Traffic views and `--tab traffic` open Connections. Sensors remain opt-in through `--sensors`.

| Key | Action |
| --- | --- |
| F1–F5 / Tab / Shift+Tab | Switch views |
| 1–6 / S | Choose numbered sort / cycle sort (Jobs S cycles reported state) |
| Up/Down, Page Up/Down, Home/End | Select and scroll |
| Left/Right | Reveal columns; pan full details |
| Enter / Escape | Open full details / return; search Enter applies and Escape cancels |
| `/` | Edit the active view's public-name/PID search |
| G / A / T | Group processes / App only / Top cycling |
| P / N | Pin process/group or job label / Pinned only |
| W / O | Jobs: observed worker totals / cycle sort |
| Space / `[` / `]` | Live/pause / previous / next retained observation |
| Alt+Left/Right / U | Move 60 observations / historical Usage period |
| B / R | Toggle native traffic / refresh Jobs or Hardware; Connections R changes period |
| ? / Q / Ctrl+C | Help / quit / cancel with exit 130 |

Q always quits. Escape closes help/details before quitting. Terminal screen and
cursor restoration run on normal quit, cancellation and render failure. macOS
measurements remain machine CPU, resident process memory (group sums may count
shared pages twice), estimated disk I/O activity and device-wide GPU. Windows
private-memory, handle and per-process GPU counters are not invented.

## CLI incident and watch recording

`record --output FILE.mmincident --duration 1..3600` writes a bounded frozen Mac
incident (default 30 seconds). `--metric` selects `Cpu`, `Memory`, `PrimaryDisk`,
`SecondaryDisk`, `Network`, `Gpu`, `CpuTemperature`, `GpuTemperature`,
`PrimaryDiskTemperature`, `SecondaryDiskTemperature`, `CpuPerformanceLimited`,
`GpuThermalLimited`, `PrimaryDiskLatency` or `SecondaryDiskLatency`. It records
resources and retained process observations regardless of the view metric; it does
not apply table filters, grouping, pins or row limits. Completion output supports
`--format table|json` and `--no-color`; the recording file is always `.mmincident`.
Duration captures select their last retained observation. The parent folder must
exist. An existing destination is refused unless
`--overwrite` is explicit, and even then a changed destination is preserved.

With `--threshold VALUE`, duration becomes the maximum wait for the first sustained
trigger. `--for 1..300` requires that many consecutive observed seconds (default 3),
`--before 0..120` retains pre-trigger context (default 30), and `--after 0..120`
collects post-trigger context (default 30). These three options require a threshold
when explicitly supplied. Values must be at least the threshold; unknown readings,
collection errors, gaps, lost publications and changed device/sensor identity break the run. Observed
intervals and monotonic elapsed time determine the hold, not sample counts. The
exact peak from the sustained run is saved and selected even if it precedes the
bounded pre-window; trigger metadata separately retains the firing time in the
completion summary. Missing cold-start pre-context is not invented.

Threshold units are percent of machine capacity for CPU, physical-memory used
percent for Memory, estimated I/O activity percent for disks, device utilization
percent for GPU, the busier RX/TX direction in Mbps for Network, absolute Celsius
for temperatures, milliseconds for disk latency, and 0/1 for performance/thermal
limit indicators. Percent thresholds are 0–100, Mbps 0–100000, latency 0–60000 ms,
temperatures -100–250 °C, and indicators 0–1. Temperature thresholds require
`--sensors` and useful disk temperatures require an explicit readable physical disk.
Unavailable channels cannot trigger. No active latency probe, process control or
Windows-specific threshold interpretation is introduced.

The usual `--disk`, `--disk2`, `--interface`, `--gpu`, `--sensors` and `--traffic`
startup choices apply. Optional native per-process traffic retains source session,
full lifetime/executable attribution, observed totals, null rates and quality/gap
flags without a second baseline. Structured socket endpoints/flows are omitted.
`--events` additionally saves available bounded native report/log text and its
coverage locally; raw event text and executable attribution can contain private
data. They remain omitted by the public saved-evidence readers. Without this flag,
event coverage is unknown, not a claim that no events occurred.

```sh
dotnet run --project src/MacMon.Cli -c Release -- record --duration 30 --output /absolute/manual.mmincident --format json
dotnet run --project src/MacMon.Cli -c Release -- record --metric Cpu --threshold 85 --for 5 --duration 120 --before 30 --after 15 --output /absolute/slow.mmincident
dotnet run --project src/MacMon.Cli -c Release -- watch --no-save --record-directory /absolute/cli-recordings --checkpoint-interval 30
dotnet run --project src/MacMon.Cli -c Release -- history --file /absolute/cli-recordings/cli-history.mmh.gz --start-utc 2026-12-06T12:00:00Z --end-utc 2026-12-06T12:05:00Z --format json
dotnet run --project src/MacMon.Cli -c Release -- trends --file /absolute/cli-recordings/cli-resource-trends.json.gz --metric Cpu --hours 24 --format json
```

`watch --record-directory DIR` explicitly enables resumable resource/process
checkpoints (`cli-history.mmh.gz`) and seven-day minute resource trends
(`cli-resource-trends.json.gz`). `--record-retention 1..3600` chooses the detailed
window (default 3600 seconds), and `--checkpoint-interval 1..300` sets its checkpoint
interval (default 30 seconds). These options are not saved preferences and require
a recording directory on each invocation. `--no-save` only disables view/pin
preferences; it does not cancel an explicit recording choice. A `REC` header shows
recording state; `REC ERROR` reports a recording failure while monitoring remains
usable. A normal exit after recording failure returns nonzero; Ctrl+C keeps 130.

The directory is separate from GUI evidence. A private ownership marker and an
exclusive writer lock distinguish a new empty directory from an owned resumable
one. Unowned nonempty directories, busy writers, unsupported markers, invalid files,
future checkpoint clocks and symbolic-link destinations are refused before sampling,
without repairs or migrations. Normal restarts validate and rebase only the
recorder's retained clock; they do not restore live process targets or GUI state.
Old boot provenance remains intact, the first new interval is a gap, and trends
mark collection restart. Source/device/clock continuity rules remain those of the
shared trend archive. No GUI writer lease or pruning policy is acquired.

A recorder has its own serialized reader/writer task over the host's existing
sampler. Display pause does not stop checkpointing or trends. It drains and saves
on Q/Escape or Ctrl+C. Detailed history is bounded by 3600 observations, 500000
process rows and the existing Mac compressed/decoded limits; budget/retention
rollover removes complete old observations. Resource trends consume full observed
samples before that eviction. Optional per-process traffic is available in explicit
incident recordings, not in the resource/process checkpoint format. The recorder
uses the two existing readers and CSV export with explicit file paths.

Incident buffers are bounded at 3600 observations and 500000 retained process/
traffic/owner entries (plus an in-flight mandatory peak); response metadata reports
budget truncation and gaps. Cancelled bounded captures, no-trigger timeouts and
encoding failures do not publish a partial incident or replace existing evidence.
Recording files are encoded in private staging directories, flushed and published
atomically with mode 0600. Only complete validated formats reach their destination;
staging is cleaned on ordinary failure/cancellation. Persistent writer locks and
content revisions prevent overlapping writers or replacing independently changed
files. Watch history/trend commits are individually atomic, rather than a single
transaction across both files; failure can leave one newer valid file alongside the
previous version of the other. Invalid existing evidence is not silently overwritten.

## CLI pins and saved watch preferences

In watch's Processes tab, `P` pins/unpins the selected individual lifetime or
executable group and `N` toggles pinned-only mode. `watch --pinned-only` selects
that mode on startup. Pinned rows have a `*` prefix and stay in insertion order
before the remaining sorted rows, independent of search. `--top` bounds unpinned
process rows; pins are additional, so every saved pin remains reachable. Jobs and Connections use the same extra-pin rule; other tabs use a total row limit. Pins are limited to 256 across process modes and job labels; switching `G` keeps their separate lists. Jobs P/N pin exact labels in the
caller's current bootstrap context, independently of process pins; they do not
assert that a label in another context is the same job lifetime.

Individual and group pins follow exact case-sensitive executable paths when available. Every matching current lifetime remains visible. Without a readable path, individual pins use the full Unix-microsecond lifetime identity plus the originating boot UUID; reused PIDs never satisfy that lifetime pin. Group pins follow exact case-sensitive executable paths across watch sessions;
unreadable-path groups retain boot-scoped lifetime matching. Public host-local
group IDs are resolved again from current observations, rather than persisted as
executable identities. If the boot UUID is unavailable, a unique watch-session
scope prevents individual/lifetime pins from attaching in another session.

A missing target stays visible as `[not observed]` with unavailable readings;
previous CPU/memory/I/O values are not replayed. This does not claim that a process
exited when native coverage is partial. A missing or old-boot pin remains removable
with `P`. Pausing the display does not weaken lifetime matching. Search editing,
keyboard help and other tabs do not turn pin keys into hidden mutations.

Watch loads and saves **CLI-only** view preferences at
`~/Library/Application Support/MacMon/Cli/preferences.json`. `--settings PATH`
chooses another `.json` file; relative paths are accepted. It restores active tab,
per-tab search, row count, App only and Pinned only controls, grouping, color
choice, independent sorts, Job status/worker controls, traffic activation/period and process/group/job/connection pins. Explicit flags override saved
values, including false boolean values and an empty search, for that invocation.
Only controls subsequently changed through the keyboard are saved. Selection, display
pause, endpoint/path disclosure, device selections, sensor activation and GUI settings are not persisted. A deliberate saved traffic choice is restored independently of the selected tab; `--traffic false` explicitly disables it for one invocation.

Keyboard changes save after a short debounce and are flushed after terminal
restoration on Q/Escape, Ctrl+C (exit 130), or a rendering failure. Failed saves
show a status warning and retry with increasing delays; an abrupt kill can lose
changes still pending during the debounce/retry window. `--no-save` loads preferences but disables writing. `--no-settings` skips loading and writing, using built-in defaults plus explicit flags. Noninteractive
queries and MCP do not load this file, so scripts keep explicit query behavior.
Redirected or unsupported-terminal watch attempts do not create a preference file.

```sh
dotnet run --project src/MacMon.Cli -c Release -- watch --settings /absolute/cli-view.json
dotnet run --project src/MacMon.Cli -c Release -- watch --no-save --group
dotnet run --project src/MacMon.Cli -c Release -- watch --group false --pinned-only false --filter ''
dotnet run --project src/MacMon.Cli -c Release -- settings show --format json
dotnet run --project src/MacMon.Cli -c Release -- settings reset --settings /absolute/cli-view.json --format json
```

`settings show` is read-only, starts no collectors and creates no directories.
It reports storage state, view preferences, public pin names and binding kinds;
private executable keys, boot scopes and lifetime tokens are omitted. `settings
reset` clears CLI views/pins and preserves an existing file in a sibling
`.backup-<id>` before publishing defaults. Both accept `--settings`, `--format
table|json` and `--no-color`.

The schema requires version 1 and `exact-paths` identity policy. It validates
sorts, bounds and canonical identities before restoration and caps files at 1 MiB.
New settings/backup/lock files use owner-only permissions (0600); newly created
preference directories use 0700. The private file contains grouped executable
paths because those bindings must survive a host restart. Invalid, unsupported,
oversized, inaccessible or symbolic-link files are preserved; watch uses defaults
and disables saving when it cannot load valid preferences. Reset can recover bounded
invalid/future files; oversized or symbolic-link files are left untouched.

A short exclusive sibling lock serializes CLI writers. Interactive sessions merge
only changed controls, per-tab fields and pin additions/removals with the latest
valid file, preserving unrelated concurrent changes and startup-only overrides.
The lower-level exact-save operation retains its revision check for explicit writes. Writes
flush a private sibling temporary file and replace atomically. Failure reports on
stderr after terminal restoration and leaves the committed file intact. Lock files
remain in place for subsequent sessions. No last-writer overwrite or implicit GUI
preference migration is performed.

## MCP tools

The eight initial tools are `get_system_snapshot`, `list_processes`,
`get_process_details`, `get_network_connections`, `get_hardware_info`,
`get_usage`, `list_jobs`, and `sample_performance`.

Four read-only saved-evidence tools extend the catalog:
`get_usage_history`, `get_resource_trends`, `list_incident_bundles`, and
`read_incident_bundle`. They share the archive readers and semantics above with
the CLI. Query parameter descriptions are included in discovery. Incident reads
accept an absolute file path or a filename from the default library. Historical
reading works even when no live collector has ever been created.

Three further tools bring the catalog to fifteen: `get_monitored_devices`,
`get_hardware_sensors`, and `get_process_network_traffic`. Sensors accept an
optional acquisition wait of 0–10 seconds. Traffic accepts public name/PID filtering,
the four traffic sorts, 1–200 rows, an optional 0–60 second observation and expected
lifetime identity. Both optional features require the corresponding server startup
flag; they share that server's one collector and its idle/shutdown lifecycle.
Traffic observations share the four bounded sampling slots with performance
observations and return `busy` when all slots are occupied.

The catalog now contains 26 tools. The additional native historical evidence and
diagnosis tools are `get_detailed_history`, `get_historical_events`, and
`diagnose_system`. Eight parity additions follow WinMon `f1c020c`:

| Tool | Contract |
| --- | --- |
| `get_recorder_status` | Reads the committed trend archive's retained bounds, last observed minute, file write time and CPU coverage over the previous complete hour. Optional absolute `filePath`. `hasRecentObservations` means an observed minute ended within two minutes; it does not prove the GUI is running. Missing/malformed archives return `unavailable`. |
| `get_resource_trend_summary` | `metrics`: 1–16 distinct supported Mac trend names; minute-aligned `startUtc` inclusive / `endUtc` exclusive spanning 1–168 whole hours. Reads one committed snapshot for every metric; returns whole-window coverage, weighted averages, peaks and target changes without minute pages. Thermal values retain peak semantics; mixed targets have no combined average. Optional absolute `filePath`. |
| `get_performance_history` | Reads this MCP process's last 120 frames without starting sampling or extending the idle timeout. `seconds`: 1–120, `top`: 1–20; sorts cpu/memory/io/threads. Optional exact lifetime filtering requires all of `pid`, `expectedStartToken`, `expectedDomain` and bypasses rankings. Retains resource observations with empty process rows when the target was absent. Gaps and retained/requested bounds are explicit. |
| `record_incident` | Required absolute new `.mmincident` `filePath`, existing parent; never overwrites. `metric` is a supported Mac system or scoped capture metric (see below). Without `threshold`, `durationSeconds` is 1–300 and selection is the observed resource peak. With a threshold, duration is a 1–3600 second trigger deadline; `holdSeconds` is 1–300, no greater than duration. Saves a 30-second lead-in and up to 15-second follow-up, subject to observed coverage/budgets. No trigger returns `notTriggered` without an incident. Cancellation discards incomplete captures. |
| `compare_incident_bundles` | Two distinct absolute Mac incident paths. Optional common `metric`, required when saved selections differ. Reports observed arithmetic averages, peaks, gaps and adjacent ten-second windows around each selection. Deltas are second minus first; process lifetimes are never joined across recordings. |
| `start_incident_watch` | Starts one background threshold watch for this MCP session in an explicit existing absolute `folder`, with system `metric`, `threshold`, `holdSeconds` (1–300), `maximumSeconds` (1–3600, including follow-up) and `maxCaptures` (1–20). Never overwrites or prunes. Stops at deadline/count; incomplete post-trigger captures are discarded. |
| `get_incident_watch_status` | Reads idle/running/completed/stopped/unavailable state, saved count, last filename and start time. Does not sample or reveal the output folder. |
| `stop_incident_watch` | Cancels and awaits the session watcher, discarding incomplete captures and preserving completed files. Server shutdown also cancels and awaits it. |

Only `record_incident`, `start_incident_watch` and `stop_incident_watch` are
annotated as mutations; all other tools are read-only. Recording saves private
executable attribution and any already-enabled process traffic locally, excluding
socket endpoints and active probes. Agree on the destination before recording and
review files before sharing. Responses return only the filename and public capture
metadata. The watcher survives separate tool calls because tools are registered
against one explicitly constructed instance; it ends when the MCP process ends.
It holds a shared sampling lease while observing. Direct captures serialize with
one another; observations and watcher captures share the four runtime slots.
Scoped process, application and launchd job rules use the native contracts below.
Windows capture-report formats are not exposed as Mac equivalents. Mac launchd
inventory and native events retain their own APIs and scope. Official installer/update integrations remain distribution
work, rather than diagnostic MCP tools.

### Scoped incident rules

`record_incident` and `start_incident_watch` accept `target` with these metrics.
Every scoped rule requires an explicit `threshold`; normal hold/deadline and
pre/post capture limits apply.

| Metric | Target and measurement |
| --- | --- |
| `ProcessCpu` | Canonical positive PID text. CPU is percent of total machine capacity, 0–100. The first observation pins its full UnixMicroseconds lifetime. Optional paired `expectedStartToken` / `expectedDomain` rejects a stale selection. An absent initial PID returns `notObserved`; a reused PID never inherits the target. Background watches preserve the initial pin across all captures. |
| `ApplicationCpu` | Exact executable path, exact `.app` path, or exact case-sensitive public process/app name resolving to one executable path. Sums observed matching CPU percentages as percent of machine capacity. |
| `ApplicationMemory` | Same matching. Sums resident bytes in MiB; this can count shared pages more than once. No private-commit or physical-footprint substitution. |
| `ApplicationNetwork` | Same matching. Maximum of summed receive and summed send rates, decimal Mbps, across all interfaces. Requires server `--traffic`; observations must join full lifetime plus executable path, using current segments and readable rates. |
| `JobCpu` | Exact launchd label in the caller's bootstrap context. Verified direct host CPU, percent of machine capacity. |
| `JobMemory` | Same verified host, resident MiB. |
| `JobNetwork` | Same verified host, decimal Mbps as above; requires `--traffic`. |

App matching uses exact paths, without Windows case folding. A `.app` selector
includes executable paths under that bundle's `Contents/MacOS/`; other nested
helpers, workers and reparented descendants are not automatically attributed.
A name matching multiple executable paths contributes no reading; use an explicit
path to resolve ambiguity. Once resolved, an executable-name target stays bound
to that exact path, including across background watch captures. Groups include
observed members only. Missing member readings and compacted observations stay
unavailable rather than contributing fabricated zero.

Job rules require a unique label and unique host PID with native verified lifetime
identity matching the current process observation. Inventories refresh roughly
every five seconds; readings require an available, complete inventory less than
15 seconds old and not later than the observation. Reported PIDs alone, shared
hosts, stale/unknown inventories and changed bootstrap contexts do not contribute.
A label can follow a verified replacement host in the same context, but a lifetime
change resets the sustained hold. Watch context binding includes the native reader
context identifier and reported UID/manager; it is not a machine-wide launchd domain
identifier. Job workers are deliberately excluded. Inventory refresh uses the last
fresh snapshot valid at each sample, so a newly completed poll never supplies future
evidence to an older sample or resets an otherwise valid long hold.

Gaps, missing readings, collection errors, changed target identities and traffic
session changes reset a sustained run. CPU thresholds follow MCP's machine-capacity
units; they are not the desktop GUI's one-core-equivalent targeted thresholds.
Resident thresholds range from 0 to 1,048,576 MiB and network thresholds from 0
to 100,000 Mbps. Network rules do not enable traffic themselves or use socket
endpoints. A missing rate remains unavailable; an observed zero is valid.

Saved incidents keep the exact private target, native trigger metric and any pinned
host lifetime. To preserve compatibility with desktop incident rendering, scoped CPU
trigger thresholds/peaks are serialized in the existing one-core-equivalent units
by multiplying by the recording Mac's logical processor count. Public rule inputs,
responses and saved comparisons remain machine-capacity percentages, recomputed
from retained process readings; no remote-machine CPU-count conversion is needed. Their timeline header uses the compatible CPU/memory/network resource
metric; readers and comparisons recover the scoped metric from trigger metadata.
Saved scoped comparisons use each recording's own target/lifetime and traffic,
without joining identities across files. Public recording and comparison responses
include an explicit unit and omit target paths, job labels and private identities;
watch status also omits them. No GUI capture rule or launchd job is modified.

For example, `record_incident` can receive:

```json
{"filePath":"/absolute/new.mmincident","metric":"ApplicationMemory","target":"/Applications/Example.app","threshold":512,"holdSeconds":5,"durationSeconds":60}
```

A background rule can receive `metric: "JobMemory"`, `target: "com.example.worker"`,
`threshold: 256`, `holdSeconds: 10` and an explicit existing output `folder`.

All tools return schema-1 diagnostic envelopes. Supported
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
python3 tools/smoke-recording.py --cli /absolute/published/MacMon.Cli
```

Publishing writes fresh self-contained development directories under
`artifacts/hosts/<rid>/`, pins runtime 10.0.14, carries native collectors and helper
executables, and ad-hoc signs the hosts and native helpers. It accepts `osx-x64`
for cross-publishing; executing Intel builds still requires Intel hardware.
Release publishes bundle managed assemblies into each host without compression.
Native libraries and helper executables remain alongside the host for signing
and direct loading, including the CLI update verifier. Keep the complete directory
intact; the executable alone is not the complete package.
Official CLI and MCP ZIPs are separately Developer ID signed and notarized by
the release workflow; see the [MCP setup guide](MCP.md). Development output is
ad-hoc signed. Generated artifacts are ignored by git.

The native smoke exercises the live CLI commands and all 26 MCP tools, validates
discovery schemas/read-only hints, protocol-only stdout, endpoint omission, response
budgets, native lifetime matching/mismatch and EOF shutdown, all from a temporary directory outside the checkout.
The four archive protocol calls verify unavailable historical evidence without
creating missing files; positive saved-data queries, redaction, read/write
coexistence and paging are exercised by the host fixture tests.
It also checks missing manual selections, native sensor/traffic availability,
default-disabled tools, and an explicitly enabled MCP process with discovered
interface/GPU IDs and a physical SSD selection where present. The watch PTY smoke
enables both features and exercises the sixth tab as well as terminal restoration.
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

### Archive and incident acceptance — December 5, 2026

Interactive watch was committed and pushed as `895196e` before the archive work.
The read-only archive/incident slice adds 18 tests to the existing 20 host/watch
tests. Coverage includes exact-path identity, foreign-policy rejection, public-name
filtering, DST calendar coverage, unavailable/invalid preservation, reading beside
a GUI writer lease, atomic trend replacement, CLI/MCP agreement, incident metadata,
default-library filename reads, cancellation ownership and budget-safe paging.

`bash tools/verify.sh` passed with zero build warnings, 987 Mac tests passed
(one skipped), all 38 host/watch/archive tests passed, 15 tooling tests passed,
native syntax checks passed and the localization audit reported zero errors.
The final focused host run also passed all 38 tests.

Published self-contained arm64 hosts passed the source-free native smoke: seven
live CLI commands, all twelve MCP tools, read-only annotations/schemas, expected
process identity matching/mismatch, protocol-only stdout and EOF shutdown. The
four historical protocol calls returned unavailable historical evidence for
explicit missing paths and created no files. Positive saved-evidence CLI and MCP
queries are covered by the committed-format fixture tests above.

### Device, sensor and traffic acceptance — December 5, 2026

The archive/incident slice was committed and pushed as `9339f30` before this work.
The new monitoring tests cover startup validation and opt-in defaults, immutable
configuration, unavailable manual selections, CLI option forwarding, expired CPU/
fan/disk readings, zero RPM, confirmed fanless state, GPU association, full process
identity, private-path omission, exec segments, retained totals versus rate quality,
native traffic session reset after idle shutdown, independent watch traffic sorting,
and bounded concurrent observations.

`bash tools/verify.sh` passed with a zero-warning Release solution build, 987 Mac
tests passed (one skipped), 50 host tests passed, 15 tooling tests passed, native
syntax checks passed and a zero-error localization audit. The final focused suite
passed all 51 host tests after tightening unavailable-device metadata and adding
the traffic concurrency bound.

Published self-contained arm64 hosts passed the expanded native smoke: device
discovery; missing manual disk/interface/GPU selection without fallback; native
CPU/GPU/fan readings; source-owned traffic; all 15 MCP tools; default-disabled
sensor/traffic responses; and a separate enabled MCP process using discovered
interface/GPU IDs and an internal physical SSD selection. Enabled sensor and traffic
queries returned `ok` on this Mac. The real PTY watch smoke passed all six tabs,
search, sort, pause/resume, help, resize, Q exit zero and Ctrl+C exit 130, with screen
and cursor restoration. Other hardware remains subject to native provider coverage;
Intel, fanless-device and macOS 15 execution are not claimed by these runs.

### Historical evidence and diagnosis acceptance — December 5, 2026

The device/sensor/traffic slice was committed as `b134b71` before this work.
Eighteen additional host test cases cover original clock/identity preservation,
read/write coexistence, missing/invalid/future-format preservation, exact sidecar
digest matching and corrupt-sidecar isolation, CLI/MCP agreement for all three
interfaces, partial versus empty event coverage, hidden-text filtering, name
omission, validation before collection, cancellation ownership, missing-checkpoint
fallback, weighted/gapped observations, rollback/boot ambiguity, frozen incident
selection/events, foreign-domain rejection, whole-query event counts beyond display
pages, and response-budget history paging.

`bash tools/verify.sh` passed: zero-warning Release solution build, 987 Mac tests
passed (one skipped), all 69 host tests passed, 15 tooling tests passed, dual-architecture
native syntax checks passed and localization reported zero errors. Existing GUI
history restoration/checkpoint/sidecar regressions pass against the extracted codec.
Only the GUI's new runtime reference and its transitive headless dependency were
added to the existing GUI/test lockfiles; pinned package versions are unchanged.

Published self-contained arm64 hosts passed the expanded source-free native smoke:
all eighteen MCP tools, actual native event source-coverage metadata, private-text
and name omission, five-second live Mac diagnosis, missing checkpoint/incident
queries without file creation, existing monitoring/identity/budget contracts,
protocol-only stdout and EOF shutdown. CLI `history`, `events` and `diagnose` passed
the corresponding historical evidence contracts. Positive saved-data reads and
saved diagnosis agreement are covered by committed-format fixtures in the host
suite. Native report/log coverage remains dependent on caller access and retention;
no physical Intel, macOS 15 or official signing/notarization acceptance is claimed.

### CLI grouping and CSV acceptance — December 6, 2026

The preceding device/sensor/traffic and history/diagnosis commits (`b134b71` and
`6cd8824`) were pushed before this slice. Sixteen additional host cases cover
case-sensitive executable grouping, resident-byte sorting and unknown sums,
whole-group search before limits, bounded full member identities, exec transitions,
watch startup/toggle selection, grouped query CSV, quoting/formula protection,
invariant values and opaque tokens, empty/unavailable metadata rows, on-demand
CSV/JSON freshness agreement, full saved checkpoint/incident exports, exclusive
interval ends and gaps, cancellation/failed-input preservation, and source aliases.

`bash tools/verify.sh` passed with zero build warnings, 987 Mac tests (one skipped),
84 host tests, 15 tooling tests, native syntax checks and clean localization. The
final focused host run passed all 85 tests after sharing freshness projection
between CSV and JSON and adding its on-demand acquisition regression.

Published self-contained arm64 hosts passed the expanded native/protocol smoke,
including individual/grouped CSV, member identity, raw-unit headers, no executable
paths, and preservation of an existing destination when a source is unavailable.
Existing live/history/diagnosis and all eighteen MCP contracts still pass. The real
watch PTY passed grouping on/off, all six tabs, search, sorting, pause/resume, resize,
Q and Ctrl+C with cursor/screen restoration. Positive complete saved-file exports
are exercised by format-valid history and incident fixtures through the actual CLI
command action, independently of its paged queries. Physical Intel/macOS 15 and
official distribution acceptance remain external gates.

### CLI pins and saved preferences acceptance — December 6, 2026

Grouping/CSV commit `e992214` was pushed before this slice. Twenty additional host
cases cover missing-store reads without directory creation, private permissions,
round-trip views/pins, invalid/future/foreign-policy/unknown-feature preservation,
file size and symbolic-link bounds, concurrent/stale/busy writer rejection, reset
backups, explicit false/empty option precedence, no-save bypass, saved Traffic
without provider activation, public settings output, pin insertion order and
selection, missing readings, boot/PID reuse, exact-path/fallback grouping, search
and help input, independent sorts, canonical identities, pin capacity and visible
pin rendering beyond search/top/200-group query limits.

`bash tools/verify.sh` passed: zero-warning Release build, 987 Mac tests (one
skipped), 105 host tests, 15 tooling tests, dual-architecture native syntax checks
and zero localization errors. After the native terminal check exposed a renderer
using the table before pin decoration, the final focused suite again passed all
105 tests with assertions on visible text and selection preservation.

Published self-contained arm64 hosts passed the native CLI/MCP regression smoke,
including all eighteen MCP tools and prior grouping/CSV/history/diagnosis contracts.
The final real PTY run passed individual and grouped pins, pinned-only mode, search,
sorts, grouping, all six views, pause/resume, resize and terminal restoration. A
second process restored saved views and both pin kinds with newly generated
host-local group IDs. Ctrl+C exited 130 after saving preferences; settings show
omitted private bindings and reset preserved the exact previous file in a backup.
Native files had mode 0600. All persistence acceptance used disposable explicit
CLI settings paths; no GUI or personal default preferences were changed.

### CLI recording acceptance — December 6, 2026

Pins/preferences commit `ada71f0` was pushed before this slice. Fourteen new host
cases cover CLI-created incident round trips and CSV, private file permissions,
validation/no-clobber/locked-output rejection before sampling, no-trigger and
cancellation preservation, destination revisions, observed-time holds and peak
retention, missing/gap/device changes, native traffic session/totals/quality without
endpoints or rebaselining, observation/process budgets, optional event coverage,
explicit watch flags, directory ownership, corrupt/future file/clock preservation,
checkpoint resume, display pause, single-sampler ownership and changed-file failure.

`bash tools/verify.sh` passed with zero build warnings, 987 Mac tests (one skipped),
all 119 host tests, 15 tooling tests, dual-architecture native syntax checks and
zero localization errors. Both recording smoke scripts also pass Python syntax
checks. Existing GUI history restoration and read-only host contracts still pass.

Published self-contained arm64 hosts passed all three native smokes. The new
`tools/smoke-recording.py` created private native incidents with traffic/events,
read them through `incidents read`, diagnosed frozen evidence, exported CSV,
recorded a threshold/pre/post capture and preserved an existing destination on
no-trigger and Ctrl+C exit 130. The expanded PTY verified that committed history
grows while display pause is active, resumes history/trends across new watch
processes, saves on Ctrl+C, and preserves pins/preferences and terminal restoration.
The CLI/MCP regression smoke passed all eighteen existing MCP tools and their
monitoring/history/diagnosis/CSV/privacy contracts. All recording acceptance used
disposable explicit files/directories; no GUI recording locations were changed.
Physical Intel/macOS 15 and official distribution acceptance remain external gates.

### CLI layout, color and interaction parity — December 6, 2026

Watch now uses WinMon's terminal palette, responsive resource gauges and histories,
full-width selection, aligned human-readable units, bottom status/keys, F-key tabs,
numbered sorts, horizontal columns and frozen scrollable details. Added controls
cover Top/All, app bundles, Job label pins, verified Job/worker metrics, historical
navigation and Usage periods, native traffic toggling and traffic total periods.
The no-argument entry point opens watch. CLI list commands support All or 1–1000
rows and public app filtering; MCP retains its original bounded query contracts.
CLI settings debounce changed-field merges under the private writer lock and retry
failed saves. No GUI preferences or archive formats were changed.

The full verification run passed a zero-warning solution build, 987 macOS tests
(one skipped), 134 host tests, all 15 tooling tests, dual-architecture native syntax
checks and localization. After the final connection/Unicode/retained-traffic
regressions and view-control refinements, the focused host suite passed all 136
tests. Coverage includes exact ANSI resource/selection colors, four terminal sizes
in both dimensions, Unicode cell widths, full details, historical selection and
unavailable-history behavior, Job identity/worker boundaries, concurrent settings
field merges and CLI/MCP bounds. A rendered color preview was inspected.

Self-contained arm64 publishing succeeded. The CLI/MCP native regression smoke
passed all eighteen tools and existing CSV/history/diagnosis/privacy contracts.
The final published CLI passed the expanded real-PTY smoke: all six tabs, sorting,
pins/grouping, per-tab search, details, retained history, Top/All, column navigation,
traffic periods/toggling, resizing, saved-control/pin restoration, recording during
pause, Q and Ctrl+C with screen/cursor restoration. All settings and recordings
used disposable explicit destinations. Intel/macOS 15 execution and official
signing/notarization remain separate acceptance gates.

### MCP parity and session investigations — December 6, 2026

Compared against the freshly pulled WinMon `f1c020c`. MacMon MCP now exposes 26
tools, adding native incident recording, recorder status, retained session history,
multi-metric trend summaries, incident comparison and watch start/status/stop.
The 147 host tests pass, including private new-file publication, no-trigger and
cancellation behavior, peak selection, PID reuse, response-budget contributor
trimming without losing history timestamps, archive coverage, invalid inputs,
comparison privacy and watch deadline/count/stop/disposal behavior.
`bash tools/verify.sh` passed with a zero-warning solution build, 987 macOS tests
(one reported skip), all 147 host tests, all 15 tooling tests, dual-architecture
native syntax checks and the localization audit.

Self-contained arm64 development hosts publish successfully. The native CLI/MCP
regression smoke passes discovery of all 26 tools, mutation annotations, real
record/read/compare, existing-file preservation, retained history, missing archive
semantics, watch state across separate stdio requests and EOF shutdown with an
active watcher. This milestone originally covered system-resource rules; scoped
Mac process/app/job rules are described above and in the later acceptance note.
Physical Intel/macOS 15 and official signing/notarization acceptance remain
separate gates.

## Remaining CLI parity workflows — December 6, 2026

Watch uses WinMon's titanium header, blue selected tabs/rows, cyan key hints, green enabled indicators, gold pinned Jobs, semantic warning colors and neutral panel borders. Resource names sit in rounded panel borders; narrow terminals retain totals and native units. Help and full details scroll. Changing terminal width reveals the active sort column again. Display pause keeps collection, recording and hardware refresh running.

Connections groups exact executable paths, retains unknown owners by lifetime, and supports application filters, executable pins and eight sorts. R selects since-start, 1, 5 or 30-minute totals. Partial periods and missing segment baselines remain explicit. Details include observed process identity/start time and optional `--include-paths`. Current native footprint, file count and nice readings are separately timestamped and never substituted into historical samples.

Additional commands:

```sh
MacMon.Cli jobs --duration 5 --workers --status running --sort cpu --format json
MacMon.Cli settings set --top 10 --network true --traffic-seconds 300
MacMon.Cli history investigate --cli --peak --metric Cpu --format json
MacMon.Cli history trends --cli --metric Cpu --hours 24 --format json
MacMon.Cli export --cli --kind resources --output /absolute/resources.csv --format json
MacMon.Cli incident inspect /absolute/capture.mmincident --peak --format json
MacMon.Cli incident compare /absolute/first.mmincident /absolute/second.mmincident --format json
MacMon.Cli incident record --output /absolute/app.mmincident --metric ApplicationCpu --target Safari --threshold 25 --duration 60
MacMon.Cli incident watch /absolute/existing-folder --metric Cpu --threshold 80 --for 10 --keep 20 --maximum-seconds 3600
MacMon.Cli crashes --days 7 --format json
MacMon.Cli update check --format json
MacMon.Cli update install --download-directory /absolute/existing-folder
MacMon.Cli --language fr watch
```

Targeted recording supports ProcessCpu, ApplicationCpu/Memory/Network and JobCpu/Memory/Network. CPU is machine-capacity percent, memory is resident MiB, and network is observed decimal Mbps; network requires `--traffic`. Process targets bind full lifetime identity, application names resolve to one exact executable path, and job labels are verified in the caller's bootstrap context. Job thresholds describe the direct host; `jobs --workers` is an explicitly separate observed-descendant sum. Continuous watching binds its target before repeated captures, supports count/deadline/cooldown limits and prunes only owned, unchanged completed captures. Ctrl+C ends with 130.

Inspection accepts `--at UTC` (nearest retained sample within two seconds), `--index N`, or `--peak`, with before/during/after windows and started/stopped process evidence. Public outputs omit private target paths. Crash recurrence groups native signatures and reports coverage, counts and versions without raw report text or paths.

All six saved export kinds use retained evidence. CLI recordings write bounded, private digest-correlated `.cli-evidence.json.gz` companions for Jobs, Connections and Traffic. Keep the companion beside its recording. Standard GUI investigation companions also supply retained connection/traffic observations when available. An absent kind returns unavailable and preserves an existing export; valid empty observed kinds emit metadata. Missing counters stay unavailable. Endpoints require explicit recording and export opt-in. Usage is derived only from saved intervals and retains incomplete coverage.

`--language` selects localized command descriptions, option help, watch controls, status and metadata labels from all ten product languages; command/option identifiers stay English. Human numeric output uses the selected culture, while JSON, CSV and stored identifiers remain invariant. `settings set` changes CLI preferences without collection; `--no-settings` is the isolation option for scripts.

Official CLI archives carry a build-time trusted update key. Checks verify signed, bounded metadata and installs download a length/checksum-verified portable ZIP; close sessions and extract it to complete installation. Development builds without a trusted key return unavailable. `tools/package-cli-release.sh` signs and notarizes CLI assets before publication; official credentials and physical Intel/macOS 15 acceptance remain release gates.

### Completed CLI parity verification — December 6, 2026

The solution builds without warnings. Full verification passed 987 macOS tests
(one reported skip), 176 host tests, dual-architecture native syntax checks and
the localization audit. After the final release-publisher integration, all 17
tooling tests passed, including required CLI asset completeness and archive
integrity. Final host tests also passed with preserved native Jobs identity and
context fields. The terminal color preview was rendered and inspected.

Published self-contained arm64 hosts passed source-free CLI/MCP regression and
bounded/threshold recording smokes. The completed CLI smoke passed continuous
capture, owned-file retention, peak/nearest inspection, comparison and all six
saved export kinds; the bundled Ed25519 verifier accepted RFC8032 and rejected
altered bytes. Real-PTY coverage checks views, pins, grouping, search, sorting,
pause, resize, persisted preferences, recording and screen/cursor restoration.
All acceptance files and settings used disposable explicit destinations.

### Scoped MCP incident capture — December 6, 2026

`record_incident` and `start_incident_watch` now accept ProcessCpu,
ApplicationCpu/Memory/Network and JobCpu/Memory/Network targets. Process pins and
resolved app paths persist across watch captures. Job attribution requires unique
verified native hosts, fresh caller-context inventory and unchanged context
identity, including reported UID/manager. Workers are excluded. Inventory refresh
uses the previous valid snapshot for earlier samples, preserving holds longer
than the refresh interval without using future evidence.

Tests cover PID reuse and expected identity, absent initial PIDs, ambiguous names,
exact-case executable/bundle membership, missing/duplicate resident readings,
full-lifetime/current-path traffic joins, traffic session changes, stale/future and
shared job hosts, job restarts and bootstrap-manager changes. All seven scoped
metrics produce readable incidents and frozen comparisons without private target
exposure. Saved scoped CPU triggers retain the desktop's one-core unit convention;
public inputs/readings remain percentages of machine capacity.

Verification includes zero-warning builds, the full 987-test macOS pass (one
reported skip), all 17 tooling tests, native syntax/localization checks and a final
178-test host pass with the hold-across-refresh regression.

Published self-contained arm64 hosts passed the complete 26-tool CLI/MCP native
regression smoke. Real captures covered ProcessCpu with expected lifetime,
ApplicationMemory with an exact executable path, and JobMemory for a verified
native launchd host with a six-second hold spanning an inventory refresh. Public
units and target omission, traffic opt-in rejection, job watch state/stop, active
watch EOF shutdown and enabled sensor/traffic behavior all passed. Temporary
explicit destinations were used; no job control or GUI configuration changes were
performed. Physical Intel/macOS 15 and official distribution acceptance remain
separate gates.

## Final CLI parity refinements — December 6, 2026

Hardware allocates most of the row to the specification value and formats native
inventory fields as labels and readable capacities/link rates. Connections display
all member PIDs beside executable names. Headings use neutral text, titanium for
the active sort and cyan shortcut numbers. Pin markers stay gold during selection;
row values retain ordinary/selected colors. Help and footers use bracketed key caps,
with shorter footers at narrow widths so Quit remains visible.

Command and option descriptions now use the product language, alongside localized
watch actions, status, metadata labels and invariant command/option identifiers.
Ten CLI catalogs contain 208 audited keys; the verifier checks all catalogs and
format placeholders. Display localization preserves process names, executable paths,
search values and machine-readable JSON/CSV fields. Existing English descriptions
retain detailed measurement and privacy guidance.

`history trends --cli --metric Cpu` and `export --cli --output /absolute/output.csv`
resolve the CLI checkpoint/trend paths directly. Both accept `--record-directory`
for explicit recording folders. `--file` and `--cli` are mutually exclusive;
`--record-directory` requires `--cli`. Existing `trends` remains available.

Incident inspection/investigation now reports metric-specific contributors,
per-process before/during/after sample means and changes, started/stopped lifetimes,
saved trigger units and mapped native event metadata with coverage. Text output
includes each section. Historical timer frequency is used for comparison windows
and event positioning. Missing values are not zeros; different lifetimes and
executable paths do not share process means. System memory contributors are resident
bytes; scoped memory is resident MiB. Disk contributors are observed process I/O
across devices, not measured per-process disk activity/latency. Device GPU and
thermal metrics have no fabricated process contributors. Events without verified
native lifetime-domain attribution remain unlinked; raw event text and target paths
are omitted. Scoped saved CPU trigger metadata retains its explicit one-core unit,
while live/resource/contributor CPU readings use machine capacity.

Fresh Jobs views and `jobs` include observed workers by default; `--workers false`
selects direct-host metrics. Saved explicit choices remain unchanged. Snapshot uses
Top 10; process and connection commands default to 20. Crash recurrence accepts
1–90 days, subject to native report retention, read budgets and explicit coverage.

Verification passed a zero-warning solution build, 987 macOS tests (one reported
skip), 192 host tests, 17 tooling tests, dual-architecture native syntax checks
and the expanded localization audit. Published arm64 hosts passed real-PTY
navigation, selected views/pins/settings, recording through pause and shutdown,
all six saved export kinds, incident inspection/comparison and signature checks.
The PTY additionally exercised CLI trend/export path shortcuts and contributor
inspection on its own recorded data. Published command help passed in all nine
translated languages, and the final color preview was inspected. Temporary,
explicit settings and evidence destinations were used throughout. Physical Intel/
macOS 15 and official distribution signing/notarization remain release gates.

## Next slices

1. Complete distribution signing/notarization and additional physical Intel/macOS
   acceptance. CLI collection, recording and saved-evidence workflows are implemented;
   historical queries remain read-only; MCP incident recording is explicitly opt-in.


## Reconciled MonCore acceptance (December 6, 2026)

MonCore 6.0.2-macos.2 and the 0.1.0-preview.4-macos.5 shared hosts pass locked
restore and a zero-warning Release build. The accepted full verification run uses
package-to-output byte checks before running the 987 Mac and 192 host tests;
older equal-timestamp host DLLs in ordinary outputs were detected and replaced.
Published arm64 CLI/MCP DLLs also match the staged archives. Native protocol
smokes, all MCP contracts (including opt-in sensors/traffic and recording/watch),
real PTY views/preferences/pins/pause/resizing/cancellation and native recording
with saved evidence/CSV/thresholds/atomic cancellation all pass. Package/source
provenance is recorded in the [manifest](../dependencies/shared-packages.json).
Logs are in `artifacts/handoff/hosts-smoke.log` and `verify-final.log`. This is local
macOS acceptance; package archives remain local development artifacts and can be
rebuilt from the pinned source commits.


## Native package acceptance — December 6, 2026

Validated on Apple M2 Pro / arm64, macOS 26.6.2 (25G83), SDK 10.0.401.
Both main branches were pulled: MacMon `cf806988a8772fc977b953739c488155b3e39610`
and WinMon `8d28221dba2604bb7e19e0d5dafcc454ada63736`. Bootstrap still uses
host source `6fec2a16deefb0e7e72975e7cfac23d3e7035158`.

The initial sandbox restore failed with NU1900 because NuGet vulnerability data
was inaccessible; the approved unsandboxed run restored successfully. Bootstrap
then rejected all four Windows-recorded archive hashes. As documented in
[package provenance](../dependencies/moncore/README.md), new versions
`MonCore 6.0.2-macos.3` and hosts `0.1.0-preview.4-macos.7` carry the Mac-built
bytes without overwriting an existing identity. Source commits are unchanged.
All package references, provenance SHA-256/SHA-512 hashes and dependency locks
were refreshed. Two separate clean builds reproduced all four new hashes.

- Bootstrap: 1,624 portable core tests and 39 shared headless tests passed.
- Explicit locked restore and `bash tools/verify.sh --smoke` passed. Release
  solution build: zero warnings/errors. Provenance verification matched four
  archives and 14 copied DLL outputs against the locks.
- Mac suite: 987 passed, one skipped (the opt-in disposable launchd control
  test); the explicit documentation gallery is excluded by the default run.
  The launchd control test then passed separately with
  `MACMON_LAUNCHD_CONTROL_SMOKE=1`, including disposable job start/restart/stop
  and cleanup. Host suite: 192 passed. Python tooling: 17 passed.
- Clang layout and all three collector/helper checks passed for arm64 and
  x86_64. Swift desktop/update integration and CLI signature verifier type checks
  passed for both architectures.
- All ten native smokes passed: resources, IPv4/IPv6 probes, connections,
  traffic, launchd, application registration, process details, disk sensors,
  CPU/GPU/fan sensors, and hardware inventory. Protected processes remained
  explicitly unavailable; connection/traffic coverage remained partial as
  designed. Launchd read 512 jobs and matched all 253 reported running lifetimes.
- The rebuilt app ran for 120 seconds with an isolated diagnostic profile,
  collected 120 resource/connection samples, and exited cleanly. The explicit
  gallery test passed and generated 17 PNGs; process, jobs, compact and light
  layouts were visually inspected.
- Self-contained arm64 CLI/MCP publishing passed with runtime 10.0.14 and ad-hoc
  signed native assets. `smoke-hosts.py`, `smoke-watch.py`,
  `smoke-recording.py`, and `smoke-cli-parity.py` all passed, covering native
  CLI/MCP contracts, target lifetime/privacy, sensors/traffic, launchd capture,
  watch terminal restoration, private recordings, retention, all six saved
  exports, and positive/negative native Ed25519 verification.

Local logs are `artifacts/bootstrap-shared-macos.log`,
`restore-locked-macos.log`, `verify-macos-smoke.log`, `publish-hosts-macos.log`,
`hosts-smoke-macos.log`, `watch-smoke-macos.log`, `recording-smoke-macos.log`,
`cli-parity-smoke-macos.log`, `launchd-control-smoke-macos.log`, and
`ui-gallery-macos.log`. UI images and diagnostic
samples are under `artifacts/native-validation/`. Intel Swift/Clang checks are
cross-compilation evidence; execution of these builds on physical Intel hardware
was not performed.

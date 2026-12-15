# MacMon App guide

[All guides](USER-GUIDE.md) · [MacMon App](APP.md) · [MacMon CLI](CLI.md) · [MacMon MCP](MCP.md)

Use the desktop dashboard to find busy apps, compare resources at the same moment and preserve an incident for later investigation.

## Start with a task

- **Find a slowdown now:** sort Processes by CPU, GPU %, resident memory or disk I/O. Select a row for Properties; switch to Grouped to compare exact executables.
- **Investigate a spike that passed:** enter Capture, select its moment on the chart and inspect retained processes. Open History for before/during/after comparisons.
- **Keep evidence:** use History → Save incident before the observations expire, or configure Automatic captures for a recurring threshold. Review saved files before sharing.
- **Check network activity:** open Connections, then enable optional Process traffic in Preferences if you need per-app rates. Endpoints and traffic measurements have separate coverage.

## Get started

Download the desktop app ZIP from [MacMon releases](https://github.com/galenblakeman/MacMon/releases). Extract the ZIP for your Mac, move **MacMon.app** to **Applications**, and open it. Choose `osx-arm64` for Apple Silicon or `osx-x64` for Intel. Self-contained packages include the .NET runtime; no separate runtime installation is needed.

Monitoring runs without administrator privileges. macOS can deny access to individual processes or hardware counters; missing readings stay unavailable and are retried.

MacMon requires macOS 15 or later. Official release apps are Developer ID signed and notarized; local development packages are ad-hoc signed. Local desktop validation covers the M2 Pro on macOS 26.6.2. Native Intel release-runner checks have passed, while physical Intel desktop use and macOS 15 execution still need hardware acceptance. See the [release guide](RELEASING.md) for distribution and update evidence.

Activity tabs follow **Processes → Jobs → Connections → Usage → Startup**. Their shared header synchronizes one row limit and search across all five views; sort and other filters remain specific to each view. Sort/filter controls and counts stay below the tabs. Existing saved tabs migrate automatically.

## Your Mac, at a glance

Live resource readouts sit above a shared timeline, so CPU spikes, disk activity and network transfers can be compared at the same moment.

- **Watch the resources that matter.** Monitor CPU, physical memory, device-wide GPU utilization, network throughput and up to two whole disks. Hide chart traces while recording continues.
- **Compare with a recent peak.** Choose a 1, 2, 5 or 10-minute peak window in Appearance → Gauges (default 2). Arc gauges show a peak icon and used memory or disk throughput at the utilization peak, with percentage fallback. Network shows peak download; tooltips include the peak time and age.
- **Inspect a reading.** Hover or keyboard-focus a resource readout for live details and measurement definitions. Tooltips use resource-colored headings, aligned label/value columns and a separate peak footer, with macOS measurement definitions. Escape dismisses the tooltip.
- **Choose how history looks.** Use Overlay, Small multiples, Heatmap or a per-resource Focus view. Choose 2, 10, 30 or 60-minute chart ranges within retained history. Retention is independent: new installations retain 30 minutes by default, subject to memory bounds. Each chart type, including each individual Focus metric, remembers its resources and range. New Focus views show their key metric by default, and the cog keeps that metric checked.
- **Inspect each logical processor.** Choose Logical processors for a CPU history grid, with each processor on a fixed 0–100% scale. Click any cell or use the existing keyboard controls to inspect a shared moment. Missing readings leave gaps.
- **Make room.** Use the chart cog to show or hide its resource legend. Collapse the chart or activity panel with its header chevron; recording continues and the previous split is restored when both expand. Reset chart preferences in Preferences → Appearance → Theme and charts; reset applies on Save.
- **Keep it close.** Enable **Always on top**, or choose **Compact view** (⌘⇧M) for a short live resource strip. **Full view** or Escape restores the dashboard and its selections.

| Small multiples | Focus: Network |
| --- | --- |
| [![Aligned resource charts in MacMon](example/example_small_multiples.png)](example/example_small_multiples.png) | [![Network Focus view with its own throughput scale](example/example_focus_network.png)](example/example_focus_network.png) |

![MacMon Compact view with live resource gauges and two-minute peak marks](example/example_compact.png)

Drag the divider below the gauges down to reveal three live detail rows per gauge, or up to collapse them. It follows the drag and snaps open or closed on release. Focus the divider and use Up/Down, Home/End, or Enter/Space. Full and Compact share the expansion state until the window closes and start collapsed; Compact grows with the pullout. CPU shows the highest observed fan RPM, User % and System % (hover for all named fans); memory shows pressure, compressed storage and cache; disks show combined I/O, Latency and Free capacity; network shows Session received bytes, Link speed and Interface; GPU shows estimated Power, Shared memory and device name. The GPU subtitle shows only temperature when supported sensors are enabled. Frequency and temperature appear together below the CPU gauge; frequency is a macOS clock estimate, and temperature requires supported sensors to be enabled. Confirmed fanless Macs show **Fanless**; missing or disabled fan readings show **—**. The primary disk’s Free row uses the separately observed Data volume when device-specific free space is unavailable; its tooltip identifies that volume. Network Session counts observed received bytes since monitoring the current interface began; changing interfaces or resetting its counters starts a new baseline. Link is the reported interface speed, not measured Internet throughput, and may be unavailable. Disk Latency is average I/O time for completed operations in the latest interval; no I/O or missing timing data shows **—**. The I/O tooltip separates read and write throughput. GPU Power estimates watts from supported IOReport energy counters on a single Apple GPU, independently of the temperature preference; unsupported or ambiguous adapters show **—**. Other missing readings also show **—**.

Compact and full-window dimensions are remembered separately. Compact’s title bar has **Full view**, **Keep on top** and **More…**; More opens Hardware, Preferences and Export. You can also toggle Keep on top from the View menu. Choose Last view, Full view or Compact view as the startup view under Preferences → General.

Disk and Disk 2 use a fixed 0–100% estimated I/O activity scale in Overlay, Small multiples, Heatmap and the main Focus plot, matching the gauges. Focus charts follow WinMon's detail layout where native readings exist: CPU shades System CPU beneath total CPU; Network shows receive as a solid line and send as a dashed line on one scale; Disk and Disk 2 add separate read/write throughput and latency lanes before other resource lanes. Latency is milliseconds, throughput is bytes/s, and missing intervals or changed devices break traces. Windows committed-memory and dedicated-VRAM percentages are not substituted with macOS unified-memory estimates. Overlay fills appear only with one or two resources so crossings remain readable.

## Temperature and fan monitoring

Enable **Preferences → Hardware sensors → Enable hardware sensor monitoring**, then Save.
Supported temperatures appear automatically on the CPU/GPU and selected-disk gauge subtitles in full
and Compact views. Hover or keyboard-focus CPU details for named fan speeds in RPM,
sensor meaning, source and the ten-minute temperature peak. Zero RPM is a valid
reading; a confirmed fanless Mac says “No fans installed.”

Choose **Temperatures** in the chart selector for a shared temperature axis, or use
**Focus · CPU / GPU / Disk / Disk 2** for an automatic solid temperature trace on a separate axis.
Choose Celsius/Fahrenheit under Preferences → Appearance → Theme and charts. Disabling
monitoring restores the last standard chart and preserves recorded observations.
History, Longer trends and resource CSV exports include temperatures; trends retain
each observed minute’s maximum and coverage. CSV values are always Celsius.

The bundled helper reads supported AppleSMC sensors with your account’s permissions.
No service installation or administrator prompt is needed. Sensor coverage depends
on the Mac and macOS version; missing, denied and expired readings stay unavailable
and charts leave gaps. Preferences shows provider status and **Retry detection**.
CPU core averages are labeled as averages, rather than package or hotspot readings.
Initial mappings cover supported Intel CPU package/diode sensors and Apple M1–M4
core/GPU sensor groups. Unknown chips can still report supported fans.

For disk temperature, choose a **physical disk** under Preferences → Monitored devices
and enable hardware sensor monitoring. The internal Apple SSD is read through native
NVMe SMART; compatible selected NVMe devices can also expose their composite temperature.
Aggregate “All block-storage drivers,” disconnected devices, SATA drives and unsupported
USB bridges show unavailable temperature. A separate read-only helper polls every ten
seconds; readings expire after thirty seconds and clear on failed reads or selection
changes. Disk details show the source and actual acquisition time. No driver, administrator
prompt, disk unmount or SMART configuration change is required. Fan control is outside
the current provider. Physical Intel and fanless hardware
acceptance remain separate from this Mac’s native validation.

## Find the process behind a spike

Rank processes by **CPU**, **GPU %**, **resident memory**, **disk I/O**, **threads**, **name** or **PID**. CPU readings use a five-second average; row histories show 30 seconds of recorded intervals for the selected metric. Histories share a scale across visible rows and leave gaps when readings are missing.

Switch between **Individual** processes and **Grouped** executables. Groups use exact executable paths. Grouped memory is a resident sum and can count shared pages more than once.

![MacMon grouping processes by executable with combined resource readings](example/example_grouped.png)

Search by name or PID. **App Only** matches executable paths inside `.app/Contents/MacOS`, including helpers and background apps; it does not mean apps with visible windows. Bundle icons come from macOS, with a generic fallback when unavailable.

Click column headings to sort. Numeric columns always show the largest values first; text columns can reverse direction. Large counts, including threads, use locale-aware thousands separators. Choose Top 5, Top 10, Top 15, Top 20, Top 50 or All from the integrated row-limit selector. Top and search are shared across Processes, Jobs, Connections, Usage and Startup. Pin rows with the star beside their name or the row menu; matching pins stay above the rankings in insertion order and do not count against the unpinned limit. **Pinned Only** hides the ranked section.

<details>
<summary>How pins and selections follow processes</summary>

An individual pin or selection follows one process lifetime, so a reused PID cannot inherit it. Group pins follow the exact executable path and can match later instances. Search and App Only apply to pins too; a pinned process is not duplicated in the rankings.

Pins and view preferences save on clean exit. Individual pins restore only within the same boot. Historical observations can omit idle processes; unavailable values remain missing.

</details>

Properties additionally reports current native physical footprint, open files and Unix nice value where permitted. These on-demand values are separate from historical observations; nice is read-only. See [macOS capability decisions](MACOS-CAPABILITIES.md) for definitions.

Select a process for **Properties**, **Copy details**, **More…** and a confirmed termination request. More includes Pin and **Reveal in Finder**; right-click offers row actions too. Termination protects system, other-user and MacMon targets, excludes processes started after the confirmation opens, and is disabled for historical views. Unsaved work can be lost when ending a process.

For eligible live individual processes, **More… → Suspend…** asks for confirmation and **Resume** releases a stop owned by MacMon. Suspended targets keep a visible state label and action results. Suspension can block other apps waiting on that process; Resume sends SIGCONT and may also release stops made by other tools. MacMon resumes its stops before a normal quit and stays open if cleanup fails. A crash or forced quit can leave a process stopped. Grouped and historical selections cannot be suspended.

Collapse the selection action bar to make room. Processes, Jobs and Usage share that choice and remember it on restart.

Right-click a process or Job for **Copy history** and **Add auto capture rule**.
The capture shortcut opens a targeted CPU rule draft in Preferences; review its
target and thresholds before Save. Process menus and More include **Show in
Connections** and **Show in Usage**. Jobs offers **View process** for a verified
host. Connections adds **Copy traffic history** for the retained 30-second trail.

## Follow launchd jobs and their workers

Choose **Jobs** to inspect loaded launchd jobs in MacMon's current bootstrap context. Search by label, PID or observed process; filter reported state and rank by name, state, PID, CPU, resident memory or disk I/O.

![MacMon Jobs view with illustrative loaded jobs, verified direct-process readings and histories](example/example_jobs.png)

Verified direct-process readings and 30-second histories are separate from the job's reported state. Missing, stale or changed lifetimes remain unavailable. Choose **Include workers** to sum the verified host and observed descendants, excluding other job hosts. These approximate totals exclude unobserved/reparented workers; missing readings or truncated trees remain unavailable. Use the disclosure arrow beside a job to expand its observed host and descendants inline, with individual metrics and histories. Worker rows have read-only properties/copy actions. The Workers dialog remains available for a separate tree view.

Select a job for properties, copying and **Workers**, which opens an observed process tree. **Start job**, **Stop job** and **Restart job** require confirmation and a fresh check of the captured job. Actions use your current permissions and never request administrator access. The job inventory refreshes every five seconds while visible and preserves selection. Job actions keep their selected target when filters or limits hide its row and follow a newly verified host after restart.

“Not running” does not mean disabled, and the last exit status does not describe current health. Other bootstrap domains, disabled-job configuration and reparented-worker attribution are outside this inventory. Stopping does not disable a job: launchd may restart it automatically. Restart waits for the old instance to exit or for an automatic replacement. Commands target the job label, so a successful request does not guarantee its eventual state. Historical jobs, unverified running lifetimes and MacMon’s own host cannot be controlled.

Pin jobs above the ranking, or choose **Pinned only**. Pins persist by user, bootstrap manager and label. Export retained job observations as CSV from the Jobs tab, for all retained inventory or the current chart range.

Capture mode uses the most recent job inventory observed at or before the selected sample, within 15 seconds. Session-only job history is bounded to 120 snapshots / 100,000 job references and is not restored across restarts. Worker trees require matching process lifetimes and are capped at 512 nodes and 16 levels below the root.

## Investigate and save an incident

Open **History** from the right side of the chart header. Its three modes are
**Detailed history**, **Longer trends** and **Saved incidents**, all in one window
that stays open alongside the main monitor. Detailed history holds a snapshot while
monitoring continues. Select a resource, move between observations or jump to its
peak. The Comparison table shows process readings in the ten-second windows before,
during and after the selected moment, plus the change from before to during.
**At this moment** lists retained contributors with CPU, memory, I/O, GPU and network
readings. Inspect observed process traffic and process starts/stops in their tabs;
missing or compacted observations remain explicit.

**Refresh** reloads retained history and trends, preserving the resource and selected
observation when it is still retained. If it has expired, selection moves to the
latest retained observation. Refreshing an opened incident returns to retained
history; in Saved incidents, Refresh only reloads the file list. Opening a saved
incident switches back to Detailed history. Selecting a saved incident shows a
preview of its selected time, resource or capture target, and retained observation
coverage. Previews load in the background; unreadable files show an unavailable
message without replacing the current investigation.

**Save incident** opens a dialog with **±30 seconds**, **±1 minute**, **±5 minutes**
around the selected observation, or **Entire recording**. It shows how many retained
observations will be saved; missing history is never filled in. Choose a filename
and location, with MacMon’s local incident library as the default. Existing files
require a Replace confirmation. Saving preserves the current investigation and
rebases the saved selection within the chosen range.

The **Events** rail beside the detail tables expands into a resizable sidebar.
It shows available macOS diagnostic reports and retained unified-log error/fault
entries near the selected observation. Crash summaries group reports by application
and termination reason, with occurrence counts and the latest time. Native JSON
crash reports and legacy crash/explicit hang reports are supported; stackshots,
simulated reports and nonfatal diagnostics are not counted as crashes. Select a
summary, event or chart marker to inspect its details and a nearby retained moment.
Events between observations or across ambiguous clock intervals are identified.
A selected crash group highlights all of its chart markers; clicking a member keeps
the group highlighted, and clearing the group clears its highlights. Events with a
verified retained process identity open **At this moment**, select the exact lifetime
and executable path, and scroll the row into view. If the linked process is absent
from that observation, its retained identity appears with unavailable measurements.
Native reports without a verified lifetime remain time-only navigation.
No process lifetime is inferred from a PID.

Event reads run in the background when live History opens or refreshes, with limits
and timeouts shown in the sidebar. Access varies with available reports and log
retention; missing records do not establish that no event occurred. Save and Export
include collected events, and reopened incidents use their saved event data without
querying the current Mac. The rail's collapse state and width are remembered.

The **Disk I/O** detail tab inspects the selected observation, **±15 seconds**, or
**Entire recording**. It shows independent device read/write rates and retained
process I/O across all devices: mean rate, peak rate, estimated bytes, measured
seconds and readable observations. Processes remain separate by lifetime and exact
executable path; the view shows up to 128 lifetimes ordered by mean I/O. Gaps,
omitted processes and unavailable readings remain explicit. Estimated bytes use
valid recorded intervals and do not bridge collection gaps.

Regular macOS recordings contain sampled counters, so process read/write splits,
per-operation counts, touched file paths and per-disk process attribution are
unavailable. Process totals must not be compared as attribution percentages of a
selected disk. If an imported incident contains a **Recorded trace**, choose that
source for its actual read/write bytes, operation counts, boundary/loss information
and partial/unavailable status. Disk details reopen from saved observations;
no new tracing or administrator access is started by opening History.

The **Network I/O** tab uses the same three time ranges. It shows mean receive/send
rates per process identity and independent interface rates. At a selected
observation, byte totals cover the collector session. For a range, bytes are sums
of adjacent retained interval-counter differences, excluding gaps, missing
observations, session changes and counter resets. Missing totals remain unavailable,
including older recordings without interval counters. Process lifetimes, exact
paths, executable UUIDs and collector sessions remain separate; up to 128 identities
are shown. Coverage notes identify unavailable, warming, provisional and partial
collection. Per-app traffic must have been enabled when recording; opening History
never enables it. These are retained native transport counters, including loopback,
not packet captures or per-endpoint byte attribution. Saved incidents retain these
details, and **Copy details** includes the network table and measurement notes.

In **Longer trends**, **Receive** overlays receive (solid) and send (dashed) on a
shared scale, with independent minute ranges, peaks and coverage. **Send** remains
available on its own. Top marks identify minutes with retained probe timeouts,
including minutes without throughput readings. Select a minute to inspect its
probe targets, reply/timeout/unavailable counts, and average/peak latency. Missing
probe records remain explicit. **Copy details** includes both directions and the
selected-minute probe summary. The detailed Network timeline also marks retained
timeouts; clicking a mark selects its original observation. A timeout does not
establish an outage, and viewing History never starts a probe.

The **Saved incidents** library refreshes in the background, with loading, empty
and unavailable states. Refresh preserves a selected file when it remains in the
library; newer refreshes, leaving the mode and closing History cancel obsolete
results. Previews include saved diagnostic-report and unified-log coverage,
including timeouts, incomplete/uncollected sources and collection limits. Previewing
an incident reads its saved data and does not query current system events.

Selected trend summaries show source changes, clock changes and collection restarts,
including when a reading is unavailable. **Minute in progress** identifies a minute
that was still open at the frozen archive's end. Memory summaries include retained
memory percentage; disk activity summaries include that slot's read/write rates.
Missing or conflicting-source readings remain unavailable. Copy details includes
these annotations and can copy retained break information without numeric readings.

With History focused, **⌘S** opens Save incident, **⌘O** opens an incident, and
**Escape** closes History. Its native File menu provides the same actions. Save and
Open shortcuts respect the current action’s availability and cannot start a second
file operation while one is pending. Escape in the child save dialog cancels that
dialog and returns to History.

Find saved bundles under **History → Saved incidents**. Other folders chosen in
the save dialog are included for the lifetime of that History window; bundles
outside the library can always be reopened with **Open incident…**. **Export
incident…** saves the entire frozen recording through the native save picker.
Saved investigations remain inspectable after live history expires or MacMon
restarts. They are read-only observations, with process paths and captured traffic
metadata; they do not provide live process-control actions or store packet
payloads or endpoint inventories. Existing automatic text reports remain readable.

## Inspect app connections

Choose **Connections** for observed TCP connections and UDP endpoints, grouped by
exact executable path. Apps with an unreadable path stay separate by process
lifetime. Rank by TCP count, UDP count, name, received or sent traffic; search names, paths, PIDs and
endpoints; use App Only or pin executable groups above the rankings. Pins,
ranking, limits and filters save between launches. Search lasts for the session.

Properties and Copy details show the complete observed endpoint list, TCP state,
owner PIDs, observation time and coverage. **Show in Processes** follows a matching process lifetime in the displayed live or captured sample. Captured navigation preserves that moment and never substitutes a current process; stale live observations and missing retained processes cannot navigate. The selected group's action bar remains available when
search or Top hides its row. Connections shares the other tabs' collapsed-action
preference.

Collection runs once per second on the sampler, including while this tab or the
window is hidden. Capture mode shows only the exactly aligned recorded inventory;
expired or restored samples never substitute current endpoints. Connection history is bounded by retention and 100,000 endpoint/owner/traffic references, so it can be shorter than resource history. Keep history across restarts saves correlated endpoint and traffic observations for same-boot recovery; live traffic counters still start a new session. Unknown or different boots cannot supply restored connection context. CSV export includes all retained endpoint observations or the current
chart range, independently of table filters and grouping.

This is an ordinary-user descriptor inventory. macOS can deny protected processes
or individual sockets. **≈** marks partial counts; the status and details identify
unavailable process/socket counts and scan limits. Counts describe process/socket
observations: duplicated descriptors in one process are deduplicated, while a
socket shared between processes can appear under each owner. UDP has no reported
peer or TCP state in this view. Brief connections can open and close between
samples. Localhost endpoints are included; no reverse DNS lookups are performed.

Enable **Preferences → Process traffic → Observe per-app network traffic** to collect
native transport counters with your current permissions. Connections can show
receive/send rates alongside bytes observed over the last 1, 5 or 30 minutes, or since
start. The period dropdown follows App only and Pinned only. When monitoring is off, **Enable monitoring** opens Process traffic preferences for review. The small charts show combined receive/send traffic over the last 30 seconds, independently of the ranking metric; missing either direction leaves a gap. Capture
mode uses that moment's traffic and excludes later observations. Byte windows
show the retained span when history is shorter than requested. Earlier bytes first
discovered late stay in session totals and are excluded from newer byte windows.

Traffic includes loopback and stays **partial (≈)**: protected owners, unavailable
providers, short-lived processes and dropped observations can reduce coverage.
Missing rates remain missing. Totals contain observed counter differences, not
pre-monitoring traffic or adapter estimates. Executable changes keep separate
attribution even when a process retains its PID and start time. Apps with retained
traffic totals remain listed after their endpoints close. Totals and traffic
history start fresh when collection is re-enabled or MacMon restarts.

No packet payloads, DNS lookups, privileged service or persistent network
configuration are involved. Native traffic collection uses optional macOS
interfaces and falls back to unavailable when they cannot be read. CSV exports
contain endpoints and owners; traffic counters are shown in the view and copied
properties. CSVs and copied details can contain addresses and executable paths.

## See what used your Mac this session

Choose **Usage** to see observed CPU time and disk I/O by executable since MacMon started, including apps that have exited. Rows show CPU share, GPU %, seen/running process counts and last activity. GPU % is the executable’s share of total observed GPU time for the selected period, including apps hidden by search or row limits. It differs from current process GPU utilization and the device gauge. Missing GPU observations remain unavailable. **Not attributed** holds machine busy time that cannot be assigned to an app; missing intervals are excluded.

![MacMon Usage view with illustrative session totals and app rankings](example/example_usage.png)

Choose **Period → Session**, after the Usage filters and Copy/Reset buttons, for live totals or the selected Capture range. Choose **Day** or **7 days** and an end date for the durable daily archive. It retains 35 local calendar days in the archive’s original time zone, with observed seconds shown explicitly. Missing monitoring time is excluded; historical rows show lifetime observations rather than current running counts.

Search, rank, limit rows or enable App Only. **Copy** copies displayed rows and Not attributed; Export includes all apps in the selected Usage period. **Reset** begins live session totals again from now; it is disabled for historical periods. Select an app for properties, copying and Reveal in Finder. **Show in Processes** resolves an available live or retained observation by the exact executable path and lifetime.

## Look back and catch the next spike

Use **File → Close** (⌘W) to close the main window, following the configured close-to-menu-bar preference.

Use the single **Pause / Return to Live** button in the chart footer (F8) to freeze the chart timeline and process list while recording and the top readouts stay live. Return to Live catches the chart and process list up to the latest readings. The footer shows the selected time and history-range controls. Click a moment to open its capture card; focus the chart and use Left/Right to step through samples, Home/End for visible boundaries, and Escape to return to Live. The chart header keeps layout/configuration on the left and History on the right. Auto captures sits in the top window header without a numeric badge; its tooltip and menu retain capture details. Resource configuration opens in a popup without changing plot height. Live charts use relative time labels; captured readings use clock times. Application actions are available from the native menus. Compact view keeps Full view and Always on top beside its status line, with secondary actions under More.

**Copy capture** copies the current resource summary and process rows, including averaging notes. Historical samples can omit idle processes; memory-pressure and compressed-memory details remain live.

Optionally enable **Preferences → Monitored devices → Enable latency probes** and enter one to three host names or IP addresses. MacMon sends one ICMP echo every five seconds, rotating targets through the system route independently of the selected interface. No probes are sent by default. Timeouts can reflect filtering and do not establish an outage. History → Connections shows the selected interface rates and the most recent probe within five seconds; minute network trends retain reply/timeout/unavailable counts and reply latency.

Open **History → Longer trends** for a frozen 24-hour or seven-day view of minute averages and observed peaks. Missing, partial and changed-source minutes are not connected. Preferences → History → **Keep 7-day resource trends** controls this independent archive; turning it off deletes saved trends. **Clear resource trends…** removes the saved trend archive after confirmation while leaving trend recording enabled and daily Usage intact. Clearing applies immediately, even if Preferences is later cancelled. No process identities are stored in the resource trend archive.

Click a trend minute or focus its chart and use Left/Right, Home/End, or the
previous/next buttons to select it. The selection shows its reading, peak, observed
seconds and local UTC offset. **Open detailed history** (or Enter with the chart
focused) opens the exact retained peak. If that peak has expired, MacMon searches
the newest 200 saved incidents across its incident folders for the same timestamp,
value and resource identity. Older trend archives without a peak timestamp can
open a retained observation within the selected minute. Missing or changed-source
minutes cannot supply detailed readings; when no saved bundle matches a known
peak, MacMon keeps the current investigation and reports that no incident was found.

Enable **Keep history across restarts** under Preferences → History to checkpoint bounded resource/process history about once a minute and save it again on clean exit. Reopening restores recent observations in Capture mode. A crash can lose readings since the last completed checkpoint. Session Usage starts fresh; daily Usage persists independently. Recent same-boot investigation intervals and native traffic are correlated with the resource checkpoint; unknown or different boots cannot supply process/traffic context. Saved incident bundles and text reports remain available.

### Automatic captures

Configure a threshold, duration and cooldown for system CPU/GPU, estimated memory usage, primary/second-disk estimated I/O activity, network throughput or any one process's CPU. Built-in triggers also support CPU/GPU and selected-disk temperatures in °C, plus disk latency in milliseconds. Temperature rules require hardware sensor monitoring and readable sensors. Use **Apps and jobs → Add rule** to choose an Application or Job target, an exact executable path or loaded job label, and a CPU, resident-memory, or network condition. The rule list supports up to eight targets per metric, with separate enable, edit, remove, and discard controls. Add or update the open rule before saving Preferences. Right-click a process or job and choose **Add auto capture rule** to open a prefilled rule draft. Job readings cover only a freshly verified, unshared host; workers are excluded. Network rules require per-app traffic monitoring. Open **Auto → Automatic capture preferences…** or Preferences → Automatic captures. The editor has **Built-in triggers**, **Apps and jobs**, and **Report options** tabs; report options include cooldown, save location, and notifications.

A fired rule marks the peak, saves a local text report and gathers an incident bundle with up to 30 seconds before the peak and 30 seconds after the trigger. Shutdown finishes pending incidents with the observations collected so far. At most eight incidents can gather context at once; queue limits and save failures are reported. Choose a capture to inspect its retained peak, or reopen its incident after history expires. Find bundles under **History → Saved incidents**. Reports default to `~/Library/Application Support/MacMon/Captures`, with automatic bundles in its `Incidents` subfolder. Each folder keeps its newest 200 owned reports and automatic bundles; manual incident-library saves are preserved. Changing folders leaves existing files in place. Notifications are optional.

## Export readings as CSV

Choose **Export** for resource history, retained process/job/connection observations or selected-period Usage totals. History exports offer all retained samples or the current chart range, then a native save dialog. Usage exports the session, selected historical chart range, day or seven-day period chosen in Usage, regardless of table filters. An unavailable historical period cannot fall back to live session totals.

CSV columns and stored identifiers stay invariant when the UI language changes. Memory uses binary units in the UI; disk I/O uses decimal units and excludes network traffic. Exported process history contains retained observations, not every process in every interval. Local reports and exports can contain process names and executable paths.

## Menu bar and window recovery

The native top menu provides **File → Open incident… (⌘O), Export CSV… (⌘E), Preferences… (⌘P)**; **View → Full view, Compact view, Keep on top, History (F7)**; **Tools → Hardware info (⌘⇧I)**; and **Help → MacMon Guide (F1), Keyboard shortcuts, About MacMon**. The shortcuts dialog groups actions and Mac key badges into Global, Main window, History and chart sections, with a scrolling list and a persistent Close footer. Preferences (⌘P) and Quit remain in the standard MacMon application menu. ⌘⇧M toggles compact view; Escape returns to full view. CLI and MCP hosts provide monitoring and opt-in incident recording, including interactive CLI `watch` with keyboard navigation; see [CLI and MCP development](CLI-MCP.md). CLI also supports executable grouping, watch pins and separate saved view preferences, raw-unit CSV output, bounded/threshold incident recording and opt-in resumable watch checkpoints/trends. Saved history and incidents can be exported atomically to CSV. Device selection and opt-in hardware sensors are available in CLI and MCP. CLI watch combines socket counts and traffic in Connections and enables traffic with fresh settings; saved opt-outs and `--traffic false` are honored. Other CLI traffic queries and MCP require explicit traffic collection. Saved Usage, resource trends, detailed history and incidents can be queried without modifying GUI archives. Both hosts also expose bounded native historical events and Mac-specific symptom diagnosis with coverage and next checks. MCP additionally exposes recorder status, multi-metric trend summaries, retained session history, saved-incident comparison and a bounded background incident watcher. Recording requires an explicit destination and never overwrites files. MCP rules can target a pinned process lifetime, exact app/executable, or verified caller-context launchd job host. App/job rules support CPU, resident MiB and opt-in network Mbps with missing-data and identity boundaries preserved.

In **Preferences → General**, enable the menu-bar icon to show/hide MacMon, switch Full/Compact views, open Hardware/Preferences or quit. Its menu and tooltip show the latest live CPU and memory readings. Optional minimize-to-menu and close-to-menu choices keep monitoring in the background only when a native menu is available. Quit saves and exits normally; the Dock and global shortcut can reveal the window.

Full and Compact views remember separate physical positions. On startup and display/scaling changes, MacMon moves off-screen windows into a current work area and keeps title-bar controls reachable. A display smaller than the minimum window can still leave some content outside its work area.

## Make it yours

Open **Preferences…** or press **⌘P** for General, Appearance, Monitored devices, History, Hardware sensors, Process traffic, Background collection, Automatic captures and Updates. One Save applies all sections and writes preferences; Cancel discards edits. Preferences reopens to the last section used during the session. Its sidebar shows the applied sensor, process-traffic, background-collection and automatic-capture status. Narrow dialogs stack field labels above controls and keep Save and Cancel visible while the page and sidebar scroll independently.

Choose System, Light or Dark and the WinMon finishes, with independently selectable palettes and color swatches. All themes share WinMon’s surface, text, selection and accent colors, including brushed finishes and header reflections. Chart traces and gauge colors use WinMon’s lightness-based contrast adjustment; temperature overlays receive the same readability adjustment. Theme changes choose the paired palette while Classic or the previous paired palette is selected; a custom palette stays selected. Colorblind and High-Contrast palettes give resource traces distinct line patterns.

Appearance has **Theme and charts**, **Gauges**, and **Custom palettes** tabs. Theme and charts previews the selected colors and offers **Preview CPU Focus**; Gauges previews six resources in a 3 × 2 grid. Palette dropdowns list built-in palettes alphabetically by their displayed names, followed by an alphabetical custom-palette group. Palette swatches use WinMon’s order: CPU, Memory, Disk, Disk 2, Network, GPU, Temperature.

Use **New palette…** to name a palette and edit all seven colors as #RRGGBB or with RGB sliders, with a live preview and adjusted chart/readout colors. Copy colors from built-in or custom palettes and undo the last copy. Each custom palette row offers **Edit…** and an actions menu to use it for charts, duplicate, export, or delete it. Editing also renames it. MacMon keeps original colors and adjusts rendering for readable chart/text contrast. Library edits and deletion take effect when Preferences is saved; Cancel keeps the previous library. **Import palettes…**, **Export all…**, and individual export exchange the WinMon version-1 chart-palette JSON format. Imports receive new IDs and unique names; the library holds up to 256 palettes and files are limited to 1 MiB.

Choose **Bowl**, **Needle**, **Segmented arc**, **Left bar**, **Bottom bar**, **Segmented bar** or **None** for resource gauges. Appearance previews the draft before saving.

![MacMon Appearance settings with theme, palette, gauge choices and preview](example/example_settings.png)

<details>
<summary>Compare palettes and Light appearance</summary>

| Neon | Arcade | Tropical |
| --- | --- | --- |
| [![Neon chart palette](example/example_neon.png)](example/example_neon.png) | [![Arcade chart palette](example/example_arcade.png)](example/example_arcade.png) | [![Tropical chart palette](example/example_tropical.png)](example/example_tropical.png) |

[Light dashboard](example/example_light.png) · [Light Compact view](example/example_compact_light.png)

</details>

General offers English, Español, Deutsch, Français, 日本語, 한국어, Polski, Português (Brasil), Русский, 简体中文 or the system language, **Open at login** and an optional global shortcut. The recommended shortcut is **⌃⌥M**; shortcuts are off by default and work while MacMon is running. Record a custom shortcut under General: Save applies it, Escape cancels recording, and Delete clears it. Login registration and notification options are available in the packaged app.

Network traffic uses decimal byte rates (KB/s, MB/s, GB/s); adapter link speeds remain Mbps/Gbps. Existing automatic-capture thresholds retain their meaning when displayed in MB/s.

History selects retention; Monitored devices selects a primary whole disk, an optional second disk and a network interface. Automatic network selection prefers an active Ethernet/Wi-Fi interface. Disconnected manual choices stay selected with unavailable readings. Disk images may appear; APFS volumes and partitions are excluded from disk choices. Aggregate readings include any selected second disk.

**Tools → Hardware** shows model/macOS build, processor and core counts, installed memory, reported memory-device details, graphics adapters, whole disks, mounted volumes and network adapters. The dialog uses flat section headers with summaries while collapsed; only System starts expanded. Refresh and Copy sit beneath the inventory, with Close in a separate footer. Expand sections, refresh asynchronously or copy the timestamped report. Missing specifications stay unavailable; APFS volumes may share container capacity.

**Help → Guide** explains the main workflows and offers **Show me** links to their views or settings. **Help → About MacMon** opens a separate dialog explaining metric scope, runtime details and local diagnostics. Logs stay on this Mac, rotate within 10 MiB and omit messages, process names, paths and endpoints. No logs are uploaded.

Process properties and copied details can include the current app bundle version/build and macOS application registration policy. This metadata is read on demand in the background and labeled separately from the selected observation, including in Capture mode. Registration requires matching native lifetime/path checks. Regular, accessory and background roles describe activation policy, not currently visible windows; processes absent from the registry are labeled not tracked. App Only continues to match bundle executables, including helpers.

Preferences live at `~/Library/Application Support/MacMon/settings.json`. Invalid files are preserved and defaults are used.

## Performance tests

Open **Tools → Performance tests…**, or **Compact view → More… → Performance tests…**. The window stays separate from the live dashboard. Choose CPU/GPU, Memory, Disk or Network in the sidebar; narrow windows use a page selector. F5 starts or stops a test. Only one test runs at a time, and its named Stop action remains available while you inspect another page. Closing a running test offers Cancel to keep running or Stop and close. Quitting MacMon stops its worker.

Navigation uses **CPU/GPU**, **Memory**, **Disk** and **Network**, with an icon and
separate run-state subtitle. Section headings, navigation tooltips, accessibility
names and the active-test footer retain **CPU/GPU Stress Test**, **Memory Speed Test**,
**Disk Speed Test** and **Network Speed Test**. CPU/GPU pairs configuration with a workload preview and a telemetry table;
advanced GPU options and temperature limits expand separately. CPU-only previews
show actual logical-processor activity. GPU previews show completed Metal output:
rendered geometry or false-color scalar output for Shader/Texture. The Shader
calculation can converge to a uniform field; its preview is not a synthetic animation.
Preview sampling contributes to elapsed test time, but preview commands are not
counted as benchmark batches or GPU execution time. Images are not kept in reports.
Memory shows a median table; Disk and Network show result bands and titled charts.
Expand **Details** for measurement method, environment and report information.

| Test | Configuration and results |
| --- | --- |
| CPU / GPU | CPU + GPU, CPU or GPU; 1–30 minutes; selected Metal device; Shader, Geometry, Texture or Automatic. Automatic cycles every ten measured seconds. Utilization and optional temperatures accompany versioned throughput; GPU thread and geometry-vertex rates are separate units. Warmup is excluded. Combined mode measures contention. |
| Memory | One worker, two 256 MiB buffers and ten passes. Medians report read/write/copy GB/s and random-access latency in ns. Copy counts both read and written bytes. This managed test does not represent the Mac's maximum physical-memory bandwidth. |
| Disk | A writable local folder, 256 MiB / 1 GiB / 2 GiB and 1 / 3 / 5 passes. Default: 1 GiB × 3, which writes and reads 3 GiB each. The app-owned default scratch folder is created only on Start. Results are median sequential MB/s, with completed passes and a pass selector. |
| Network | Automatic means M-Lab chooses a server; Cloudflare is a separate explicit provider. Each provider requires consent before discovery or transfers. Results use Mbps, with provider-specific latency and the actual server. The current route is used; the monitoring-interface preference does not bind test traffic. |

CPU/GPU tests stop at macOS Serious or Critical thermal state. Optional temperature limits appear when Hardware sensors in Preferences provides readable channels. An enabled limit requires a fresh reading; losing the required sensor or crossing its limit stops the test. Missing utilization or temperature readings remain unavailable. Sleep or a clock discontinuity interrupts tests rather than joining measurements across the gap. Power source and Low Power Mode appear as result context. Thermal state is not a temperature measurement.

The disk test requests disabled file caching and includes `fsync` in write time. It measures filesystem/device behavior, not raw-media speed or guaranteed persistence beyond hardware caches. The temporary file is unlinked while open, so ordinary exit and forced worker termination release it. If initial removal fails, the result identifies the remaining file and offers Reveal in Finder. Network, read-only and known cloud-storage folders are excluded. Free space is checked before each pass, including a reserve.

[M-Lab publishes measurement data including your public IP](https://www.measurementlab.net/privacy/); review its linked [acceptable-use policy](https://www.measurementlab.net/aup/). Cloudflare receives your IP and test requests; review its [privacy policy](https://www.cloudflare.com/privacypolicy/). Changing provider clears consent, and there is no automatic provider fallback. These tests can transfer substantial data. NDT7 transport RTT and Cloudflare HTTP request latency are different measurements. MacMon's Cloudflare method is not a reproduction of the Cloudflare website's overall scoring algorithm.

Charts separate units and identify series. Copy result uses the active test while running and the selected page afterward. Running copies and interrupted outcomes are labeled partial; unfinished disk passes do not enter medians, and completed network phases remain identified after interruption. Reports include immutable configuration and measurement context. Review visible paths and server identities before sharing a report. Per-page results last for the window session. Non-sensitive test choices and window size are saved; consent, selected disk paths and active execution are not restored.

Test activity appears in ordinary monitoring/history and can trigger configured automatic captures. No workload is started by opening this window, the CLI's diagnostic commands or MCP tools. Mac and Windows workloads are not interchangeable benchmark scores. Local native acceptance covers the Apple M2 Pro; physical Intel and macOS 15 execution remain acceptance limits.

## Updates

Release builds include Sparkle for verified automatic update checks and installation prompts. **Preferences → Updates** offers a manual check and an automatic-check preference. Development packages keep updates disabled; older copies need one manual installation of an update-enabled release.

In-app updates preserve bounded history and session Usage even when normal restart history is disabled. The handoff is consumed once on the same boot within ten minutes. See [publishing and automatic updates](RELEASING.md) for signing, notarization and recovery details.

## A few useful details

- Disk percentages estimate **I/O activity**, not storage space used. Accumulated read/write operation times can overlap across operations and drivers; this differs from Windows active time. Missing timing counters stay unavailable in gauges and charts. Focus I/O detail lanes retain throughput units, and the data volume's free space is separate in Hardware.
- Process memory is **resident memory**; grouped sums can count shared pages repeatedly. Process disk I/O excludes network traffic.
- **Usage GPU %** is each executable’s share of all observed process GPU time in the selected period, including exited processes. Click its header or choose GPU % in the sort menu to rank by this share. Search, App only and row limits do not change the denominator. Missing counters and older periods without GPU observations show **—**; measured zero shows **0.0%**. Coverage can be partial, so these shares describe observed process time rather than complete device attribution.
- GPU is device-wide IOAccelerator utilization for a selected stable adapter where exposed; Automatic follows the busiest readable adapter. Shared memory is labeled separately; dedicated VRAM capacity remains unavailable. The **GPU %** column follows CPU and can be selected in the sort menu or by clicking its header. It uses driver-reported per-process GPU time across all reporting devices, averaged over readable intervals in the five-second ranking window; grouped rows show the busiest member, as in WinMon. The row history follows the selected sort. Overlapping GPU work may exceed 100%, and process readings need not sum to the device gauge. Unsupported counters, new clients, resets, PID reuse and sampling gaps establish fresh baselines and show **—** until measured. A valid idle reading shows **0.0%**. GPU time is read from IOAccelerator clients (`IOUserClientCreator`, direct `accumulatedGPUTime` or `AppUsage`); these are optional driver-defined properties.
- CPU frequency is a requested-state estimate on supported Apple Silicon IOReport layouts. IOReport and IOAccelerator are optional, undocumented interfaces; unsupported readings stay unavailable.
- Baselines, failed readings and wake gaps remain unavailable rather than becoming zero. Very short-lived processes can exit between samples.

Built with C#, Avalonia and [MonCore from WinMon](https://github.com/galenblakeman/WinMon). Found a problem or have an idea? [Open an issue](https://github.com/galenblakeman/MacMon/issues).

## Terminal, agents and source builds

Use the [CLI guide](CLI.md) for terminal monitoring and saved-file exports, or the [MCP guide](MCP.md) for agent investigations. Source setup and verification belong in the [developer guide](DEVELOPMENT.md); signing and release packaging are covered in [publishing and updates](RELEASING.md).


## Startup

![Illustrative login items and launchd configuration](example/example_startup.png)

The **Startup** tab lists legacy session login items and launchd property lists from
`~/Library/LaunchAgents`, `/Library/LaunchAgents`, `/Library/LaunchDaemons` and the
corresponding `/System/Library` directories. Apple entries are hidden initially;
choose **Show Apple items** to include them. Shared search and Top/All controls
apply, with a separate type filter and clickable Name, Type, Scope and Configuration
headers. Each row shows its source location and launch trigger. **Properties** and
**Copy details** include the executable target; **Reveal in Finder** selects the
source file or login application.

This is a live configuration inventory, including while the resource charts are
paused or inspecting history. It refreshes when first opened, when reopened after
30 seconds, or with **Refresh**. The timestamp and unreadable/limited-source count
identify each read; hover the status for affected sources. Configured means a
property list exists, and Disabled in plist reflects its `Disabled` key. Neither
state establishes effective launchd overrides, macOS approval, or whether a job is
loaded or running. Use **Jobs** for observed loaded jobs and runtime actions.

Modern third-party SMAppService registrations and background-item approvals are
not completely enumerable through a public API. **Login Items settings** opens
macOS's authoritative controls for those items and persistent enable/disable
changes. Startup does not change registrations, job files or approvals, and does
not request administrator access or Automation permission. Missing or unresolved
login-item locations remain unavailable rather than guessed. Startup inventory is
not part of retained history, incident captures or CSV exports.

## Background collection

Enable **Preferences → Background collection → Collect resource history when MacMon is closed**, then **Save**. The packaged app registers a per-user launch agent; macOS may require approval in System Settings → General → Login Items. The collector runs after Quit and at subsequent logins. It pauses during sleep and stops at logout. Open at login and the desktop history preferences remain separate.

The agent records CPU, memory, the automatically selected system disk, network interface and supported GPU utilization every two seconds. It retains one hour of recent resource readings and seven days of minute trends. It does not record process details, connections, traffic attribution, sensors or automatic incidents. Availability is reported per metric.

Preferences shows the actual collector status, last successful reading, recent checkpoint and available resources. A stale reading or checkpoint failure is reported separately. **Clear background history…** stops the collector, clears only its archives and restarts it if previously enabled. **Remove background collection…** unregisters it and offers to keep or clear its history. Disable retains history. Remove the collector here before deleting MacMon.app.

In **History → Longer trends**, choose **Background history** or **MacMon session history**. Background history is account-owned machine resource data, including time while the desktop app was closed. Its scope and latest minute commit are shown. Reopening also fills missing recent chart intervals from committed background observations, preferring richer desktop observations on overlap. A selected background moment says that process details were not collected. Real sleep, logout, missing readings and unsafe clock joins remain gaps. Background history remains selectable after disabling collection.

Background files live privately in `~/Library/Application Support/MacMon/Background/`. Ordinary reads do not enable collection or repair files. A crash may lose the tail since the last completed checkpoint (normally eight seconds for recent history and one minute for trends). Signed update and older macOS/Intel acceptance status is recorded in [the implementation note](BACKGROUND-COLLECTION-DESIGN.md).

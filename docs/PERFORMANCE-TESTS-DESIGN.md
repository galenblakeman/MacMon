# Performance tests for MacMon

Design and implementation record · December 13, 2026 · See [implementation and acceptance status](performance-tests-goal.md).

## Recommendation

Add **Tools → Performance tests…** as a reusable, modeless Avalonia window with four pages: **CPU / GPU**, **Memory**, **Disk**, and **Network**. Keep the dashboard usable during a run. Preserve WinMon's single active test and persistent Stop control. Build macOS workload engines rather than translating Windows interop.

The December 14 parity pass updates the default to 1120 × 704 logical pixels,
matching WinMon, while retaining the 680 × 520 minimum. MacMon theme resources,
resource palette, ButtonIcon controls, localization and chart patterns remain.
The 210px sidebar uses exact navigation vectors, short navigation labels
(CPU/GPU, Memory, Disk, Network) and separate state subtitles. Full test titles
remain in section headings, tooltips, accessibility names and the active-test footer. Below 780px it becomes a page selector; the footer actions move
below status. A fixed 28px page heading sits above scrolling content. CPU/GPU has
configuration/preview columns and a telemetry table, Memory a median table, and
Disk/Network result bands followed by framed charts. See the active
[completed three-pass parity goal](performance-layout-parity-goal.md) for implementation and
acceptance evidence.

## WinMon review

Reviewed local source at `/Users/blakeman/WinMon`, particularly `src/WinMon/PerformanceTests`, `Stress`, `MemorySpeedTest`, `DiskSpeed`, and `SpeedTest`. This is a source review, not a live Windows visual acceptance review.

| Existing behavior | MacMon decision |
| --- | --- |
| 1120 × 704 window, 210-pixel sidebar, four lazily created pages | Keep the structure; support smaller Mac displays and text scaling |
| One running page; navigation remains available; footer follows the active run | Preserve; explicitly label the footer with the active test |
| Offscreen test gets Running / Finished status | Preserve; add Stopped / Failed distinction |
| F5 starts/stops; close asks to stop and close | Support F5 plus a visible primary button; ⌘W uses the same close flow |
| CPU + GPU, CPU, GPU; 1–30 minutes; GPU adapter and advanced workload | Preserve duration and modes; replace Direct3D engine with Metal |
| Temperature limits cancel on threshold or missing/stale required sensors | Preserve when a user enables a limit; add native thermal-state policy |
| Memory: 256 MiB source + destination, warmup, ten passes, read/write/copy and pointer-chase latency | Retain a versioned algorithm; remove Windows available-memory dependency |
| Disk: 256 MiB / 1 GiB / 2 GiB, 1 / 3 / 5 passes, default 1 GiB × 3; median and per-pass chart | Preserve; select writable folder/volume rather than a Windows drive root |
| Windows unbuffered, write-through, delete-on-close file I/O | Replace and document macOS cache/flush policy; do not claim identical semantics |
| M-Lab NDT7 or Cloudflare, provider-specific consent and latency labels | Reuse portable protocol logic after extraction; retain explicit consent |

WinMon's shell is the strongest part to carry across. Its GPU work units, disk flags and temperature dependencies should not become Mac requirements. CPU/GPU stress throughput and device utilization are different measurements, and the UI must distinguish them.

## Shared interaction

Each page has a heading, one-sentence purpose, configuration, results and chart. Before a run, show dashes and a useful empty chart message. Configuration is locked only for the active page. Inactive pages can be inspected and prepared, but cannot start until the active run terminates. Navigation never cancels work.

Footer: **active test + phase + progress/elapsed** on the left; **Copy result** and **Start test / Stop test** on the right. When another page is visible, show “CPU / GPU running · 00:24 of 01:00” and “Stop CPU / GPU.” Copy belongs to the active run while running and the selected page otherwise; enable it only when there is reportable evidence and mark partial results explicitly. Do not silently replace a completed report when settings change: retain its immutable configuration alongside its timestamp.

State machine: `Ready → Preparing → Running → Stopping → Completed | Stopped | Failed`. Include structured termination reasons (temperature limit, sensor lost, thermal state, memory pressure, sleep, device removed, parent lost). The coordinator owns execution and cleanup; views only request actions and render snapshots. Tag updates with a run ID and ignore late updates from older runs.

Closing a running window offers **Keep running** and **Stop and close**. Stop and close waits for worker retirement and scratch cleanup, with a visible Stopping state. Application Quit must stop/reap the worker before exiting. A cleanup failure is reported with a Reveal action; it must not be called successful cleanup. No test starts from reopening, changing a page, or restoring preferences.

## CPU / GPU page

Purpose: “Apply a sustained workload and observe performance over time.”

- Mode: CPU + GPU (default), CPU, GPU. Duration: 1, 3, 5, 10, 15 or 30 minutes; default 1 minute. CPU uses all logical processors initially. Do not promise performance-core affinity.
- GPU selector lists Metal devices with stable device identity; show the chosen device even on a single-GPU Mac. If Metal is unavailable, disable GPU-containing modes with an explanation and keep CPU available.
- Advanced GPU workload: Automatic, Shader, Geometry, Texture. Automatic runs a repeatable phase sequence with explicit phase boundaries. Ship these only with validated workloads; the initial milestone may expose Shader alone rather than simulate missing modes.
- Results: CPU utilization, selected-device GPU utilization where readable, completed workload throughput, elapsed time, and thermal state. Optional CPU/GPU temperatures and peaks use the existing sensor capability layer; missing readings remain dashes.
- Dominant chart: CPU and GPU percent over elapsed seconds. Temperatures use a separate optional lane with °C/°F, not a shared percent axis. Phase markers identify ramp, measurement and cooldown/stop. A small worker-produced preview is optional and never used for timing.
- Exclude compilation, allocation and warmup from throughput timing. Default ramp follows WinMon's `min(5 seconds, duration / 3)` rule; record the actual interval. Show combined mode as combined contention, not as independent maximum CPU and GPU results.
- Optional temperature limits appear only for measurable sensors. If a limit is enabled, refuse start without a fresh reading and stop if the required reading becomes unavailable or four seconds old. With limits off, unavailable utilization/temperature telemetry does not prevent work.
- Proposed default policy: stop stress at macOS Serious or Critical thermal state and require an explicit restart after recovery. This is an application policy, not a temperature conversion or a guarantee against overheating. Apple recommends reducing CPU/GPU usage at these states: [thermal-state guidance](https://developer.apple.com/documentation/foundation/processinfo/thermalstate-swift.enum/serious).

Use a native Metal engine behind a C ABI. Enumerate devices and submit bounded work batches with a small in-flight limit so Stop prevents further submission promptly. A command already on the GPU must finish or fail; do not promise immediate GPU cancellation. Separate completed work / measured wall time from GPU execution time. Metal command-buffer start/end times are valid after completion: [Apple timing reference](https://developer.apple.com/documentation/metal/mtlcommandbuffer/gpustarttime). Windows GPU pixels and Mac Metal operations are not directly comparable; version every algorithm and phase.

## Memory page

Purpose: “Measure single-worker memory bandwidth and access latency.”

Keep configuration minimal: display **256 MiB buffers · 512 MiB allocation · 10 passes** and a Start action. Report median Read, Write and Copy in decimal GB/s and Latency in ns. Chart bandwidth by completed pass, with latency in a separate row/table. Use completed passes only; stopped runs say how many finished.

Extract WinMon's managed benchmark into a UI-independent engine, replacing its Windows memory preflight with macOS available-memory/pressure capability. Preserve warmup, checksum consumption and shuffled pointer-chain measurement. Copy bandwidth counts both source reads and destination writes; include that definition in the report. Label this a managed, single-worker benchmark rather than total installed DRAM bandwidth. Record runtime, architecture, vector width, buffer size, pass count and algorithm version.

Proposed preflight requires at least four times the 512 MiB allocation in available headroom (matching WinMon's intent) and non-warning memory pressure. If the platform cannot establish safe headroom, show an unavailable explanation rather than guessing from total RAM minus resident process sums. Recheck pressure between passes and stop on pressure; this is especially relevant when CPU and GPU share physical memory. Keep buffers in the worker, not the UI process.

## Disk page

Purpose: “Measure sequential file read and write speed on a selected volume.”

Choose a **test folder**, display its mounted volume, filesystem and available space, and allow local internal/external writable volumes. Default to an app-owned directory on the user's data volume. Use the folder picker for another destination; do not select a raw device or reuse the monitoring whole-disk selection. Exclude network, read-only and cloud-provider destinations for the initial release, and explain unsupported targets.

Preserve sizes 256 MiB / 1 GiB / 2 GiB and passes 1 / 3 / 5, defaulting to 1 GiB and 3. Show planned writes and reads (3 GiB each for the default). Require file size plus a proposed 1 GiB reserve immediately before creation and recheck each pass; concurrent disk users can still exhaust space.

Create a private, exclusive scratch file in a unique app-owned directory. Use real populated writes, bounded 1 MiB I/O requests, one request in flight and cancellation checks between requests. Request `F_NOCACHE`; make failure visible instead of silently using a different benchmark method. Define final write flush explicitly (proposed `fsync`, timed within the write phase), then reopen for the read phase with caching disabled. Cache avoidance does not prove physical-media speed or persistent hardware-cache durability. Validate on APFS and external filesystems before promising comparable results. See Apple's [filesystem guidance](https://developer.apple.com/library/archive/documentation/Performance/Conceptual/FileSystem/Articles/FileSystemCalls.html) for cache controls.

Report median sequential Read/Write in decimal MB/s with a per-pass table and elapsed-time traces. Copy includes cache/flush method and all completed passes. On stop, discard the unfinished pass from medians but retain its trace as partial. Unlink the open scratch file where supported; retain a directory handle for cleanup and never recursively delete user-selected folders. Do not treat Windows DeleteOnClose as portable. Forced termination must leave either no file or an identifiable app-owned artifact whose cleanup is narrowly validated.

## Network page

Purpose: “Measure Internet throughput through the Mac's current route.”

Provider: Automatic (M-Lab) or Cloudflare, matching WinMon. Clarify that Automatic means M-Lab server selection, not automatic switching between companies. Show actual server, observed route/interface where determinable, transferred bytes and the provider's privacy/terms links. The monitoring interface preference does not bind a speed-test socket. Explain this near configuration rather than promising an interface selector.

Require unchecked, provider-specific consent before contacting the test service, including server discovery; changing provider clears consent. No silent provider fallback. Review current provider protocol, usage terms and disclosures at implementation time rather than freezing today's policy in code. Keep provider policies separately localized from protocol IDs.

Results: Download and Upload in Mbps, optional secondary MB/s, and provider-specific Latency in ms. Keep NDT7 transport RTT distinct from Cloudflare HTTP request latency; missing latency remains unavailable. Chart Mbps over elapsed seconds with download/upload phase labels. A stop retains completed phases and labels the rest incomplete. Do not display partial throughput as a completed Internet-speed result. Record provider, endpoint, protocol version, bytes, interval and failures. Do not add a composite speed score.

## Architecture and integration

Proposed structure (new files/projects, not existing APIs):

```text
src/MacMon/PerformanceTests/
  PerformanceTestsWindow.axaml[.cs]  # shell, navigation, persistent footer
  PerformanceTestsViewModel.cs      # presentation state, no workload loops
  CpuGpuTestView.axaml[.cs]
  MemoryTestView.axaml[.cs]
  DiskTestView.axaml[.cs]
  NetworkTestView.axaml[.cs]
  PerformanceChart.cs               # bounded traces, theme/palette support
src/MacMon.Performance/
  PerformanceRunCoordinator.cs      # one run, lifecycle, immutable results
  PerformanceModels.cs              # config, capabilities, update, report
  MemoryBenchmark.cs                # extracted managed algorithm
  Network/                         # extracted portable NDT7/Cloudflare clients
src/MacMon.Performance.Worker/       # self-contained managed executable
src/MacMon.Native/Performance/      # Metal, thermal/power, POSIX disk bridge
```

Keep active workloads out of read-only MonCore collectors. Reuse MacMon.Runtime/MonCore.MacOS capabilities through injected adapters, without giving workload code access to UI objects. The existing native library build can be extended to include the new Swift sources, but native workload calls execute in the worker. Package, sign and notarize the helper and native dependencies for both architectures.

One coordinator per application plus a per-user interprocess lock prevents overlapping workers across duplicate app instances. Worker protocol: versioned config/ready/start/update/result/stop messages over redirected pipes, maximum packet sizes and run IDs. Worker waits for explicit start after successful setup. UI owns a lease; EOF/expired heartbeat or worker wall-clock deadline ends work even after UI death. Worker must read control/lease updates independently of workload threads. Parent cancellation requests cooperative stop, then terminates and reaps a stuck worker after a bounded grace period. Test this explicitly; Unix process groups alone do not provide Windows job-object parent-death behavior.

Suggested progress publication: 4 Hz for workload updates, 1 Hz for device telemetry, preview no faster than 8 Hz. Bound chart buffers for the 30-minute maximum; coalesce UI updates and decimate drawing without losing report aggregates. Keep workload measurement clocks monotonic and record wall time only as metadata.

Hold an idle-system-sleep activity only during execution, releasing it in all exit paths. Do not force display wake or claim to prevent lid-close/manual sleep. Interrupt a run on sleep and require restart after wake. Apple's [activity options](https://developer.apple.com/documentation/foundation/processinfo/activityoptions) support an idle-system-sleep assertion. Capture power source and Low Power Mode as result context; show a battery notice without a blocking confirmation.

Add menu wiring in `TopMenu.cs` and `MainWindow.TopMenu.cs`, reuse one window instance, expose it from Compact More…, and add localized text in all supported `Localization/*.json` files. Theme and temperature-unit changes update charts without restarting a run. Persist non-sensitive settings, not consent or active execution. First release keeps per-page results for the window session and supports Copy result; saved history/JSON export can follow.

Reports include test type, UTC timestamp plus local display time, app/engine version, Mac model, OS, architecture/runtime, hardware identity, immutable configuration, power/thermal context, measured interval, aggregates, completed passes, availability and termination reason. Avoid paths/endpoints in ordinary diagnostic logs. Include the selected disk location or network endpoint in copied reports only as clearly visible report content.

The dashboard keeps observing actual load. Mark the test interval as user-generated when integrated with history; preserve automatic captures and identify that a performance test was running. Until interval attribution exists, show a visible notice in the test window that the run appears in monitoring/history and can trigger configured captures. CLI/MCP test execution is outside the first release and must never be added to existing read-only diagnostic actions implicitly.

## Delivery and acceptance

1. Build shell, coordinator, fake-engine previews and worker lifecycle. Validate page switching while running, inactive-page footer ownership, duplicate starts, close/quit, parent crash, sleep, cleanup, localization, keyboard use and large text.
2. Extract Memory and Network engines. Validate cancellation at every phase, unavailable values, correct medians/units, consent before discovery, provider changes and no fallback. Use mocked network protocols for routine tests and an explicitly initiated live acceptance run.
3. Build POSIX Disk engine. Validate APFS internal and removable media, free-space races, permission errors, short I/O, device removal, cache-control failure, Stop and forced worker death. Inspect actual I/O rather than assuming a .NET stream option bypasses cache.
4. Build CPU and Metal shader workloads, then Geometry/Texture phase parity. Validate Apple Silicon and a physical Intel Mac, optional utilization/temperature counters, GPU removal/failure, sensor loss with enabled limits, thermal stops and consistent warmup exclusion. Do not advertise unvalidated phases.
5. Run full dashboard responsiveness and collector-overhead checks before/after. Check Light, Dark, WinMon finishes, colorblind patterns, VoiceOver status announcements, 680 × 520 layout and signed helper launch in the packaged app. Measure Stop latency and prove workers disappear; no heavy acceptance test should run automatically on an unsuspecting user's machine.

Completion means all four pages operate through the same lifecycle, incomplete data cannot masquerade as a completed result, workload processes cannot survive lost ownership indefinitely, disk artifacts have verified cleanup, and limitations appear where the user makes the relevant choice. No cross-platform benchmark equivalence is claimed until algorithms and measurement methods are characterized together.

## Implemented structure and departures

The four-page window, coordinator, models and managed engines live under `src/MacMon/PerformanceTests/`. The existing executable runs isolated workloads through `--performance-test-worker`; no second worker project is needed. Shared page-building controls replace the proposed separate view/view-model classes. Native bridges are `src/MacMon.Native/Performance.swift` and `PerformanceGPU.swift`; `MonCore.MacOS/MacWorkloadTelemetry.cs` supplies read-only CPU/selected-GPU measurements.

Disk uses one exclusive, uniquely named file directly in the selected folder, immediately unlinks it, then rewinds the open descriptor for reading. This replaces the proposed named-file reopen/temporary directory and makes forced-exit cleanup independent of the parent. F_NOCACHE and timed fsync remain explicit method constraints. Cleanup failure preserves the path and offers Reveal in Finder.

Window Close offers Cancel (keep running) or Stop and close. Application Quit first retires the worker, then completes shutdown. The packaged development bundle is ad-hoc signed; Developer ID signing/notarization is release work. Local acceptance, native UI evidence, final verification results and unperformed hardware/manual checks are recorded in [the implementation audit](performance-tests-goal.md#final-acceptance). The delivery checklist above records the original intended acceptance breadth; it must not be read as a claim that every hardware scenario was executed.

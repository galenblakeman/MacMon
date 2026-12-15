# MacMon development

## Performance tests

`src/MacMon/PerformanceTests` implements the four-page modeless window, coordinator,
bounded worker protocol, reports and managed engines. The existing executable runs
`--performance-test-worker` before Avalonia initialization, so single-file packages
need no additional managed host. A per-user descriptor/flock excludes concurrent
workers; redirected-pipe leases, EOF, independent deadlines and stop/kill/reap
supervision bound ownership. Console-pipe cancellation is supervised with an
independent timeout because native reads need not honor a cancellation token.

When `MACMON_ENABLE_UPDATES=1`, the native build stages Sparkle beside the build
output in `Frameworks/` and includes both development and app-bundle loader paths.
This is required even for performance workers, since they share the native bridge
with update integration. Packaging stages its framework in `Contents/Frameworks`.
The native-build tooling regression loads the bridge in fresh subprocesses using
both layouts, with no `DYLD_*` search-path overrides.

`PerformanceGPU.swift` builds Metal compute Shader/Texture and offscreen Geometry
pipelines before measurement. Automatic cycles phases every ten measured seconds.
Shader dispatches 262,144 threads, Texture 65,536 threads with 64 samples each, and
Geometry submits 1,572,864 vertices to a 1024 × 1024 target. Phase counters exclude
batches crossing warmup, phase or deadline boundaries; unlike utilization, these
work units are versioned algorithm throughput. `MacWorkloadTelemetry` reads only
host CPU ticks and exact registry-ID GPU counters. Optional sensor helpers are
awaited during teardown, and required-sensor freshness is four seconds.

The disk engine uses exclusive scratch creation, immediate unlink, `F_NOCACHE`,
1 MiB sequential I/O at queue depth one, and timed `fsync`. Cleanup failure retains
an explicit path/result with Reveal in Finder. Memory uses two 256 MiB buffers,
warmup, ten passes and pointer chasing; copy counts both read and written bytes.
Network clients are extracted portable WinMon implementations with explicit
provider consent, completed-phase markers and no provider fallback. UI catalogs
translate product messages; copied technical contexts retain canonical method
identifiers and units. Saved `PerformanceTestSettings` excludes consent and paths.

The WinMon parity layout uses a 210px icon/sidebar, short navigation labels, separate state
subtitles, a fixed heading/footer and per-test section builders in
`PerformanceTestsWindow.Pages.cs`. `PerformanceNavigationItem` separates localized
`Label` from full `Title`; both navigation controls retain the title in item tooltips
and accessibility names, while headings and the active-test footer use full titles.
`PerformanceTestsWindow.Preview.cs` owns only
the latest preview and disposes its bitmap with the window. Preview packets are
96 × 64 RGBA sampled at most four times per second; logical CPU counters update at
one Hz. Both the coordinator and window strip preview data from retained report
updates. A buffered bounded line reader retains packet remainders, and private-pipe
JSON serialization avoids base64 escape expansion. Geometry samples the completed
render target; scalar false-color images sample completed compute-buffer values.
Preview capture never increments workload counters. Explicit native acceptance can
add `--previews` to `--workloads --gpu REGISTRY_ID` to check actual pixels/counters.

Focused tests include configuration/phase arithmetic, stale sensor stops, dialog
navigation/close/copy ownership, provider cancellation, translated minimum-size
layouts and settings normalization. Native acceptance is deliberately explicit:

```sh
python3 tools/check-performance-tests.py /absolute/path/to/MacMon
python3 tools/check-performance-tests.py /absolute/path/to/MacMon --workloads --gpu REGISTRY_ID --extended-gpu --sensors
```

The second command generates load and disk I/O; neither command runs an Internet
test. Evidence is written to `artifacts/performance-tests` by default. Use
`MACMON_PERFORMANCE_RENDER_OUTPUT` with the performance test fixture to save
translated Light/Dark renders. See [the design](PERFORMANCE-TESTS-DESIGN.md) and
[implementation evidence](performance-tests-goal.md) for current acceptance limits.

Final navigation-label verification: 51 focused Performance Tests cases pass,
including both explicit render checks (zero failures or skips). The label/title regression covers all ten languages at 1120px
and 680px, including item accessibility names, tooltips, icons and page headings.
The localization audit reports zero errors. Inspected saved Dark running-state and
Light narrow-window renders under `artifacts/performance-navigation/final-renders`.
Native review on December 15 confirmed all four short sidebar labels, full section
headings and full navigation-row accessibility names, with icons and selection
highlighting intact. A subsequent tooltip investigation identified a capture limit:
normal tooltips open as separate native `PopupRoot` windows, which the inspection
tool omitted from its main-window screenshot and accessibility snapshot. An isolated
host of the unchanged dialog recorded all four tooltips open and visible with
nonzero bounds. A diagnostic-only overlay comparison made the same full-title
tooltip visible in both captures. No production tooltip change was needed.
`NavigationTooltipsOpenOnHoverAndCloseOnExit` adds two passing cases covering normal
hover delays, pointer exit, the sidebar, narrow selector and dropdown items.
Details and native event traces are under `artifacts/performance-navigation/`;
VoiceOver speech remains unverified.
No workload or broader release checks were run for this label-only change.

The CLI and MCP hosts consume the shared WinMon libraries and now include
interactive watch, saved Usage/resource-trend/incident queries, fixed device selection,
opt-in hardware sensors and source-owned per-app traffic. CLI also includes six-kind
CSV exports, targeted/continuous incident recording, crash recurrence, localized
terminal help and signed portable CLI updates. Recording preserves native lifetime,
bootstrap-context and measurement semantics; historical queries remain read-only.

MCP includes explicit incident recording, session-scoped background watches,
saved-incident comparison,
recorder status, retained session history and multi-metric trend summaries.
Archive queries never start sampling or acquire GUI writer ownership; capture
uses the existing bounded runtime recorder and private atomic file publication.
Tool registration uses one explicit instance to preserve watch state across calls.
Scoped recording shares `MacCaptureTarget` between CLI/runtime and MCP: process CPU
pins a lifetime; app CPU/resident-memory/network sums use exact executable or bundle
matching; launchd rules use fresh unique verified direct hosts and a pinned bootstrap
context. Watch preparation freezes process/app/context selection across captures.
Native trigger metadata preserves scoped targets while the timeline resource header
remains compatible with the incident codec. Network rules require explicit traffic
opt-in and join current traffic by lifetime plus executable path. Public responses
omit targets and include native units.
See [CLI and MCP development](CLI-MCP.md) for the readiness review, package bootstrap,
commands, runtime boundaries and verification. Earlier dated notes below that defer
CLI/MCP describe their original milestone.

CLI rendering now shares WinMon's neutral/titanium headings, bracketed key caps
and persistent gold pin markers while retaining six native Mac views. Hardware
formats public inventory fields and uses a wide value column. CLI localization
uses product catalogs plus ten audited 208-key terminal catalogs; command help
localizes display descriptions while parser identifiers and protocol data remain
invariant. Saved investigation contributors use native units, recorded frequency,
full process lifetime and exact executable boundaries, with redacted saved event
mapping and no synthetic GPU attribution. The `history trends --cli` and
`export --cli` shortcuts resolve explicit CLI-owned recording files without sampling.

Keyboard shortcuts uses a dedicated 640 × 680 window (minimum 420 × 320),
matching WinMon’s grouped section headers, ruled action/key rows, key badges
and fixed Preferences hint/Close footer. It retains Mac gestures and displays
the configured global shortcut without registering it. The scrolling content
and Close focus/Escape dismissal remain available at minimum size.

The native application menu restores its localized Preferences title when it
opens. AppKit automatically renames Preferences to Settings after launch while
Avalonia's managed Header remains unchanged, so updating that Header alone does
not repair the displayed title. The native bridge targets only the application
menu's Command-P item and preserves its action and shortcut. Eight focused
desktop tests and arm64 package smokes pass; native review confirmed Preferences
in the running menu and Command-P opened the Preferences window.

Hardware info follows WinMon’s 620 × 720 dialog layout: 24/12/24/16 margins,
flat ruled section headers, right-aligned collapsed summaries, full-width
selectable details and bold device headings. Only System starts expanded.
Refresh/Copy remain below the scrolling inventory and Close occupies a separate
divided footer. The version remains in copied reports rather than the header.
The local Expander template reuses the shared chevron geometry and theme brushes.

Theme rendering now uses WinMon 5.8.3’s complete finish catalog and exact
base Light/Dark resources. `WinMonThemeFinishes` adapts grain and reflections;
`Appearance` ports the HSL contrast search separately for traces, readouts and
temperature overlays. Gauge fills use readout colors in full, compact and
Preferences views. Opaque macOS surfaces retain native window controls; DWM
backdrops are Windows-specific. `WinMonThemeParityTests` checks the independent
WinMon color fixture across every built-in theme/palette and a custom palette.

Build 92 (4.0.0) standardizes MacMon menu/dialog wording on Preferences and
assigns Command-P to its File, application and menu-bar entries plus the main
window shortcut. Help text, palette messages, capture/traffic links and
accessibility labels follow the same naming. macOS System Settings references
retain the operating system name. All 38 focused desktop/menu/dialog checks
and the 1,018-key localization audit pass. The arm64 package passed its smokes;
native Command-P opened Preferences with the updated shortcut help text.

Build 91 sets the app version to 4.0.0. Assembly, displayed product version
and bundle short version derive from the project version; the monotonic bundle
build advances to 91.

Build 90 (0.40.16) colors active filled row pins with the theme accent, matching
WinMon. Unset outline pins use the muted text color. The shared pin template
covers Processes, Jobs and Connections and updates on pin and theme changes.
All 11 focused checks pass, including selected/unselected rows and repeated
theme changes. The arm64 package passed its smokes; native review confirmed
the accent-filled job pin alongside muted outlines.

Build 89 (0.40.15) shares Top and search across all four activity tabs. Edits,
clear-search actions and navigation queries synchronize every view. Legacy
profiles restore the Processes Top count, matching WinMon; subsequent saves
keep all four legacy count fields aligned. Search remains session-only. Job
search also accepts the exact path queries used by cross-tab navigation.
Verification passed: 751 Mac tests (one skipped), 15 release-tool tests and
the localization audit. Native review carried Top 15 and one query through
all four tabs, then restored All and empty search. The arm64 package passed
its smokes and build 89 was left running.

Build 88 (0.40.14) reduces the expanded activity pane minimum height from
384 to 200 pixels, matching WinMon. The collapsed tabs header remains visible
and reopening restores the existing split ratio. All 18 focused panel/header
checks pass, and the arm64 package passed its smokes. Native dragging confirmed
the pane stops at 200 pixels; the prior split was restored for testing.

Build 87 (0.40.13) adds WinMon-style tab actions: process/job Copy history,
Connections Copy traffic history, Processes → Connections/Usage links in both
the row menu and More, and Jobs View process for an exactly verified host.
Process/job menus prefill a targeted CPU rule in Automatic captures; all
changes remain drafts until Save and global capture enablement is preserved.
MacMon currently supports one target per scoped metric, so the existing targeted
CPU rule is shown for review rather than silently adding a second rule. Job
control icons and menu separators match their actions. Usage navigation is
disabled when its exact live/retained target is unavailable; process pin menus
share the action bar’s eligibility. History copy uses bounded observations,
preserves missing readings and never substitutes future traffic or another
observation session. Windows-specific process controls remain outside this pass.
Verification passed: 750 Mac tests (one skipped), 15 release-tool tests, and the
998-key localization audit. An additional real-secondary-click regression passes.
The arm64 package passed signing and collector smokes. Native review confirmed
the Jobs action bar and exact View process navigation; build 87 is running.

Build 86 (0.40.12) gives dropdown option rows symmetric padding and a 28-pixel
minimum height. Popup text previously measured 1.5 pixels above center; the
shared style centers it without changing the selected-value alignment.
Regression coverage measures selected text and popup rows across tabs and
Preferences, including translated labels.

Build 85 (0.40.11) matches WinMon’s activity-panel chevron direction: down
when expanded and up when collapsed. The chart chevron keeps its existing
direction. The chart header trailing padding is reduced from 20 to 8 pixels
to align its chevron with the tabs header. Rendered-arrow regression coverage
checks both buttons repeatedly and verifies their right edges align. The chart
footer background extends to both window edges, with additional inner padding
to preserve control positions. Rendered edge checks include the footer. All
24 focused button/panel/header/footer regressions pass, and the arm64 package
passed signing and collector smokes. Native review confirmed both activity
arrow states, aligned chevrons and full-width footer; both panels were left
expanded.

Build 84 (0.40.10) moves Usage Period after App only, Copy and Reset, matching
WinMon. Choices read Session, Day and 7 days; the date picker remains beside
the period for archived days. Coverage appears below the filters. Controls wrap
at smaller widths, and Session retains the selected Capture-range behavior.
Verification passed: 744 Mac tests (one skipped), 15 release-tool tests and
the 985-key localization audit. Native review confirmed period placement,
Session/Day/7 days order and the adjacent date picker. The arm64 package passed
its smokes and was left running on Usage.

Build 83 (0.40.9) shortens the Usage toolbar Copy usage label to Copy, using
the existing localized caption and clipboard action.

Build 82 (0.40.8) moves Connections traffic period after App only and Pinned
only. Its choices match WinMon: Last 1 min, Last 5 min, Last 30 min, Since start.
Traffic layout version 2 migrates saved minute/30-minute/session selections by
duration; the removed 10-minute option falls back to the 5-minute default.
Verification passed: 743 Mac tests (one skipped), 15 release-tool tests and
the 983-key localization audit. The arm64 package passed its smokes; native
review confirmed filter placement and all four period choices in order.

Build 81 (0.40.7) aligns Preferences with WinMon 5.8.3: General, Appearance,
Monitored devices, History, Process traffic, Automatic captures and Updates.
Appearance has Theme and charts, Gauges and Custom palettes tabs. Gauge peak
window moves to Gauges; reset charts moves to Theme and charts. Disk/network
selectors and probes move to Monitored devices; traffic and updates have their
own pages. The full-height sidebar and fixed footer match WinMon, with native
Mac login/menu-bar controls retained. Hardware sensors has no configurable Mac
counterpart. CLI, MCP and performance tools remain deferred until after release.
Entry points and validation errors select their corresponding new page.
Verification: 738 Mac tests pass (one skipped), all 15 release-tool tests pass,
and the 978-key localization audit has no errors. The arm64 package passed
signing/collector smokes. Native review verified navigation, all three
Appearance tabs with their shared preview, History and Updates; Preferences
was left open on Theme and charts for testing.

Build 80 (0.40.6) defaults the chart history range to 30 minutes, matching the
default retention. Fresh profiles, new chart configurations and Reset charts
use 30 minutes; explicitly saved ranges continue to restore. All 736 Mac tests
(one skipped), 15 release-tool tests and localization audit pass. The arm64
package passed its smokes, and 30m remained selected after a native restart.

Build 79 (0.40.5) integrates the Top label into each activity row-limit choice.
The selector follows WinMon's order: Top 5, Top 10, Top 15, Top 20, Top 50, All.
The separate Top caption is removed; `RowLimitChoice` shares localized labels
across Processes, Jobs, Connections and Usage. Stored selections remain numeric
counts, with each view retaining its own choice and the existing unsupported-count
fallback to All. The old 100 option is replaced by WinMon's 15 option.
Verification passed: 736 Mac tests (one skipped), 15 release-tool tests, and
967 localization keys. The arm64 package passed signing and collector smokes;
native review confirmed the integrated label and all six choices in order.

Build 78 (0.40.4) uses WinMon 5.8.3's exact History vector geometry for the
chart-header History button, replacing the capture-frame icon.

Build 77 (0.40.3) reduces the chart configuration button to 32×32 pixels and its
gear to 20 pixels, keeping it vertically centered beside the chart selector.

Build 76 (0.40.2), December 5, binds the chart/activity collapse arrows directly
to their current icon data. They now point down when collapsed and up when
expanded, including repeated toggles; the reopen controls remain visible.
A regression checks the actual rendered path rather than only its backing state.
All 22 focused button/panel/layout checks and arm64 package smokes pass. Native
review confirmed both down arrows while collapsed and both up arrows after
reopening; the app was left with both sections expanded.

Build 75 (0.40.1), December 5, places Logical processors after Heatmap and before
the Focus options in the chart selector, with a divider immediately below it.
The divider is container styling rather than a selectable row; persisted mode
and focus IDs are unchanged. Twenty-eight chart/shell regressions pass, and the
open dropdown render confirms the ordering and divider.

## Preferences navigation and separate information dialogs

Build 74 (0.40.0), December 5, removes the application More menu from the chart
header. File → Preferences… and the standard MacMon application-menu entry both
open the Preferences window with ⌘,. Compact/status-item entries use Preferences
and Hardware labels. Application actions remain in their native File/View/Tools/
Help menus; always-on-top state is shared directly with Compact and persistence.

`HardwareInfoWindow` now contains only inventory, asynchronous Refresh and Copy.
`GuideWindow` owns the feature topics and Show me navigation; `AboutWindow` owns
version/runtime, capability explanations, licensing and local diagnostics.
Opening Guide or About no longer starts a hardware read. Each window closes
independently and retains its own scrolling content; Guide navigation still
returns to the requested main view or Preferences section.

Validation: zero-warning Release build, 735 Mac tests (one gallery skip),
15 release-tool tests, 966 localization keys and arm64 package smokes pass.
The 302 focused checks cover dialog rendering, inventory refresh/cancellation,
Guide destinations, File Preferences placement/gesture and window-mode state.
English minimum-width Hardware/Guide/About renders were inspected. Native review
confirmed File → Preferences…, the ⌘, Preferences shortcut, the standalone
Hardware/Guide window routes and removal of the chart-header application menu.

## Chart configuration focus fix

Build 73 (0.39.1), December 5, 2026: opening the resource configuration popup
dismisses existing resource details. Its initial checkbox focus no longer opens
the CPU tooltip; explicit Tab/directional navigation retains keyboard details.
The chart layout selector has a 28-pixel height and shares the gear's vertical
center. The chart label is centered as well. Twenty-six focused resource,
popup and multilingual layout regressions pass, including automatic-focus
tooltip suppression and explicit keyboard focus behavior.
The Release build has zero warnings; arm64 packaging/native smokes pass. The
packaged chart selector's vertical alignment was checked on the unlocked Mac.

## WinMon layout alignment

Build 72 (0.39.0) closes the remaining layout differences identified against
WinMon 5.8.3. `ActivityTabs` supplies a shared tab/search/row-limit header;
`MainWindow.ActivityHeader.cs` moves the actual controls between header hosts,
preserving independent filters, limits, handlers and accessibility names.
`TableToolbarLayout` retains sort/filter controls and counts below the tabs.
Standalone Jobs and Connections views keep their complete original toolbars.

Tab order is Processes, Jobs, Connections, Usage. `TabOrderVersion=2` migrates
both the original layout and version-1 saved selections once; export defaults,
Guide navigation, visibility guards and diagnostics follow the new order.

Chart resource controls live in a dismissible flyout, leaving plot geometry
unchanged. Live axes show localized relative ages; inspection retains clock
labels. The full action toolbar is replaced by a More flyout; Compact moves its
essential Full/always-on-top controls into the status footer, reducing fixed
height from 224 to 186 without putting buttons back in the native title bar.
Outer margins shrink from 20 to 8; ordinary table rows have a 36-pixel minimum.
Platform-specific metrics and Jobs terminology are preserved. CLI, MCP and
user-facing performance tools remain follow-on work after initial release.

Build 72 validation: 735 Mac tests (one gallery skip), 15 release-tool tests,
964 localization keys, 16 final shell/popup checks and arm64 package smokes pass.
Native review verifies shared per-view search/limit controls, retained queries,
relative live labels, denser rows and the shortened Compact footer. The native
popup windows are omitted by the desktop-control capture surface. On December 4,
the maintainer visually reviewed build 72 and confirmed the gear/More appearance,
completing native layout acceptance alongside the passing pointer-opening,
geometry and dismissal regressions.

## Chart controls and window toolbars

Build 71 (0.38.0) follows WinMon's chart layout: layout selection and a larger
configuration button on the left of the header, History and Auto Capture on the
right, and a footer containing one Pause/Return to Live button, selected time,
collection status and retained-history ranges. F8 toggles pause/live. Pausing
holds the chart timeline and process observations without opening the capture card
or stopping collection; top resource gauges remain live. Returning to Live catches
up to the latest samples. Selecting an earlier chart sample keeps the chart window
anchored and opens the capture card. Expired observations are labelled
and can always return to Live. Collapsing the chart moves focus out of the footer.

Full and Compact views keep application actions in a toolbar below the native
title bar. Compact height is 224 pixels to preserve gauge space after the move;
Full and Compact retain separate size/position anchors. The native top menu is
unchanged. Layout checks cover all ten languages at 800 and 1000 pixels, and
interaction coverage verifies pause/resume while new samples continue arriving.
The build passes 734 Mac tests (one gallery skip), 15 release-tool tests and the
960-key localization audit, plus arm64 native package smokes. Native F8
pause/resume, footer state and Full/Compact toolbar placement were verified on
the unlocked Mac; 280 final focused icon/layout tests pass.

## Native top menu

Build 70 (0.37.0) adds the WinMon initial-release File/View/Tools/Help actions
through a window-owned Avalonia `NativeMenu`. `TopMenu` owns localized labels,
gestures and current Full/Compact/always-on-top checkmarks;
`MainWindow.TopMenu.cs` routes commands to the existing dialogs and view state.
Settings and Quit retain their standard macOS application-menu placement.
The optional status-item menu remains a separate surface. CLI, MCP and
user-facing performance tools stay deferred until after initial release.

Validation: 733 Mac tests (one gallery skip), 15 release-tool tests, 957-key
localization audit and native package smokes pass. Eight final focused desktop
tests pass after submenu refresh wiring. Native top-level menus and ⌘E Export
routing were observed. The desktop-control tool returned stale native menu-item
targets and empty modal-window trees, so full click acceptance remains open.
The unlocked palette walkthrough passed creation/edit/rename, Settings Cancel/Save,
native import/export, collision naming and invalid-file recovery; the selected
custom ID and colors persisted on shutdown. Relaunch/contrast remains open.

## Dependencies and verification

MacMon (Avalonia) references MonCore.MacOS and the pinned MonCore NuGet package. MonCore.MacOS references only MonCore. Shared code and portable tests belong to WinMon; MonCore uses the `MonCore.Monitoring` namespace. No Windows adapter or copied shared implementation is compiled into MacMon.

MacMon consumes the four canonical WinMon packages at **6.1.1-shared.2**. Run `bash tools/bootstrap-shared.sh` before locked restore. The [package manifest](../dependencies/shared-packages.json) records the source and artifact commits, Windows build tools and archive hashes. Source rebuilding is no longer part of bootstrap; differing rebuild bytes require a new identity. See [native baseline acceptance and upstream candidates](shared-baseline-2026-12-15.md). The optional `tools/MonCore.Performance` benchmark now defaults to the exact canonical `6.1.1-shared.2` package; `MonCoreBenchmarkVersion` can select an exact historical version for comparison.
Shared types now use `MonCore.Monitoring`. Native source-owned traffic preserves
Unix lifetime domains, executable attribution and clocks; thin connection
retention remains enabled. Daily archive and targeted capture policies support
exact paths without changing Windows defaults. Locked package identities are
never reused for different bytes.

```sh
bash tools/verify.sh --smoke
bash tools/package-app.sh
open artifacts/osx-arm64/MacMon.app
```

Verification keeps Clang and Swift module caches under `artifacts/` by default
so the release-tool tests can compile Swift inside a workspace sandbox. Existing
`CLANG_MODULE_CACHE_PATH` and `SWIFT_MODULECACHE_PATH` overrides are preserved.

The old bootstrap remains for rollback but is not the source of the current package. Stage the current MonCore and pinned-source shared host packages in `artifacts/local-feed`; `NuGet.Config` maps them exclusively to that feed. Locked restore and the complete native macOS suite must pass before removing the legacy patch/bootstrap. The Windows build passed, but Windows cannot validate the Darwin collector, native helpers, or macOS UI.

Commands run from MacMon's root, selecting SDK 10.0.401 instead of WinMon's Windows SDK pin of 10.0.402. Packaging publishes into a fresh staging bundle and runs its own native smoke on a matching host architecture before replacing the generated app, preventing stale DLLs from earlier local-package builds. The app is ad-hoc signed for local development. Intel packaging accepts `osx-x64`, but execution is validated on Apple Silicon only.

## Portable process contracts

`ProcessLifetimeIdentity` combines PID, an opaque start token and an explicit `ProcessLifetimeDomain`. Tokens are comparable only within their domain and originating machine/boot. Existing Windows constructors retain FILETIME identity. Mac observations use Unix microseconds from BSD start seconds/microseconds; `StartedAtUtc` is separately supplied for presentation. The legacy `CreationTicks` property carries that opaque token and must not be interpreted as FILETIME by portable consumers.

`ProcessIdentityPolicy` supplies executable keys and their comparer. Ranking, pins, selection and usage receive the same policy. Windows defaults preserve case-insensitive path/name grouping. MacMon selects `ExactPaths`: ordinal, case-sensitive path comparison, with a per-lifetime fallback when the path is unreadable. This deliberately avoids merging distinct executables on case-sensitive volumes. It does not promise to merge aliases or differently spelled paths on case-insensitive volumes. Adapters can supply canonical file identity policies later.

`CpuAvailable` distinguishes unavailable interval CPU from measured zero without changing the existing Windows constructor. Portable consumers use nullable `ObservedCpuPercent`. Ranking excludes explicitly missing intervals from CPU averages; compaction preserves unavailable rows. Samples opt into `IndependentProcessReadings` so failed system CPU does not invalidate process CPU, memory or thread observations. Windows samples retain the original defaults. Usage totals remain observed totals over frames with system CPU, keeping their denominator consistent; they skip missing process CPU contributions. Portable usage is reassigned after an executable changes through exec.

The old Windows restart format is unchanged. Saving portable domains, timestamps, availability states or independent process frames through that serializer returns false before writing. MacMon does not restore Windows history; its separate Mac history format is described below. Grouped pins and usage snapshots record their identity policy and reject mismatched policy restoration. Portable CSV appends lifetime-domain/start-time columns and leaves unavailable CPU empty; Windows CSV columns remain unchanged.

## Native collection and app behavior

The system reader uses `host_statistics(HOST_CPU_LOAD_INFO)` for cumulative CPU states, `sysctlbyname(hw.memsize)` for installed RAM and `hw.logicalcpu` for machine capacity. The host port is released on disposal. `DriveInfo` reads the configured volume's capacity, defaulting to `/System/Volumes/Data`. Memory uses the stable rev1 `host_statistics64` layout and `host_page_size`. Estimated used physical bytes are `(internal - purgeable + wired + compressor) * pageSize`; cached bytes are `(external + purgeable) * pageSize`. Available bytes are the complement of this estimate, not a guarantee of immediately allocatable RAM. Invalid counters remain unavailable. The memory trace is recorded even on CPU-baseline frames. Compressed bytes describe physical compressor storage, not uncompressed logical pages. Live pressure reads `kern.memorystatus_vm_pressure_level`, whose [XNU sysctl handler](https://github.com/apple-oss-distributions/xnu/blob/main/bsd/kern/kern_memorystatus_notify.c) returns dispatch flags 1/2/4 for Normal/Warning/Critical; denied or unknown values stay unavailable. Pressure and compressed details are live adapter metadata, not persisted shared metrics. Data-volume capacity remains separate from aggregate storage activity, described below.

The process reader uses `proc_listpids`, `proc_pidinfo(PROC_PIDTASKALLINFO/PROC_PIDTBSDINFO)` and `proc_pidpath`. Native layouts match the SDK's `sys/proc_info.h`; tests assert the layout sizes and exercise real reads. Native CPU counters use Mach absolute ticks, as in [Apple's implementation](https://github.com/apple-oss-distributions/xnu/blob/main/osfmk/kern/bsd_kern.c). The adapter converts them through `mach_timebase_info` to nanoseconds, including Apple Silicon's non-unit timebase; an actual-workload test compares the result with .NET process CPU accounting. Enumerations retry instead of truncating. Each path lookup is followed by a start-identity recheck. Exited, denied and raced observations are counted separately from successful rows. Readable BSD identity can still produce a row with unavailable CPU/memory when task details are denied. No permission escalation is requested.

Process CPU divides lifetime CPU deltas by the actual per-process monotonic interval and machine logical-core count. First readings, PID reuse, counter rollback, missing previous reads and wake gaps require fresh baselines. Rates use monotonic time. Wall time is used for labels and discontinuity detection because some Mac monotonic clocks stop during sleep. Resident bytes are kept distinct from private committed memory and macOS physical footprint.

`MonitorSession` captures once per second and posts ordered drains to Avalonia's dispatcher. The process list substitutes the full current frame into the short ranking window, keeping every observed idle process visible while retained history remains compacted within MonCore's sample-count/process-entry budgets. CPU averages cover observed intervals in the last five seconds. Memory and threads use the newest observation; exited lifetimes are filtered from the live list. Search and sorting preserve lifetime selection. The sampling thread receives an immutable retention snapshot. Unknown readings use a dash, and chart gaps break connecting lines.

## Evidence and remaining checks

On October 25, 2026, Apple Silicon, macOS 26.6, .NET SDK 10.0.401:

- 152 shared portable tests passed, including legacy Windows history fixtures, case-sensitive policy behavior, PID/domain reuse, pins, selection, exec usage, partial CPU and portable CSV.
- 21 Mac collector tests passed, covering layouts, native reads, protected/exited/raced processes, CPU normalization, resets and partial failures. Native smoke reported hundreds of process rows and readable CPU/memory/thread values for its own lifetime.
- The full WinMon solution and Windows adapter test assembly cross-built with `EnableWindowsTargeting=true`, zero warnings. This does not execute the Windows tests or replace `Verify.ps1`.
- Local package reproduction, locked restore, Release build and native smoke passed. The packaged desktop app was visually checked for name/PID search, memory sorting, start/path details, all observed idle rows and selection surviving live refresh. Repeat these checks after UI changes.

The repeatable core microbenchmark is `tools/MonCore.Performance`. For an existing local baseline package, pass `-p:MonCoreBenchmarkVersion=3.4.1`; the default is the current prerelease. It feeds 850 processes across six observations, warms the ranking path 1,000 times and measures seven batches of 500 operations. On this Mac, medians changed from 165.4 to 165.8 microseconds for grouped ranking and 13.7 to 12.1 microseconds for usage. Ranking allocations grew from 32,416 to 35,652 bytes per refresh for portable metadata; usage remained 32 bytes. These measurements do not replace WinMon's Windows UI/pixel/performance suite.

Windows runtime, smoke, performance and Store checks were reported completed and passing by the maintainer on October 25, 2026.

Outstanding platform checks: Intel execution; actual sleep/wake and reboot behavior. Simulated clock/wake gaps are covered. GPU remains research work. Read-only current-context launchd monitoring is implemented below. Mac persistence and distribution tooling are implemented below; actual Developer ID notarization remains an external gate.

## Parity implementation progress

Work proceeds in separately verified commits on `codex/winmon-parity-slices`.

1. Memory usage/pressure: implemented. Release build has zero warnings; 30 collector tests and native smoke pass. Packaged Apple Silicon app visually checked for memory card wrapping, live pressure and separate CPU/memory traces.
2. Grouped processes, pins and sparklines: implemented. 35 collector/presentation tests and native smoke pass; packaged app visually checked for grouping, search, pinned-only filtering, selection and trails. Pin/view persistence is implemented in slice 6.
3. History inspection and CSV export: implemented. 39 collector/presentation tests and native smoke pass. Packaged app checked for Capture staying fixed while top readings advance, chart marker, 10-minute range selection and a native-dialog resource export verified on disk.
4. Network and disk activity: implemented. 48 tests and native smoke pass; packaged UI checked for network selection, rate readouts, separate activity chart and process disk-I/O columns.
5. Usage totals and automatic captures: implemented. 53 tests and native smoke pass. Packaged Usage tab visually checked. Capture dialog and a live CPU trigger were subsequently checked after unlock: a report was saved and its marker/list selected the retained peak. Split-pane keyboard resizing and dashboard scrolling were verified after fixing overlapping minimum heights.
6. Process tools and preferences: implemented. 62 tests and native smoke pass. Packaged properties, copy, captured-target termination of a disposable sleep process, disabled self-group action, saved grouped pin/filter/always-on-top restoration, keyboard pane resizing and dashboard scrolling verified.
7. Portable persistence and distribution readiness: implemented. 72 Mac tests, three release-workflow tests and native smoke pass. Packaged restart/history/report restoration verified. Developer ID notarization, Intel execution and physical sleep/wake/reboot remain external validation gates; details follow.

GPU remains separate capability research; the launchd investigation below now has a read-only implementation. Windows runtime, smoke, performance and Store verification are complete per maintainer report; they do not need to be repeated for Mac-only UI/collector changes.

### Process presentation and performance

`ProcessPresentation` composes MonCore ranking, search and pins. Grouped memory is explicitly a resident sum, sorted by that sum in the Mac UI; no private-byte measurement is invented. Idle current lifetimes remain visible. Individual pins and selection retain lifetime identity; grouped pins use the same exact-path policy as ranking. Their combined immutable retention predicate reaches the sampler. Missing pins display a state and unavailable metrics. Switching grouping clears selection but preserves the separate pin lists.

Thirty-second sparklines use the selected metric on an independent local scale. Missing retained observations and collection gaps break trails; absent compacted rows are not silently shown as measured zero. Group trails stay unavailable if an observed member's metric is missing. The trail builder uses one row index and fixed arrays per refresh, caching policy keys while preserving exec path changes.

Run `dotnet run --project src/MacMon -c Release -- --presentation-benchmark` for 850 processes, 120 samples, 20 warmups and seven batches of 20 refreshes. On this Apple Silicon Mac, the final run measured medians of 0.545 ms / 316,856 bytes for ranking/filtering without trails, 1.045 ms / 1,014,256 bytes for individual rows with trails and 3.259 ms / 501,656 bytes for grouped rows with trails. The extra work buys 30-second per-row histories at one refresh per second; this is synthetic presentation overhead, not total application CPU or memory. An initial implementation allocated 4.3 MB per individual refresh; fixed arrays and cached keys reduced it before commit.

### Capture and export

`HistoryInspection` selects by monotonic timestamp plus wall timestamp. Capture uses compacted history ending at that exact sample; live ranking substitutes the full current frame. Expired selection stays expired until the user chooses another moment or Live. The chart uses monotonic coordinates for selection and marks the selected moment. Top resource cards always remain live. A 2/10/30/60-minute choice changes chart range and the history capacity; the initial default retains up to ten minutes while showing two. Entry budgets can shorten available history.

Resource/process CSV exports snapshot retained samples in the current chart range before opening Avalonia's native save picker. They export that dataset regardless of current table filters, grouping, or Capture selection. MonCore writes invariant numbers and UTC timestamps through a sibling temporary file and atomic replacement; portable process fields preserve opaque identities and missing CPU. CSV contains retained observations, including gap rows, not a full process census at every second. Export runs off the UI thread and reports errors without discarding recording. A UI-driven resource export produced 20 readable rows with missing baseline CPU and measured memory bytes.

### Network and storage activity

Network counters come from .NET `NetworkInterface.GetIPStatistics` for one non-loopback adapter. Automatic chooses an active Ethernet/Wi-Fi interface and keeps it until it disconnects; it does not promise default-route detection. The user can explicitly select other interfaces, including virtual adapters. Offline/missing interfaces have unavailable counters. Interface list changes preserve the selected ID. No adapters are summed, preventing physical/VPN double counting.

Storage counters sum the [IOBlockStorageDriver Statistics](https://developer.apple.com/documentation/iokit/kioblockstoragedriverstatisticskey) table's cumulative read/write bytes. Every IOKit object and owned CoreFoundation value is released. Missing drivers, invalid values and overflow produce unavailable totals. Registry entry IDs identify the exact driver set so hot-plugging requires a new baseline. These rates describe all enumerated block-storage drivers, not one APFS volume and not active-time percentage. They occupy the secondary-disk activity fields with an explicit name; primary disk fields continue to describe `/System/Volumes/Data` capacity.

`proc_pid_rusage(RUSAGE_INFO_V2)` supplies each readable process's disk read/write counters. The 160-byte SDK layout is asserted in tests. The final BSD lifetime recheck covers this lookup as well as executable-path lookup. Each direction is differenced independently, so a rollback in one cannot be masked by growth in the other. These rates exclude network I/O and must be labeled Disk I/O in Mac UI/report presentation; the shared CSV `io_bytes_per_second` field carries this Mac measurement. Group totals contain observed contributions and may be incomplete when member readings are denied.

All rates use actual monotonic intervals and require successful adjacent observations, an unchanged source identity, and nondecreasing counters. Wake gaps reset baselines. System activity is independent of CPU collection availability. The activity plot shows receive+send in blue and storage read+write in gold, with a labeled shared automatic rate scale; CPU/memory remain on a separate percentage plot. Both plots select the same capture moment.

`--collector-benchmark` warms ten captures and measures fifty native captures without sleeps or UI drawing. With roughly 450 readable processes on this Mac, commit `ef4ef78` measured median 1.96 ms/capture, 2.02 CPU ms and 459,294 allocated bytes; this slice measured 6.63 ms, 6.92 CPU ms and 1,109,113 bytes. The additional roughly five CPU milliseconds per one-second capture pays for interface enumeration, IOKit storage and per-process rusage. These burst measurements include JIT/cache effects and do not replace a sustained UI run or establish application-wide CPU usage.

### Usage and automatic captures

The Usage tab reads `MonitorSession.Usage`, which receives uncompacted live frames exactly once. CPU time and disk-I/O bytes group by the Mac identity policy and include exited applications. Search/sorting are presentation only. Reset begins a new session-accounting period; CSV snapshots its totals and denominator before the native save picker opens. Chart range and historical selection do not alter totals. Missing readings contribute no invented activity; these are observed totals, not lifetime accounting from process creation. GPU totals are not displayed.

`MacCaptureOptions` restricts the shared capture engine to CPU, memory estimate, network (the busier direction in decimal Mbps) and process CPU (one-core percent). Duration, threshold and cooldown normalize to the shared supported ranges. Disk active-time and GPU rules are unavailable. `LiveSampleRecorded` feeds ordered full observations to the engine; it does not replay restored or selected historical samples. Shared gap, availability, hysteresis and cooldown behavior remains intact. Capture settings persist with the preferences on normal exit.

Each firing retains a bounded marker/metadata entry and enqueues a full-peak report to a single bounded disk writer. Full peak process rows are interval readings, not five-second averages, and say so. Network reports explicitly lack process network attribution; Mac process I/O is disk only. Reports include UTC and local/time-zone labels, raw units, unknown readings and the triggering process when applicable. Filenames contain UTC time and a UUID. Writes flush a temporary file before rename. Pruning requires both a MacMon capture filename and the first-line ownership marker; it does not remove WinMon/user files. Accepted reports drain before the window closes; write failures appear in app status. Automatic capture markers and their list open retained peaks or saved reports once history has expired. Manual Copy capture uses current filters, grouping and five-second averages with explicit notes.

The dashboard is in a scrollable upper pane separated from the bounded data pane by a draggable divider. This keeps a usable minimum data area while allowing the resource controls to scroll on short windows. Hidden process/Usage tabs skip their row rebuilds while sampling and accounting continue.

### Process tools and preferences

Properties and Copy details resolve the lifetime/executable selection independently of row slots and filters, including retained history. Details state their averaging window and distinguish resident sums and disk-only I/O. Reveal in Finder passes the captured path as a separate argument to `/usr/bin/open -R`; it does not execute that file. Historical and unobserved rows cannot request termination. Self/PID 0/PID 1 targets and groups containing MacMon are protected.

`MacProcessActions` prepares one immutable target per current observed lifetime before confirmation. A group is rejected if any member cannot be prepared safely. The confirmation lists exactly those targets; no later enumeration adds new members. Each native preparation gets a task-name port, reads `TASK_AUDIT_TOKEN`, then checks BSD start microseconds, current effective UID and executable path. Ports are released promptly. Only same-user, non-root targets are allowed. Execution revalidates identity/path/ownership and calls [`proc_signal_with_audittoken`](https://github.com/apple-oss-distributions/xnu/blob/main/libsyscall/wrappers/libproc/libproc.c) with SIGTERM and the original token. The kernel validates PID version at delivery, covering exits/reuse/exec after validation. There is no PID-only fallback or elevation. Success means a termination request was accepted; processes may ignore SIGTERM. The app waits for an already-confirmed delivery task before exiting. Native tests and a UI confirmation test terminated only disposable sleep children; stale, other-user, root, self and replacement-executable cases are covered through the action seam.

Preferences use versioned JSON in `~/Library/Application Support/MacMon/settings.json`, flushed to a temporary file before replacement. Dimension/index/rule/pin normalization occurs before control assignment. Invalid files are preserved with unique `.invalid-*` names; an unknown newer format disables saves and preserves the original. Normal exit saves view, sort, tab, window dimensions, splitter ratio, pins, network selection, Always on top and capture settings. The sampling loop receives immutable retention snapshots as before. The boot-session UUID scopes restored individual pins; on a changed or unavailable boot UUID only executable-group pins restore. Usage totals still begin fresh. Window dimensions are clamped to the current screen's work area where possible.


### Restart history and distribution readiness (slice 7)

Opt-in **Keep history across restarts** writes `~/Library/Application Support/MacMon/history.mmh.gz` on clean exit. A Mac-specific versioned gzip format preserves compacted observations, missing values, Unix-microsecond identities, original time-zone offsets and per-sample boot provenance. The Windows restart format is untouched. Limits are 3,600 samples, 500,000 process entries, 64 MiB compressed, 192 MiB expanded and bounded string tables. Atomic flushed replacement preserves the previous complete file on a failed save. Corrupt files are preserved under `.invalid-*`; unknown versions disable replacement. Turning the option off removes the application's saved history on clean exit. This is local restart storage, not an interchange format or crash-recovery journal.

Restore filters by age using the newest saved wall time plus saved monotonic intervals, then rebases into a positive virtual monotonic clock shared with future frames. This handles short uptime after reboot without interpreting old monotonic ticks as current uptime. History ahead of the current wall clock by more than five seconds is ignored. Actual elapsed time across an offline wall-clock correction cannot be reconstructed reliably. Restored samples never feed Usage or automatic rules. The app initially selects the newest restored moment; resource cards wait for fresh live readings. Foreign/unknown-boot historical individual pins are disabled, executable-group pins remain available, and selection clears across boot origins. Report metadata reloads independently; exact keys or unique original wall timestamps reconnect retained peaks after repeated rebasing. Ambiguous/expired peaks open their reports instead. Minimized/hidden windows skip presentation rebuilds while collection and accounting continue.

`--history-benchmark` saved/restored 588 samples with 499,800 synthetic process entries: 666.6 ms save, 541.6 ms load, 11,283,554 compressed bytes on this Apple Silicon Mac. The repeated synthetic values compress well; this is persistence throughput evidence, not a maximum real-world file-size prediction.

A 60-interval `--measure-process PID 60` run against the packaged single-file GUI with roughly 440 readable processes, individual CPU ranking and two-minute history measured mean 0.389% of total machine CPU, peak 1.480%, and peak resident 226.9 MiB. The machine has ten logical cores; Activity Monitor's one-core CPU convention would show approximately ten times those percentages. This short run included other desktop activity and is not a long-duration memory/leak or sleep/wake test.

Packaging now publishes a self-contained .NET single-file host plus the three Avalonia/Skia/HarfBuzz native libraries. Version 0.2.0/build 2 comes from MSBuild properties. Managed DLLs and runtime JSON are embedded, avoiding invalid code placement under `Contents/MacOS`. `sign-app.py` signs nested Mach-O code inside out and verifies with strict deep verification; it never uses `--deep` for signing. Development uses ad-hoc signing. Developer ID uses secure timestamps, hardened runtime and only the JIT entitlement required for [non-AOT .NET on macOS](https://learn.microsoft.com/en-us/dotnet/core/deploying/macos). No debugger or library-validation exception is added. Close a running packaged app before replacing its bundle: older multi-file builds can fail late assembly loads after their files have been replaced.

`tools/package-app.sh [osx-arm64|osx-x64] [--identity CERTIFICATE]` creates the app, ZIP and SHA-256 file after native smoke on matching hardware. `tools/package-release.sh RUNTIME CERTIFICATE KEYCHAIN_PROFILE` requires a clean committed tree, matching native hardware and a valid Developer ID Application identity. It runs verification, signs, submits with `notarytool --wait`, requires Accepted, staples and validates, checks strict signatures and Gatekeeper, then rebuilds the final ZIP from the stapled bundle. Output under `artifacts/releases/VERSION/RUNTIME` includes the checksum and source commit manifest. Failed submissions retain staging logs and do not produce a final release directory. This follows [Apple's notarization workflow](https://developer.apple.com/documentation/security/customizing-the-notarization-workflow); invoking it uploads the app to Apple.

Release workflow tests use mocked Apple signing/notary commands and a disposable fixture, checking sequencing, rejection behavior, hardened signing arguments and that the final ZIP includes the stapled ticket. These tests do not prove Apple acceptance. The normal user's keychain has Apple Development/Distribution identities but no Developer ID Application certificate/private key. No real notarization submission, stapling or Developer ID Gatekeeper assessment was performed; a notarytool profile is also not yet verified. Intel execution, actual sleep/wake/reboot, and older macOS versions remain hardware/manual gates. Tests simulate reboot and clock discontinuities. The bundle declares macOS 13 minimum; runtime validation here is macOS 26.6.2 only.

Packaged UI verification confirmed a live low-threshold CPU trigger, saved report, clean exit, restoration of 24 history samples in Capture mode, restored report selection linked to its peak, fresh live process readings and independent fresh Usage accounting. The test rule was returned to disabled with its normal 90%/10-second values. Full verification passes 72 Mac collector/presentation/persistence tests and three release-workflow tests with zero build warnings, plus native smoke. Earlier portable/Windows evidence above remains applicable; Windows runtime, smoke, performance and Store checks were reported passing by the maintainer.

### Separate GPU investigation

[Metal counter sampling](https://developer.apple.com/documentation/metal/gpu-counters-and-counter-sample-buffers) instruments an application's command work. It does not establish an all-process system utilization contract, and supported counters vary with the [Metal feature sets](https://developer.apple.com/metal/feature-sets/). A normal-user `IOAccelerator` registry probe on this Mac exposed one entry with `Device Utilization %`, `Renderer Utilization %` and `Tiler Utilization %` keys. This is experimental evidence for this machine, not a documented portable interface. Normal-user `powermetrics --samplers gpu_power` refused to run without superuser privileges; no elevation was attempted.

A next GPU slice should first prototype capability discovery behind an unsupported fallback, validate idle/loaded readings on multiple Apple Silicon generations and Intel/integrated/discrete configurations, and establish units/reset/source identity before exposing a chart. Per-process attribution needs a separate supported source. Until those checks pass, GPU stays unavailable and no GPU rule or estimated process attribution is offered.

### Initial launchd investigation

The installed SDK's `launchctl(1)` manual explicitly warns that newer output has no fixed format and is intended for humans rather than API parsing. A read-only normal-user `launchctl list` succeeded with 512 job rows in this login session; only the count was retained. No job was modified. Apple's [launchd job documentation](https://developer.apple.com/library/archive/documentation/MacOSX/Conceptual/BPSystemStartup/Chapters/CreatingLaunchdJobs.html) provides the job/KeepAlive model. System, user and GUI domains have distinct identity and permission boundaries.

A next launchd slice should provide a read-only current-user inventory with domain+label identity, distinguish loaded/running/inactive/disabled states, and mark partial or unsupported discovery explicitly. Any CLI parser needs captured-version fixtures and failure detection rather than an assumed stable format. Reported PIDs must be matched to verified process lifetimes; worker attribution should remain conservative. Model this as Mac jobs rather than Windows Services compatibility records. Only after inventory is reliable should explicit start/stop actions account for KeepAlive relaunch and domain permissions. This investigation informed the read-only implementation below. Service-management actions remain outside its scope.

## Read-only launchd implementation

Work follows three slices: bounded discovery/lifetime verification; job presentation and manual refresh; automatic refresh, saved view settings and packaged validation.

### Slice 1: discovery

The adapter invokes only the absolute path `/bin/launchctl` with one allowlisted argument: `manageruid`, `managername`, or `list`. It uses no shell, labels as command arguments, job mutation, privilege escalation, plist/argument/environment inspection, or newer `print` parser. Each child has a three-second timeout, bounded stdout/stderr and cancellation cleanup. The legacy tabular header and every row must validate; malformed, duplicate or oversized inventories fail as a whole. Bounds are 2 Mi characters, 20,000 jobs and 4,096 characters per label. Negative last-exit values are signal numbers, not current job health.

Scope is the caller's current bootstrap context, described by manager UID/name and an opaque reader-local context identity. These fields do not prove a canonical `gui/UID` or `user/UID` domain, so the app does not fabricate one. Job identity combines context and exact ordinal label. The inventory contains loaded jobs visible in that context only; absence is not proof of disabled/unloaded state across other domains. A reported PID means running at observation time; no PID means not running, with no inference about on-demand eligibility or disabled state.

Before listing, the adapter captures readable same-context-user process lifetimes, then rechecks each reported PID after listing. Only unchanged Unix-microsecond identities are attached. Raced, exited, denied, newly started and other-user processes remain unlinked. This does not attribute child workers or cumulative resource usage to jobs. The optional `--launchd-smoke` prints counts, scope and elapsed time without dumping labels or arguments.

### Slice 2: job presentation

The Jobs tab searches label/PID/observed process, filters all loaded/running/not running, and sorts by exact label, running first or PID. Rows identify states as observations, retain signed last-termination semantics and never infer disabled state or job health. Details/copy show full labels, context, observation time and only a fresh exact-lifetime process match; no launchd control actions are present. Discovery runs off the dispatcher and concurrent manual requests coalesce. Failed discovery keeps the last successful inventory explicitly stale, with process association suppressed. Selection follows context+label across refreshes rather than row position or PID. Job snapshots are independent of chart Capture, CSV history and session Usage.

Verification: 87 Mac tests, three release workflow tests, zero warnings and native smoke passed. The Apple Silicon development package was checked for label search, Finder job selection, read-only details with verified start identity, manual refresh and layout.

### Slice 3: refresh lifecycle and saved views

A monotonic five-second cadence polls only while Jobs is selected and the window is visible and not minimized. In-flight requests coalesce; failure retries use the same cadence. The one-second UI heartbeat launches no discovery work for hidden tabs. Returning to an overdue view requests a refresh. Exit cancels and joins an in-flight discovery before disposing the monitor; late completions cannot publish rows. The last successful inventory becomes stale after 15 seconds or immediately after a failed attempt. Stale warnings appear beside the scope and in status/details, and process linkage is suppressed. Polling does not depend on chart Live/Capture or restored history.

Context+label selection and list offset survive refreshes. Jobs sort/filter and the selected tab save through existing version-1 normalized preferences; old files default to All loaded/Label. Search text, job inventories and process associations are not persisted. App version is now 0.3.0/build 3. Both verification and native-architecture packaging run the read-only launchd smoke alongside the existing resource smoke.

Tests cover strict captured-format shape, empty inventory versus unsupported output, bounds, duplicate labels, signed exit status, process reuse/exit/other-user/mismatched PID, filtering, fresh details, stale preservation and recovery, monotonic cadence, overlapping requests, cancellation, ignored late completion, and preference normalization/round-trip. Native discovery and UI observations do not start, stop, load, unload, enable or disable any jobs.

Final evidence on October 26, 2026, Apple Silicon/macOS 26.6.2: 91 Mac tests and three release workflow tests passed with zero build warnings, plus resource and launchd native smoke. Discovery measured 82.2–97.4 ms in individual CLI/package observations with roughly 511–525 loaded jobs. Packaged UI checks covered automatic refresh, selection and scrolled-position retention, label search, running/not-running filtering, exact-lifetime details, chart Capture independence, and restart restoration of the Jobs tab with Running/PID choices. Archive SHA-256, extracted strict signatures, version/build and extracted launchd smoke passed. No launchd state was modified.

A 30-interval process measurement with Jobs polling and Running/PID view showed mean 0.595% of total ten-core machine CPU, peak 1.646%, and peak resident 240.0 MiB for MacMon itself. It excludes the short-lived launchctl children, includes other desktop activity and is not a long-duration performance/leak guarantee. Intel, older macOS and real sleep/wake validation remain outstanding; Developer ID signing/notarization gates are unchanged.

## UI parity slice 1: settings and appearance foundation

Version 0.4.0/build 4 adds one Settings window with General, Appearance, Monitoring and Automatic captures sections. The header entry and Command-comma open the last section used in this session; the capture shortcut opens its section directly. Capture controls are extracted into a reusable editor, with one Save for every section. Restart-history preference moves from the header to Monitoring; history range/network choices remain available in both places. General exposes Always on top without inventing unsupported startup/tray options.

Settings fields form an isolated draft. Theme/palette preview is scoped to its sample controls; Cancel/window close changes neither the app nor saved preferences. Save merges only edited fields with the latest view/window/pin snapshot, normalizes them and atomically persists before applying. Errors retain the draft for retry. A pending save disables duplicate submission/Cancel and blocks dialog close; main shutdown joins it before saving its final snapshot. Unknown preference versions remain protected from replacement. Theme-only changes do not reset capture-rule duration/cooldown state.

Version-1 preferences gain normalized string choices Theme and Palette. Missing/unknown choices use Dark/Classic, preserving the previous appearance for old files. System maps to Avalonia's default theme variant; Light/Dark force their variant. Shared theme dictionaries provide window/card/text/muted/grid/marker brushes. Application actual-theme changes recalculate palette brushes without changing the chosen palette. The local System preview reads the platform preference rather than inheriting a currently forced app theme.

Classic, Ocean, Colorblind and High contrast each define four resource hues. Chart strokes meet 3:1 contrast and resource text 4.5:1 against its card surface in both light and dark variants. The Colorblind palette uses a conventional blue/orange/purple/green grouping; these contrast checks are not a color-vision certification. High contrast is a chart palette, not an override of all operating-system accessibility settings. Custom charts and process sparklines expose render-affecting styled brush properties, so existing samples repaint after appearance changes. Selection/capture markers use a contrasting theme brush. Legends no longer hardcode color names.

Headless Avalonia 12.1.4/Skia tests cover draft/Cancel isolation, every-section Save, failed-save retry, duplicate/pending save behavior, protected settings, attached chart/sparkline resource updates, legacy/unknown preferences, persistence, merge preservation and palette contrast. They render all four sections at 800×560 and every palette in Light/Dark, verifying footer accessibility. To generate the ignored previews without a desktop window:

```sh
MACMON_RENDER_OUTPUT="$PWD/artifacts/appearance-preview" bash tools/verify.sh --smoke
```

On October 26, 2026, the suite passed 100 Mac tests and three release-workflow tests, zero warnings, with resource and launchd native smoke. Generated light/dark appearance and capture-section layouts were visually inspected. Native automatic macOS theme switching and display-scaling checks remain separate from headless rendering.

Native packaged checks also confirmed Command-comma entry, local Light/Ocean preview, Save applying the theme/palette to dashboard and charts, appearance restoration after a clean restart, and the automatic-capture shortcut entering the unified section. Dark/Classic was restored after testing. Selected process metric text uses theme foreground while selected, with a headless regression covering both themes, to avoid palette colors losing contrast on selection backgrounds.

## UI parity slice 2: resource cards and MicroGauge

Version 0.5.0/build 5 uses the actual MicroGauge Avalonia controls for CPU, memory,
network and storage cards. Appearance offers Bowl, Needle, Bar and None with a local
Settings preview. Gauge style saves with the other appearance settings; older
preferences default to Bowl. Cards reserve the same height for unavailable readings
and None, using four columns at dashboard widths of 840 DIPs and above and two below.
Capacity remains a separate available/total Data volume reading.

CPU is machine capacity and memory is physical usage, both scaled 0–100%. Network is
receive + send for the selected interface; storage is aggregate read + write across
block-storage drivers. Both activity cards explicitly label bytes/second and adapt
their scale to binary powers covering the current two-minute peak. A contrasting mark
shows the live peak. Numeric zero remains distinct from unavailable. Tooltips and
accessible names include exact peak values, units, scope and details.

`ResourceGaugeHistory` receives only `LiveSampleRecorded` events, independently of
chart inspection, retention, captures or restored history. Peaks expire by monotonic
age after 120 seconds, with a 256-entry safety bound. Clock resets and gaps over 2.5
seconds reset the window; an interface switch or unavailable activity baseline clears
that activity's previous peaks. No additional polling loop or per-process attribution
is introduced. Rendering uses fixed 0–100 native gauge coordinates and maps measured
values into them. Native ranges are replaced rather than mutating render-thread data.

The [MicroGauge dependency](../dependencies/microgauge/README.md) introduces
SkiaSharp 4.150.1; real Skia pixel tests verify fills/needles and peak marks, including
unavailable/None states. Packaged smoke checks exercise the native host and collectors.
Compact view follows in UI parity slice 3 below.

Validation for this slice: 106 MacMon tests, eight upstream Avalonia tests, and three
Python release-workflow tests pass; the release build has no warnings. Real Skia
rendering covers every style across both themes and all palettes, measured zero,
unavailable values, peak expiry, source changes, draft-theme isolation and reattachment.
Native arm64 packaging passes collector/launchd smoke and strict signature checks.
The packaged UI was inspected at 1000 and 800 pixels; Bar persisted across a clean
restart, then Bowl/Dark/Classic and the original width were restored. A 30-second
visible Jobs/dashboard measurement averaged 0.523% of total machine CPU (1.635% peak),
with 240.8 MiB peak resident memory; this is one host observation, not a comparative
performance guarantee.

### Published MicroGauge packages

Version 0.5.1/build 6 replaces temporary MicroGauge builds with official
MicroGauge.Avalonia and MicroGauge 1.1.0.2 from NuGet.org. The adapter is exactly
pinned and the dependency graph remains locked. The bootstrap command and local
MicroGauge source mappings are removed; MonCore's local workflow is unchanged.
Published package metadata identifies source commit 70bb712cbdcd05bfdffeb3f9f48c785b30100a66,
which includes a radial inner-range interpolation fix. The Avalonia adapter has no
source changes relative to the initial integration.

Validation after migration: locked restore confirms both MicroGauge packages came
from NuGet.org; the release build has no warnings, all 106 MacMon tests and three
Python release-workflow tests pass, and native collector/launchd smoke checks pass.
The real Skia tests exercise published assemblies across every style, theme and
palette, including zero/unavailable values, peak marks and control reattachment.

## UI parity slice 3: compact live view

Version 0.6.0/build 7 adds a four-metric compact strip to the existing window.
Compact view and Command-Shift-M enter it; Full view, Escape or Command-Shift-M
return to the dashboard. Settings/Command-comma and Always on top remain available.
Compact gauges use the same readings, two-minute peak history, scope, units, gauge
style and palette as full view. Tooltips and accessible names retain the expanded
measurement details. All four styles reserve the same height, including None and
unavailable readings. The strip is 224 DIPs high with a 720-DIP minimum width.

There is still one MonitorSession and one native collector. Sampling, usage accounting,
automatic capture rules, reports and bounded history continue in compact mode.
Chart/table presentation and launchd inventory refreshes pause while hidden. Returning
to full view refreshes the visible data and resumes Jobs when that tab is selected.
Process filters, pins, selected tab, chart inspection and dashboard splitter ratio are
preserved; compact readings stay live even while the full chart inspects a capture.

WindowViewState keeps normal full-window dimensions separately from compact width.
Both sizes and compact mode persist on clean shutdown, and Settings merges preserve
them. Maximized/minimized bounds do not replace normal dimensions; entering compact
returns to a normal window. Transitions fit the window inside the current display's
working area. Settings opens centered on screen from the short strip so its footer
remains reachable. Old preferences default to full view.

Tests cover independent size restoration, settings merges, preference round trips,
invalid dimensions, control actions and unavailable readouts. Real Skia rendering
covers all styles, themes and palettes at widths 720 and 1000, with explicit numeric
readout-fit assertions and accessible Full view controls. Native checks cover button
and keyboard round trips, retained capture inspection, shared Always on top, Settings
accessibility, compact restart at width 720, and recovery of the saved full dimensions.

A 30-second visible compact run on the development Mac averaged 0.340% of total
machine CPU (0.519% peak), with 204.8 MiB peak resident memory. This is a single-host
observation, not a comparative performance guarantee. Native QA restored the prior
full mode, dimensions, Ocean/Bar appearance and Always on top preference afterward.

Release validation passes all 110 MacMon tests and three Python release-workflow
tests with zero build warnings, plus native collector/launchd smoke checks and
strict development-bundle signature verification.


## UI parity slice 4: live resource inspectors

Version 0.7.0/build 8 adds a keyboard-accessible Details button to each resource card
in full and compact views. An owned, modeless inspector shows its resource's current
readings, definition, live update timestamp, gauge scale and two-minute peak. The
owner remains interactive, and opening a different resource replaces the inspector.
Close or Escape dismisses it and returns focus to the source button. Windows center
on screen, have bounded size and scroll long content with a reachable Close button.

CPU details include user/system shares of machine capacity, logical cores, enumerated
process count (including unreadable processes) and the measured interval. Memory
shows used/installed physical memory, estimated available bytes, cached bytes,
compressor storage and pressure. Its definition distinguishes estimates from guaranteed
allocatable memory and identifies pressure/compressed values as live adapter metadata.
Network separates receive and send for the selected interface and explains that the
adaptive throughput scale is not link speed or utilization. Storage separates read/write
activity across readable block-storage drivers from the Data volume's filesystem path
and available/total capacity. Unsupported Windows-only fields are omitted.

ResourceDetails formats immutable snapshots from the existing live sample and metadata.
No additional collector, timer or process ranking is introduced. Providers run on open
and while their inspector is visible; chart Capture and restored history cannot become
their live source. Missing live samples suppress old values, peaks and adapter metadata.
Zero remains a measured value. Mode changes, Settings, minimize and shutdown close
inspectors; a visual reparent does not prematurely dismiss them. Topmost follows the
owner, and deferred focus restoration avoids interrupting another inspector or dialog.

The initial native popup remained open but was not exposed by the Mac accessibility
and screenshot surface. The final implementation uses explicit owned windows, whose
content, controls and update timestamps are visible to native accessibility inspection.
Tests use actual pointer/keyboard input and cover lazy refresh, Escape, focus restoration,
detach/owner-close cleanup and one-inspector behavior. Formatting tests cover partial
readings, invalid CPU values, restored-data suppression and storage/capacity scope.
Rendering checks cover both themes, long values, reachable Close controls, and compact
layouts with the Details controls enabled across all styles/palettes at 720/1000 pixels.

Native arm64 checks cover all four inspectors, live CPU updates during a fixed chart
Capture, compact Network details, the 720-pixel layout, Escape/Close and restored
full/live state. The user's current Ocean/Bar appearance, window dimensions and current
tab selection are preserved. Temporary lifecycle diagnostics were removed.

Release verification passes all 118 MacMon tests and three Python release-workflow
tests with zero warnings, plus native collector and launchd smoke checks. Real-input
inspector tests verify keyboard focus restoration after close and Escape. Distribution
checks validate the development ZIP checksum and extracted native signature/runtime.

Native resize persistence uses measured client bounds (including at mode switches
and save), rather than potentially stale requested Width/Height values. This keeps
compact-width cleanup and full-window restoration consistent after native resizing.

### UI parity slice 5 — application shell

The full view now uses a compact versioned toolbar, four resource cards at the
800px minimum width, consistent 28px buttons and smaller tab headings. Gauge
descriptions remain accessible through tooltips and the live Details windows;
secondary automatic-capture tools expand on demand. Dashboard/table resizing and
separate full/compact sizes remain intact. New installations default to 1000×900;
existing saved dimensions are preserved. The dashboard remains scrollable at
small heights and when secondary tools are expanded.

Verification: 119 Mac tests, three release-workflow tests, zero build warnings,
and native resource/launchd smoke passed. Headless shell renders cover minimum
and default sizes, both themes, card placement, chart sizing and data-pane space.

### UI parity slice 6 — chart presentation

One resource-history surface now supports Overlay, Small Multiples, Heatmap and
Focus. Four color-matched checkboxes control visible series; Focus selects a
visible metric and hiding it selects the next available metric. All-hidden is an
explicit empty state. Layout, metric mask and focus persist in version-1 settings
and survive Settings edits and compact-mode transitions. Old settings default
to Overlay/all metrics.

CPU/memory retain 0–100% scales. Network receive+send and aggregate storage
read+write have independent binary throughput scales, labeled in bytes/s; overlay
height is relative to each labeled scale. Null, non-finite and interval-gap values
are missing, rather than zero. Lines break across collector gaps and network
source changes. Heatmap cells cover at most one observed second. Capture markers
follow the visible metric. Settings appearance previews use the same renderer.

Verification: 123 Mac tests, three release-workflow tests and native resource/
launchd smoke passed with zero warnings. Rendered all four modes in both themes
with all/single/no metrics, missing observations and selected timestamps; inspected
Small Multiples and Heatmap output. Scale/persistence tests include expired peaks,
unknown settings, hidden focus and preservation through Settings edits.

### UI parity slice 7 — chart inspection

Hover previews a timestamp and all four supported readings, with a synchronized
crosshair and tooltip; it does not enter Capture mode. Click selects retained
history. The focusable chart exposes keyboard help and current capture details
to accessibility clients. Left/Right navigate samples, Home/End select visible
boundaries and Escape returns to Live. Navigation clamps when a selected sample
expires or falls outside a changed range. Live/Capture controls are above the
plot, with explicit state and a Return to Live action. Collection never pauses.

Verification: 126 Mac tests, three release-workflow tests, zero warnings and
native resource/launchd smoke passed. Real headless pointer/key input exercises
all layouts, preview versus capture, focus, navigation limits, Escape, capture
marker selection and hidden-metric marker suppression.

### UI parity slice 8 — process and usage tables

Process and Usage headers now sort in either direction and expose their current
direction to accessibility clients. Name and PID/member-count sorting supplement
resource sorting; unavailable measurements remain last within pinned/unpinned
sections. Usage also supports busy share and running/seen counts. Rows are denser
and show read-only AppKit bundle icons, with a generic fallback. Icon lookups are
lazy visible-row bindings, independent of collection, and cached for the app
lifetime with a 128-entry cap and 32px bitmaps. Native APIs were checked against
the installed AppKit SDK headers.

All rows and Top 5/10/20/50/100 controls apply after search and bundle filtering.
Matching process pins remain visible in addition to the unpinned limit. Limits
are applied before trail construction; source history and Usage totals are not
trimmed. App bundles only means an absolute executable path directly inside
.app/Contents/MacOS; nested helper bundles qualify, and unavailable paths do not.
This deliberately does not claim foreground/visible-window classification.
Actions can be hidden while selection remains tracked. Rows hidden by a filter
cannot expose process actions. CSV exports retain all applicable source data;
Copy capture uses the displayed process filters and limits. Table settings persist
without changing collection, history, exact executable keys or process lifetimes.

Verification: 135 Mac tests and three release-workflow tests passed with zero
warnings, plus native resource/launchd smoke. Tests cover direction, missing data,
group member counts, filter-before-limit, retained pins, exited Usage entries,
unchanged totals, conservative bundle membership, native cached icons, settings
compatibility and light/dark renders at minimum/default sizes. The 850-process
presentation benchmark measured median refreshes of 1.559ms / 1,051,072 bytes for
individual rows, 2.248ms / 511,648 bytes for groups and 0.668ms / 519,776 bytes for
top-20 individual rows; these are synthetic presentation costs, not total app use.

Version 0.8.0/build 9 was packaged and ad-hoc signed on Apple Silicon. Native UI
checks covered all four chart layouts, Storage focus, click/Left/Escape capture
inspection, process and Usage bundle filters/Top 5/name sorting, native icons,
action-bar hiding/restoration, compact/full transitions, and clean-restart
restoration of Focus/Storage and filtered Top-5 ascending process views. Original
view defaults were restored after testing. Package signing, both packaged
collector smoke checks, ZIP integrity and archive SHA-256 passed. Intel execution
and notarization remain the existing external gates; Windows verification was
not repeated.

### WinMon appearance alignment — 0.9.0/build 10

This implements the maintainer's detailed title/gauge/chart/table layout request
against the current sibling WinMon source. The title row extends into native Mac
chrome, reserving room for traffic lights, marking its interactive buttons as
chrome user controls and its remaining surface as a drag area. Info, Settings and
Export are left; compact/full and Always on top are right in both modes. Export
contains all three existing CSV paths. Info reports supported OS, architecture,
logical-core, memory, volume and interface information.

Readouts now use WinMon's 98px geometry and layout, smaller unit suffixes,
resource-colored chart checkboxes and hover/keyboard resource tooltips instead
of Details buttons/windows. The seven styles are Bowl, Needle, Segmented Arc,
Left Bar, Bottom Bar, Segmented Bar and None. The renderer ports WinMon's drawing
geometry to Avalonia rather than retaining a four-style MicroGauge adapter; that
dependency and its bundle license copy are replaced by the WinMon renderer and
license. Source provenance is recorded under `dependencies/winmon-ui`. Existing
Bar maps to Bottom Bar.
Tooltip providers run only while open; values stay live, Escape/focus loss/
detach dismiss, and opening a keyboard resource tooltip closes the previous one.

The chart header uses one combined layout/focus menu, central Live/Capture
chips, right-hand 2/10/30/60-minute chips and the Auto menu for settings/reports.
Series toggles live on the gauges. Small Multiples and Heatmap use stacked lanes
in CPU, memory, storage, network order. Focus puts its selected metric above the
other lanes. Routine readout/instruction/status blocks are removed from the chart;
inspection tooltips retain readings, interval gaps and labeled history scales.
The full view no longer needs a scrolling dashboard. Network selection remains
in Settings, and volume capacity is available through Info/storage tooltip.

Tabs are Processes, Jobs, Usage, with their count/status summaries aligned right.
A saved-tab layout marker migrates legacy Usage/Jobs indices once. The old default
2:1 pane split migrates to 1.15:1; custom splits, including the maintainer's 1.92,
remain intact. The data pane has WinMon's 344px minimum. Compact height is 178px
with an integrated native title row and the same 98px readouts.

Table headers follow the requested Top/by/Search/filter/chip order and wrap at
narrow widths. Row separators, WinMon-like name/detail rows and numeric alignment
are shared across tables. Process columns are process/PID, history, CPU, resident
memory, disk MiB/s, threads, pin. A star pins the clicked exact lifetime/group and
is disabled where provenance forbids pinning. Existing captured-target termination
and other actions remain in the selection bar. Usage adds Copy Usage and selected
app properties/copy/reveal; duration and seen(running) formatting match WinMon.
Copy uses the displayed rows and sanitizes embedded TSV delimiters; CSV preserves
its existing all-source semantics. Process/Jobs histories share their metric scale
across displayed rows; CPU uses 0–100%.

Jobs stay read only. Top limit applies after filtering/ranking. CPU/memory/disk
readings and 30s histories describe only a fresh, verified direct process lifetime;
stale, unmatched and reused PIDs stay unavailable. Native discovery still polls
every 5s while visible; presentation can use each new live process frame. Trails
break on missing intervals and wake gaps. Application jobs show verified process
names over their exact labels; job label/PID/last exit/scope remain in tooltips
and properties. No Windows GPU, handle, service-control or child-worker readings
are invented.

Verification so far: 143 Mac tests and three release-workflow tests pass, with
zero build warnings, native resource/launchd smoke and both-theme renders. Added
checks cover migration, range chips, combined focus/visibility, stacked order,
real popup input, all seven gauges, tooltip lifecycle, shared histories, Jobs
metric identity/freshness, row separators and Usage report formatting. The
final 600-job/850-process presentation fixture measured 2.615ms / 1,778,044 bytes
per refresh. Individual process rows measured 1.123ms, grouped 2.444ms and top-20
0.687ms; native discovery and total app usage are separate.

The final arm64 development package was rebuilt from commit 99c2fc4 after a
clean quit, and passed ad-hoc strict signing, packaged native collector/launchd
smoke, archive integrity and SHA-256 verification. Native UI checks passed for
integrated traffic lights/title buttons, all three Export CSV save dialogs
(cancelled), Auto navigation to Automatic captures settings (cancelled), exact-row
MacMon pin/unpin, Individual/Grouped chips, Copy Usage (348 displayed rows), range
chips, Live/Capture, vertically stacked Small multiples, compact/full transitions
and compact Info. Application jobs show their verified friendly process names.

Native popup surfaces are omitted from the automation AX tree/screenshots: Export
and Auto were verified through keyboard activation and their resulting native
dialogs. Gauge keyboard focus was verified, but native tooltip appearance could
not be visually inspected through that surface; tooltip content, live refresh,
Escape and lifecycle behavior are covered by the passing headless UI tests.

After checks, the original Dark/High contrast/Bowl preferences, 800×990 full view,
1000px compact width, custom 1.92 pane ratio, Jobs selection, Focus Network, 2m,
all series, Individual mode and always-on-top off were restored and verified on
restart. The temporary test pin was removed. The final app is left open.
Archive: `MacMon-0.9.0-osx-arm64-dev.zip`; SHA-256:
`7873ac98fb7c7ed0fc184408eaea40baab12178a1c81f22170fb17f7276b7cfa`.

## Readout and chart refinements — 0.9.1/build 11

The title bar is 44px (previously 36px), with resolution-independent vector icons
and explicit accessible action names in full and compact views. Compact height
increases by the same 8px. Gauge checkboxes use their resource's text accent with
a contrasting check mark; checkboxes and names share a centered heading row.
Memory's main detail omits “physical”. Storage is labeled Disk throughout the
visible shell, chart choices, tooltip title and settings preview. Disk details
show combined read/write throughput. CPU details use a real CpuClockMhz reading
when present, otherwise “Speed unavailable”; the present Mac collector does not
supply clock speed. System CPU remains available in the resource tooltip.

Network's main gauge and chart now use download alone, with upload separately
below the gauge. Display units use decimal Kbps/Mbps/Gbps, matching WinMon;
underlying samples, CSV and byte counters are unchanged. Missing upload no longer
suppresses a known download reading. Peaks and adaptive scales follow download,
and source changes still reset the peak window. Detailed receive/send rows retain
their explicitly labeled byte-rate units.

Clicking a chart opens its captured-reading tooltip immediately after pointer
routing completes. Its reading and cursor stay fixed while the pointer moves;
arrow keys change the capture and Escape returns to Live. Losing focus or
detaching closes the tooltip. All chart layouts reserve a shared time axis with
five sample-clock labels and aligned vertical grid lines. CPU and memory retain
0–100% scales. Disk remains combined bytes/second: its native counters do not
provide Windows-equivalent active-time percentage, and throughput is not relabeled
as utilization.

Hardware follow-up: a configurable second disk is feasible through per-device
IOKit discovery, identity and counter baselines. The current collector aggregates
all block drivers, so selecting an APFS volume would not isolate that volume's
I/O or create a separate physical drive. CPU frequency and whole-device GPU usage
need a separately validated collector with explicit capability/availability and
hardware coverage; no model-derived frequency, nominal-frequency substitute or
fabricated GPU utilization was added here.

Verification: 144 Mac tests and three release-workflow tests passed, with zero
build warnings, native resource/launchd smoke and both-theme chart/shell/gauge
renders. New checks cover captured-tooltip opening/freeze/Escape, sample-clock
axis labels and download-only network semantics. The ad-hoc arm64 package passed
strict signing, packaged native smoke, ZIP integrity and checksum verification.
Native inspection confirmed title height/icons, colored/aligned checks, revised
readouts, time labels and click capture/arrow/Escape. Native popup pixels remain
outside the automation screenshot surface; tooltip behavior is asserted in the
headless UI tests. The user's current Focus CPU/30m/Processes preferences restored
on package launch; the checked app is left open in Live mode.

## Hardware monitoring slice 1 — CPU clock estimate

Added an optional, in-process IOReport reader for known Apple M1–M4 two-tier
CPU layouts. It reads frequency tables from IOKit instead of model constants,
then computes an active-residency-weighted requested-state frequency across all
logical cores. The gauge labels this “GHz est.” and its tooltip explains that
it is not a direct hardware clock measurement. Zero active residency, missing
channels, state-count/name changes, resets, wake gaps, malformed tables and unknown
chip/layout/library/symbol availability produce no reading. CPU/memory/process
sampling continues independently. Native handles and samples are released.
No root command, helper installation or fabricated nominal clock is used.

API signatures/state-layout behavior were checked against the primary reference
[vladkens/macmon sources](https://github.com/vladkens/macmon/blob/main/src/sources.rs)
and [residency interpretation](https://github.com/vladkens/macmon/blob/main/src/metrics.rs).
This is an independent C# implementation; these undocumented interfaces can change.
Intel, newer tiers and VMs remain unavailable until their semantics are validated.

Validation: 146 Mac tests, three release-workflow tests, zero build warnings,
native resource and launchd smoke passed. The M2 Pro returned varying estimates
of 1.407, 1.674 and 1.607 GHz after the initial baseline. Tests cover weighting,
channel reordering, unknown/missing/duplicate cores, layout mismatch, no activity,
counter rollback, invalid units and malformed/nonmonotonic frequency tables.

## Hardware monitoring slice 2 — GPU

Added device-wide IOAccelerator utilization, GPU identity/name and driver-reported
shared memory in use. The first adapter by registry identity is selected stably;
multiple adapters are not summed and tiler/renderer counters are not substituted
for missing device utilization. Unknown, nonfinite or out-of-range readings stay
unavailable; no dedicated VRAM capacity or per-process GPU attribution is inferred.
The implementation reads only the relevant native properties and releases handles.

GPU now has a gauge, visibility checkbox, Focus choice, 0–100% chart series,
source-aware two-minute peak and live details in full and compact views. Existing
series bits retain their meanings, and prior visibility selections remain intact.
New preferences enable all five metrics. ResourceSample already supports these
fields, so CSV uses the existing portable schema. Mac-specific restart history
was extended and verified in slice 3 below. Palette
contrast checks cover the new fifth color. The preview includes the GPU style.

Validation: 148 Mac tests and three release-workflow tests pass, zero build
warnings, native resource/launchd smoke and themed renders. The M2 Pro reported
4%, 2%, 19%, 7% device utilization alongside changing CPU clock estimates. Tests
cover missing/invalid/known-zero utilization, adapter changes, unavailable recovery,
percent scaling and five-card alignment at supported sizes. An obsolete four-column
resize rule was removed after the alignment regression test caught row wrapping.

## Hardware monitoring slice 3 — configurable disks and hardware history

Monitoring settings now select a primary whole disk device (or the existing
aggregate) and an optional second device. Disk 2 adds a gauge, visibility toggle,
Focus choice and independent throughput series in full/compact views. Selecting
the same explicit device twice is rejected. Aggregates include the second disk;
this overlap is explained in Settings. Disk images are explicitly named in the
choices; APFS volumes and partitions are not separate choices.

Discovery reads each block driver once, then finds its whole-media BSD name,
model/name, capacity and GPT identity. GPT UUID selections survive renumbering;
unidentified media use a boot-scoped registry identity (a session token if boot
identity is unavailable). Rate baselines additionally include the native registry
entry, so reconnection or replacement cannot inherit counters. Duplicate GPT IDs
are ambiguous and cannot resolve to a selected device. Unplugged choices stay
selected and unavailable. Resets, missing reads, source switches and wake gaps
require fresh baselines. The aggregate is unavailable when any driver's counters
cannot be read. No disk writes, mounting, helper or elevation are performed.

Primary and secondary rates now occupy their corresponding ResourceSample fields.
Primary device capacity is distinct from filesystem free space; the latter remains
live metadata for Info, and is not attributed to an unrelated physical disk in
CSV. Legacy history's aggregate-in-secondary layout remains readable as primary
Disk and is never presented as a new Disk 2.

Native restart checks exposed that MacMon uses its own history serializer rather
than MonCore's Windows serializer. History format 2 adds CPU clock, GPU identity,
utilization/shared memory, primary disk rates and second-device capacity. Format 1
continues to load, without inventing readings that it did not store. Invalid or
future formats retain existing preservation/size limits. Tests include a manually
encoded format-1 fixture and a complete hardware round trip. The native check also
verified Disk 2 selection and Focus restoration after a clean restart.

Validation: 154 Mac tests, three release-workflow tests, zero build warnings,
native resource/launchd smoke and both-theme renders pass. Independent disk tests
cover counter resets, reattachment, reused BSD names, duplicate IDs, missing
selections, switching aggregate/device scope, disconnected settings and duplicate
selection validation. Full and compact layouts cover five/six readouts at minimum
and normal widths, all seven gauge styles, themes and palettes. Six-card minimum
width tests caught numeric overflow in Left Bar; readout and unit sizes now fit
the available width. The collector benchmark observed 411 processes at 6.51ms
median / 6.92ms CPU and 1,050,105 allocated bytes per capture (collector only).
Native smoke exercised disk0 as Disk 2 alongside the aggregate and changing CPU/
GPU readings. Distinct-device and disconnect cases use fixtures; no physical
unplug was performed. Final package/native history confirmation is recorded below.

Final 0.10.0/build 12 package verification: rebuilt from 39a0abc after a clean
quit, passed ad-hoc strict signing and packaged resource/launchd smoke. Native
settings selection of disk0 was confirmed before saving; Disk 2 reported live
SSD throughput, GPU Focus enabled its series, and the six-gauge compact view
rendered correctly. A clean restart retained the disk choice and Focus mode.
The format-2 native history file and restored capture contained GPU 61.0% and
primary/secondary disk 424.0 KiB/s, confirming the hardware persistence fix.
CPU clock estimates continued live around 2.8–3.0 GHz; GPU showed 56–64% during
native UI interaction. These are observations on this M2 Pro, not cross-hardware
validation or a calibrated hardware-frequency measurement.

The test's Disk 2 selection was returned to Off to avoid duplicating the existing
aggregate, and original preferences were verified after a clean quit: Dark/High
contrast/Bowl, Usage tab, Focus CPU, 30m, original series mask 15, 884×990 full
size, compact width 1000, ratio 1.92 and always-on-top off. The final package is
left open in Live mode, showing a 2.84 GHz estimate and 58% GPU at the last check.
ZIP integrity and SHA-256 verification passed for
`MacMon-0.10.0-osx-arm64-dev.zip`:
`a36265235145b6839c102de8d9361c36c74323a7a1259271de57c2a94e644e38`.

## Settings parity slice 1 — appearance and navigation

Settings uses vector icons for General, Appearance, Monitoring and Automatic
captures. Appearance follows WinMon's vertical selector order and removes its
extra prose. The 12 named WinMon finishes join System/Light/Dark; the 19 palette
choices show six resource-color swatches. Themes select their paired palette
while the previous palette is still the prior theme's default; custom choices
remain intact. “Use theme palette” explicitly restores that pairing.

WinMon's MIT-licensed catalog is adapted to Avalonia solid surfaces. Windows-only
Mica/Acrylic and grain are not claimed on macOS. Plot, chrome, card, text and gauge
track colors update with the finish, including preview and reverting to standard
themes. Color adjustment preserves 4.5:1 readout and 3:1 stroke contrast on the
actual surfaces. Old “High contrast” preferences migrate to the matching inclusive
palette. Reference sources are recorded under dependencies/winmon-ui.

Validation: 156 Mac tests plus three release-workflow tests pass, zero build
warnings. Added checks cover every finish/palette combination and following or
preserving custom palettes when themes change.


## Settings parity — General, Monitoring, Automatic Capture and localization

MacMon 0.11.0/build 13 adds English/Spanish UI resources with live label updates
on Save. Canonical theme, palette, metric and preference IDs remain unchanged.
Unsupported system languages fall back to English; diagnostic reports retain
invariant English labels for comparison. Some dynamic diagnostic prose still
uses English. Language selection is a draft until Save, like other settings.

General reflects SMAppService.mainApp's authoritative login status, including
approval-required state, and links to Login Items. An optional Carbon registered
hotkey shows/restores MacMon without Accessibility or Input Monitoring permission.
It defaults to Off and releases its registration on exit. Startup can use the
last view, full view or compact view. The signed bundle includes a small Swift
library built with the macOS 13 deployment target; local development needs the
Xcode command-line tools. An unpackaged run leaves native-only controls unavailable.

Monitoring groups history, disk and network controls and makes restored-history
versus fresh-session Usage behavior explicit. Automatic Capture uses a rule table
with separate units, including device-wide GPU, cooldown, a native report-folder
picker and optional local notifications. Permission is requested only when
notifications are newly enabled and saved. Alerts follow a successful report
write. Old report paths remain valid after a folder change; each folder retains
only its newest 200 owned reports. User-selected folders must be writable; write
failures remain visible in the saved-reports list.

Native settings apply only on Save. Shortcut conflicts or notification denial
leave the draft open without persisting it. A failed atomic preference write
rolls back changed login/shortcut registrations and leaves the old preferences
active. Granting OS notification permission is independent of preference saving.
Tests use injected native services to cover these paths without altering login
items or requesting notification permission on the developer's Mac.


Packaged 0.11.0/build 13 verification on M2 Pro: the signed Swift dylib is
included and native login status reads Off with the packaged-only controls
available. Temporarily saving ⌃⌥M, minimizing MacMon and invoking it from Finder
restored the app. Spanish settings navigation, selectors, palette swatches and
all four sections were inspected; existing main-window labels update on Save.
The compact startup choice survived a clean restart. The native folder picker
opened with a translated title and was cancelled without changing the folder.
Automatic Capture numeric fields display their values without cramped spinner
buttons; typing, arrow keys and wheel stepping remain available.

Login registration and notification permission were not changed on this Mac;
these opt-in paths are covered through injected services, while OS approval
and actual notification delivery remain to be checked after the user opts in.
Original live preferences were verified after a clean quit: Dark/Bowl, Processes,
Focus CPU, all five series visible, 30m, 884×990, compact width 1000, ratio 1.92,
always-on-top off, aggregate primary disk and no second disk. CPU capture remains
enabled at 90% for 10s with 60s cooldown, as found at the start of this task.
Language is System, startup Last and shortcut Off. The old High contrast name
migrates to its canonical inclusive palette; GPU capture defaults to disabled.
No capture notifications or custom folder are enabled.

Ad-hoc strict signing, packaged resource/launchd smoke, ZIP integrity and SHA-256
verification pass. Artifact: `MacMon-0.11.0-osx-arm64-dev.zip`, SHA-256:
`3cb439d7ef5a1f42c52082e164cd304c74de6dd58cdb21a22e1692076f10ad75`.


Final regression validation: 163 Mac tests and three release-workflow tests pass,
with zero build warnings/errors. New checks cover permission denial/grant,
shortcut conflicts, rollback after failed persistence, language draft/Save and
binding lifetime across collection, Spanish minimum-size layout and readable
numeric editors, GPU trigger gaps and hardware fields in capture reports.


## Button icons and vertical alignment — 0.11.1/build 14

Shared button styling centers content vertically for actions, toggles and chips.
A vector-icon caption template decorates string content while retaining the
original caption bindings and accessible names. It also preserves existing
control-based title captions. Save/Cancel, folder actions, reset/default, copy,
export, process actions, chart controls, grouping/time chips and sortable table
headers all have icons. Icon strokes inherit the caption foreground; row pins
use outline/filled geometry to preserve their state cue. Compact header icons
and ellipsis keep narrow columns bounded.

Validation: 164 Mac regression tests and three release-workflow tests pass,
zero build warnings. The final control-content compatibility fix passes the
focused alignment test and native package inspection. Alignment checks cover
ordinary/disabled buttons, toggle/checked chips and existing title content,
including live English/Spanish changes and dynamic captions. Native inspection
confirmed the title bar, table headers, Settings and capture-folder actions.
Strict ad-hoc signing, packaged resource/launchd smoke and ZIP integrity/checksum
verification pass. The app is left open in Live mode with the existing settings.
Artifact: `MacMon-0.11.1-osx-arm64-dev.zip`, SHA-256:
`04e1e7af39ec6016a1b144a697f8473724821e01c31d74a9ebded275c5fca379`.


## Compact ranking dropdowns — 0.11.2/build 15

Processes, Jobs and Usage use 54px Top selectors and 96px sort-by selectors,
with reduced horizontal padding. ComboBox selected content and ComboBoxItem
content align vertically in the center across the app. Native inspection
confirmed all three table headers; the Processes toolbar fits one line at the
existing 884px window width. Returned to Processes/Live after inspection.

Validation: 15 table/shell regression checks pass, zero build warnings/errors.
Packaged resource/launchd smoke, strict signing and ZIP/checksum verification
pass. Artifact: `MacMon-0.11.2-osx-arm64-dev.zip`, SHA-256: `4cdee8333579aff5acc35148d6484adc1a37a84c2ecbe9db4bc109ad0396f01a`.


## Text-box input alignment — 0.11.3/build 16

The shared TextBox style bottom-aligns content within its existing padding.
Native inspection confirmed typed search text and the capture-folder field.
The temporary search was cleared and Settings cancelled; the app remains open
in Processes/Live. Twelve table/settings layout checks pass with zero build
warnings/errors. Packaged resource/launchd smoke, strict signing and ZIP/checksum
verification pass. Artifact: `MacMon-0.11.3-osx-arm64-dev.zip`, SHA-256:
`0a88fc597fcfcf47bcb574d51fe26dc1a81fe2e308afadc2bf743d1daa9b9f7d`.


## WinMon chart Y-axis labels — 0.11.4/build 17

Overlay and the main Focus plot show five Y-axis ticks at normal dashboard
sizes; short previews reduce tick density. CPU, memory and GPU use percentages.
Network uses WinMon's three-significant-digit bit-rate formatting and 1-2-5
scale rounding with a 1 Mbps floor, based on visible MacMon download readings.
Disk and Disk 2 retain KiB/s/MiB/s/GiB/s throughput axes because macOS active-time
utilization is unavailable. Mixed overlays identify their independent rate
maxima inside the plot.

Small multiples and Heatmap show each resource name and its maximum, matching
WinMon's two-line scale cue. Compact Focus lanes show names only. A measured,
right-aligned label column is shared across all lanes and the large Focus plot.
Rendering, hover, capture markers and click selection use the same inset plot
rectangles. Text shaping uses a bounded cache of 64 labels per chart.

Validation: 166 Mac regression tests and three release-workflow tests pass,
zero build warnings/errors. The final network rounding refinement also passes
16 targeted chart/GPU/disk checks. Added coverage verifies tick units/precision,
rounding thresholds, common plot alignment, and that clicks in the axis margin
do not capture samples. Existing chart tests continue to exercise gap rendering,
all layouts, marker hits, hover and keyboard/click selection.

Native package inspection covered Overlay, Small multiples, Heatmap, CPU/Memory/
GPU Focus, Disk throughput ticks and final Network ticks of 20/15/10/5 Mbps and
0 Kbps. CPU Focus was restored and a clean quit confirmed no preference changes.
Strict ad-hoc signing, packaged resource/launchd smoke, ZIP integrity and checksum
verification pass. Artifact: `MacMon-0.11.4-osx-arm64-dev.zip`, SHA-256:
`54622978f9b3b5b69a34d0729ab01430ce8aeea70fc8d232e59b0a444ee5190a`.


## System chart header — 0.11.5/build 18

A vertically centered System label precedes the chart selector, matching WinMon.
It uses the existing English/Spanish resource (Sistema). Four shell layout
checks pass with zero build warnings/errors; native inspection confirms the
label and selector fit the existing header. Packaged signing, resource/launchd
smoke and ZIP/checksum verification pass. The app remains open in CPU Focus/Live.
Artifact: `MacMon-0.11.5-osx-arm64-dev.zip`, SHA-256: `85758776b5347b9c2611cc3615ad007912f4f98f4855758d62b9367c70619bb2`.


## Gauge bar wording and order — 0.11.6/build 19

Full and compact gauge bars follow WinMon: CPU, Memory, Disk, optional Disk 2,
Network, GPU. Separators follow the new order. Internal resource bindings retain
their metric identities. CPU speed omits the est. suffix, memory shows a shared
GiB unit (for example 10.4 / 16.0 GiB), and disk detail text omits combined.
CPU tooltip details still explain requested-state clock estimation. Appearance
preview order and disk wording follow the same conventions.

Seven shell/compact state and layout checks pass with zero build warnings.
Native inspection confirms order and wording in full and compact views; returned
to full Live mode. Packaged signing, resource/launchd smoke and ZIP/checksum
verification pass. Artifact: `MacMon-0.11.6-osx-arm64-dev.zip`, SHA-256:
`44ac97fabfe674d92be3764605173c3fcda0cd2feef6d88a2094f158d34a4051`.


## Text-only time and grouping chips — 0.11.7/build 20

Time-range and Individual/Grouped chips use plain captions, preserving centered
text and selected-state styling. Other action buttons retain their icons.
Five button/shell layout checks pass with zero build warnings; the alignment
check covers both chip types in English/Spanish and checks their absence of
icons. Native package inspection confirms the text-only chips. Signing,
resource/launchd smoke and ZIP/checksum verification pass. The app is left open
in Live mode. Artifact: `MacMon-0.11.7-osx-arm64-dev.zip`, SHA-256: `181e5b203507a6e44f2c55bb58042bea9bade63ffc74866051097f8630890a92`.


## Estimated disk I/O activity — 0.12.0/build 21

The user selected estimated I/O activity for the disk main number. Primary and
optional second-disk gauges now show a 0–100% estimate, retaining summed read/write
throughput below. Charts retain their throughput data and scales. The estimate
uses the change in IOBlockStorageDriver Total Time (Read) and Total Time (Write),
in nanoseconds, divided by elapsed time and capped at 100%. Concurrent operations
and multiple drivers overlap, so this is a load estimate rather than Windows
active-time utilization. All-driver mode sums timings across every driver; if
any driver lacks timing data, the aggregate estimate remains unavailable.

Counter availability, source identity, resets and gaps govern baselines. Zero
throughput alone never creates a percentage; supported timing counters can
report true idle zero. Timing totals that remain entirely zero are treated as
unsupported. Two-minute gauge peaks use percentage units and reset with sources.
Tooltips, Monitoring's explanation and report text describe the estimate; Spanish
labels are included. CSV resource columns retain their portable names
`disk_active_percent` and `secondary_disk_active_percent`, with these Mac semantics.

Apple documents the [read-time counter](https://developer.apple.com/documentation/iokit/kioblockstoragedriverstatisticstotalreadtimekey)
in nanoseconds; its [driver implementation](https://github.com/apple-oss-distributions/IOStorageFamily/blob/main/IOBlockStorageDriver.cpp#L516)
accumulates operation durations. The capped percentage formula is MacMon's
interpretation, not a native busy-time percentage supplied by Apple.

Mac history format 3 adds both estimates and continues reading formats 1 and 2;
old histories retain unavailable estimates. Tests cover both older formats and
hardware/percentage round trips, partial timing availability and overflow,
reset/source/gap baselines, zero and capped load, gauge units, and separation from
throughput charts. All 169 Mac tests and three release-workflow tests pass,
zero build warnings/errors. Native smoke measured both aggregate and selected
physical-disk estimates. UI inspection showed 7.4% over 38.6 MiB/s in full view
and 0.5% over 2.7 MiB/s in compact view on this M2 Pro; these are observations,
not calibrated busy-time measurements. Returned to full Live mode. A clean quit
confirmed native history format 3. Strict ad-hoc signing, packaged resource/
launchd smoke, ZIP integrity and checksum verification pass.

Artifact: `MacMon-0.12.0-osx-arm64-dev.zip`, SHA-256:
`73e8ef940f06e7e365fbf54123955030a256e6f1ca1c08be06211a432cfc2849`.


## Appearance dropdown crash — 0.12.1/build 22

Reproduced the reported Settings / Appearance crash in both the packaged
0.12.0 app and a rendered headless regression. Changing a palette while its
dropdown was open replaced its item template. Avalonia cleared/recycled realized
items, called the template with null, and `PalettePreview` passed that null into
`UiText.Bind`, throwing an unhandled `ArgumentNullException` (`key`). Captured
packaged stderr confirms the same stack as the failing regression.

All eight settings item templates now return no control for a transient null
item; real selections and localized labels are unchanged. The regression opens
the actual dropdown popups and repeatedly changes every theme, palette and gauge
style in one visible Settings window, renders each gauge style, and exercises
Use theme palette. It failed before the fix and passes afterward.

Validation: all 170 Mac tests pass (the exhaustive compact rendering matrix
accounts for most of the 4.88-minute run), plus all three release-workflow tests;
Release build has zero warnings/errors. Native 0.12.1 verification repeated the
formerly crashing open-popup palette selection successfully, then changed theme
and gauge style and used the theme-palette reset. Canceled the draft to preserve
the user's saved appearance. Packaged native collector/launchd smoke, strict
ad-hoc signature verification, ZIP integrity and SHA-256 verification pass.

Artifact: `MacMon-0.12.1-osx-arm64-dev.zip`, SHA-256:
`0a734705c0276b21d8ea091828de330fe37165114c4171531828bb810827c5de`.


## WinMon dialog and layout parity — 0.13.0/build 23

Info now uses a dedicated window with labeled System, Processor and memory,
Disk and Network sections, selectable values, Refresh and Copy actions. Full
and compact Export open the same modal data/time-range chooser, followed by
the native CSV save picker. Usage exports remain whole-session; history exports
can select all retained samples or the current chart range, independent of table
filters. Cancel performs no export.

Settings pairs field labels with their controls horizontally, including the
capture folder. Every theme change now applies its associated default palette;
manual palette changes remain possible afterward. All null-safe item-template
handling from 0.12.1 is preserved. English and Spanish labels cover new dialogs.

Charts draw opaque filled areas between consecutive valid points without
bridging source changes, unavailable values or time gaps. Fill and trace use
one geometry each per series rather than per-point geometry objects. Heatmaps
retain intensity shading. Axis labels render above fills; narrow preview charts
use fewer X-axis labels to avoid overlap.

Tab summaries align right. Processes shows Processes / observed Threads /
Handles unavailable, with the Mac limitation and displayed-row count in its
tooltip. Process pins move to the first column. Table lists reserve a fixed
12px scrollbar gutter, rows remove container borders, and numeric sort headers
stretch/right-align against the same row column definitions. Rendered tests
check header/cell right edges within one pixel at supported widths in both
themes, plus the left-side pin position.

Native verification on the M2 Pro covered Info refresh/formatting, full and
compact Export dialogs, Usage range hiding, actual retained-process CSV export
(19 columns, 134,177 rows in a temporary local file), custom Neon palette changing
to Evergreen Instrument's Warm Earth Tones default, and process/jobs/usage
columns and right-side summaries. Canceled the appearance draft to preserve
saved Midnight Ink / Neon preferences; returned to full Processes view.

Validation: `bash tools/verify.sh --smoke` passes: 172 Mac tests, three
release-workflow tests, zero build warnings/errors, native collector and launchd
smoke. Native UI inspection and the local CSV write pass. Strict ad-hoc signing,
ZIP integrity and SHA-256 verification pass. Native diagnostic output is empty.
Artifact: `MacMon-0.13.0-osx-arm64-dev.zip`, SHA-256:
`6801ea2938ee227c3459c70300645d16d962771a0b30110bc9195d917511ce0e`.


## Appearance refinements — 0.13.1/build 24

A full-client-width 44px chrome background now sits behind both title layouts,
covering their outer padding and native traffic-light inset. Midnight is verified
edge to edge on macOS. Theme labels use WinMon's Midnight / Evergreen / Frost /
Sapphire names. Palette labels use High-Contrast / Sophisticated / Vibrant /
Earth Tones; English and Spanish gauge, theme and palette names match the WinMon
resource catalog (including Bowl = Cuenco in Spanish). Saved IDs are unchanged.
The Auto title action has plain text, and Processes shows only Processes/Threads.

The user clarified that chart areas should match WinMon's translucent fill:
14% for focus/small multiples, 8% for overlay. Heatmap intensity uses WinMon's
8–15.5% opacity. Traces, capture markers and labels retain their full contrast.

Selection action bars now share a framed header surface with an accent strip,
16px selection name, detail, and right-aligned 28px action buttons with dividers.
A shared measured layout moves actions below the identity when less than 240px
would remain for its text, including when selection actions become visible.
Collapse controls preserve the identity and remain available to reopen actions.
Process More contains Pin and Reveal; Properties, Copy and End remain in the
bar. Usage retains Properties/Copy/Reveal. Jobs retains Properties/Copy/Refresh
and remains read only. Process and Usage show the selected executable's icon.

Regression tests cover all theme title backgrounds in full/compact layouts,
responsive actions on resize and visibility changes, exact display names and
unchanged saved IDs in English/Spanish. Native checks covered Midnight chrome,
translucent overlay, plain Auto, Process/Threads summary, selected process/job/
usage bars, process menu pin action (restored afterward), collapse/reopen, and
Settings' Midnight display label. Appearance preferences are preserved.

Validation: full verification passes all 175 Mac tests and three release-workflow
tests, with zero build warnings/errors and native collector/launchd smoke. The
final neutral collapse-control template additionally passes all 18 targeted
action-bar/table/shell/button UI tests and native visual inspection. Strict
ad-hoc signing, ZIP integrity and SHA-256 checks pass; captured native stderr
is empty. MacMon is left open in full Processes view with Midnight/Neon retained.
Artifact: `MacMon-0.13.1-osx-arm64-dev.zip`, SHA-256:
`505699e5a2869f081efd85facc48e81abe0125bc031fecc8e0a6a5db0fc748a5`.


## Matching WinMon button icons — 0.13.2/build 25

`ButtonIcon` adapts all 20 vectors from WinMon's ButtonIcon catalog at
`b5c60e43b5cdc06b89855c0010c40f35de69d896`, plus its three Settings navigation
shapes. Source provenance and the retained MIT license are documented under
`dependencies/winmon-ui`. Explicit attached icon kinds in XAML replace control-
name guessing and the generic fallback icon. Shared 16px icon boxes, rounded
caps/joins, 1.5px strokes and 6px caption gaps follow WinMon; row pins use its
1.3px stroke and separate outline/filled vectors. The catalog caches geometries.

Full/compact title actions now use Download, Compact/Expand and AlwaysOnTop.
Capture combines the exact frame with the filled 3px center dot; Live uses Start.
More uses an ellipsis; End process uses Cancel. Export's dialog uses Save.
Refresh/default/reset use WinMon's circular Live arrow, and Properties/Copy/
Folder/Save/Cancel use the shared shapes. Action-bar chevrons bind vector data to
expanded state instead of rendering font glyphs. Settings navigation matches
WinMon's slider, monitor, heartbeat and inverted-triangle icons.

Auto, all time chips and Individual/Grouped retain text-only templates. Sort
headers show their direction marker without an extra permanent two-way icon.
Actual rendered-shell tests assert semantic mappings, geometry identity, rounded
strokes, icon sizes, Capture's filled dot, text-only exclusions and changing
chevrons. A pin regression verifies the filled/outline shapes on content changes.

Validation: full `tools/verify.sh --smoke`, release-workflow tests, packaged
collector/launchd smoke, native full/compact/dialog/settings visual checks,
strict signing, ZIP integrity and checksum checks pass. The app is left open in
full Processes view with saved appearance preserved; native stderr is empty.
Artifact: `MacMon-0.13.2-osx-arm64-dev.zip`, SHA-256:
`363ef200ec239bdef1fb7b91830dd475629d8e8cbacfc001e7a556ad3c5c0338`.


## Consistent input alignment — 0.13.3/build 26

Single-line text boxes now center both entered text and placeholders, matching
dropdown selections. The previous bottom alignment placed search text four
pixels below dropdown text in 28px toolbar controls. Numeric fields use the same
12px font, symmetric padding and centered alignment. Multi-line details stay
top-aligned for reading. Dropdowns already center their selected text correctly,
including ranking choices and the palette's label and color swatches.

Rendered layout regressions measure actual selected labels, TextPresenters and
placeholders against their control centers at 28/32/40px heights in light/dark
themes, and across every Settings section in English and Spanish.

Validation: all 179 Mac tests and three release-workflow tests pass, with zero
build warnings/errors and native collector/launchd smoke checks. Native visual
checks cover Jobs search placeholders/entered text, Appearance dropdowns, numeric
capture fields and the read-only save location. The existing icon test explicitly
selects Processes so a saved Jobs/Usage tab cannot hide the buttons it inspects.
Strict signing, ZIP integrity and checksum checks pass; native stderr is empty.
The updated app is open with saved appearance and tab preferences preserved.
Artifact: `MacMon-0.13.3-osx-arm64-dev.zip`, SHA-256:
`c88899946d323b8be4f62b0c0d279a682521cac66df431452b9560402205c667`.


## Expanding table searches and row units — 0.13.4/build 27

Processes, Jobs and Usage use a shared responsive toolbar: ranking choices on the
left, search filling the remaining width, and filters/grouping/actions anchored
to the right. When all three cannot fit with a 140px search field, ranking choices
move to the first row while search and right-hand controls share the second.
English/Spanish resize regressions check all tabs at 800/1100/1400px and back.

Disk rate headers now read Disk, with MiB/s included in every available process
and job value. Usage's I/O column and copied report include MiB in the values.
Unavailable observations remain a dash. Running jobs display Running without the
parenthetical; freshness, exact-lifetime matching and read-only behavior remain.

Validation: all 180 Mac tests and three release-workflow tests pass, with zero
build warnings/errors and native collector/launchd smoke checks. Native visual
checks cover all three toolbars, right-anchored trailing controls, unit-bearing
cells and plain Running status. Strict signing, ZIP integrity and SHA-256 checks
pass; native stderr is empty. MacMon is left open on its original Jobs tab with
saved appearance preserved.
Artifact: `MacMon-0.13.4-osx-arm64-dev.zip`, SHA-256:
`8735701fc876776281a4c3cb8a9dc643ec557d29781ced0ec72d47ed9488caa3`.


## Adaptive table units — 0.13.5/build 28

Process/job resident memory and disk I/O rates, plus Usage disk totals and copied
reports, choose binary units per value: B, KiB, MiB, GiB, TiB, PiB and EiB.
Rates retain /s. Memory uses one decimal and scaled I/O uses two; byte values
use whole numbers. Zero is shown as 0 B (or 0 B/s), while missing, stale or invalid
readings remain unavailable. Rounded values promote to the next unit instead
of showing 1024 of the smaller unit. Sorting and monitoring still use raw values.
Tests cover scale thresholds, rounding, English/Spanish decimal formatting,
matched process/job rows, unavailable readings, Usage totals and copied reports.

Validation: all 189 Mac tests and three release-workflow tests pass, with zero
build warnings/errors and collector/launchd smoke checks. Native checks cover
Processes, Jobs and Usage, including mixed zero/scaled rates and totals. Strict
signing, ZIP integrity and checksum checks pass; native stderr is empty. The
updated app is open with saved appearance preserved.
Artifact: `MacMon-0.13.5-osx-arm64-dev.zip`, SHA-256:
`0bbb8b50f5dc49e9f21ad8df88d49f020952756095b5078f1792a994d6300aa6`.


## Consistent decimal precision and simpler Appearance — 0.13.6/build 29

Measured values use one decimal place throughout the UI: adaptive table units
(including bytes and zero), CPU GHz, chart axis labels, details, human-readable
capture reports and numeric settings inputs. Counts and time-of-day/duration
clocks retain their integer/clock formats; raw CSV retains source precision.
Appearance removes Use theme palette and its handler. The palette dropdown now
shares one centered row with its label, and changing themes continues to select
the matching default palette. Tests verify automatic theme/palette selection,
the removed action, one-decimal input rendering and numeric formats in both
languages, including chart labels and adaptive-unit rounding.

Validation: all 189 Mac tests and three release-workflow tests pass, with zero
build warnings/errors and native collector/launchd smoke checks. The final
preview-text correction also passes all 10 Settings tests and seven input/shell/
toolbar layout tests. Native checks cover one-decimal gauges, chart axes, tables,
numeric capture settings and Appearance without the reset button. Strict signing,
ZIP integrity and checksum checks pass; native stderr is empty. MacMon is left
open on Settings → Appearance with saved preferences preserved.
Artifact: `MacMon-0.13.6-osx-arm64-dev.zip`, SHA-256:
`5b655b228e37185eb5a3c062fef3c88c8385ba9755f24d99167801d85002eba5`.


## Full-width headers and collapsed actions — 0.13.7/build 30

Chart and tab-toolbar background bands extend to both window edges, preserving
the existing control insets. Settings dropdowns are left-aligned and limited to
half the settings content panel width as the window resizes; the shortcut field
keeps a natural width beside its Default action within the same limit. Palette
labels now flex and trim beside their color swatches instead of reserving 145px.

Collapsed process/job/usage action bars hide secondary details and shrink to a
single 32px identity row with a small icon and the expand control. Expanding
restores the details and responsive action layout. Hidden action panels no
longer retain a second layout row. Rendered regressions measure edge-to-edge
header bounds, collapsed/expanded heights and dropdown limits at narrow/wide
sizes and in English/Spanish.

The Fluent tab template and Jobs UserControl normally clip their content. The
selected-content wrapper is un-clipped after loading, alongside DataTabs and the
Jobs wrapper; individual table scroll viewers retain their clipping. Regression
frames explicitly sample both window-edge pixels, catching cases where header
bounds are full width but an ancestor still prevents background painting.

Validation: all 191 Mac tests and three release-workflow tests pass, with zero
build warnings/errors and native collector/launchd smoke checks. Native checks
cover the final full-width chart/tab bands, half-panel Appearance selectors,
Processes/Jobs collapsed bars and a selected Usage app with its 16px icon.
Strict signing, ZIP integrity and checksum checks pass; native stderr is empty.
MacMon is open on Jobs with its action bar collapsed for review. Saved appearance
and the process-bar preference are preserved.
Artifact: `MacMon-0.13.7-osx-arm64-dev.zip`, SHA-256:
`1c3f1b9b110e382e66621cee700e6ef5f99fd76f747237c32838c324b5f5859d`.


## Parity slice 1: chart toolbar — 0.13.8/build 31

Auto sits 6px after the 120px chart selector. Live/Capture stay centered and range
chips remain right-aligned. Auto remains text-only and always accessible as the
capture-settings entry point. Its caption includes the available capture count;
its tooltip and accessible name include enabled/disabled status and the count.
Status refreshes after loading reports, adding captures, report writes, settings
and language changes. The chart selector tooltip retains its full choice label.
English/Spanish rendered tests cover counts 0, 2 and 200 at 800/1000px, enabled
and disabled, alongside the actual flyout input regression.

Validation: all 192 Mac tests, three release-workflow tests and collector/launchd
smoke checks pass with no build warnings/errors. The packaged native app shows
Auto 1 beside the selector and exposes enabled status/count through accessibility.
Strict signing and ZIP integrity pass; native stderr is empty.


## Parity slice 2: gauge context and tooltips — 0.13.9/build 32

Arc gauges show localized two-minute Peak percentages, falling back to the
percentage alone below 155px. Network keeps a short one-decimal M/G scale label
with its full unit in the tooltip/accessibility text, using the chart's 1–2–5
bit-rate scale and 1 Mbps floor. Bars/None and unavailable readings hide corner
labels. Full/compact cards use balanced horizontal insets and corner labels sit
12px from each tile's right edge. Titles can trim without overlapping corners.

Gauge tooltips previously fixed their content to 340px inside Fluent's 320px
ToolTip (302px content area), producing a negative content origin and clipping.
The detail view now has a maximum width instead, with wrapping titles/status,
so long values and definitions fit the popup. Tests inspect actual popup
geometry and horizontal scroll extents at both horizontal/vertical window
edges; peak regressions cover both languages, widths, full/compact and styles.

Validation: all 199 Mac tests, three release-workflow tests and collector/launchd
smoke checks pass, with zero build warnings/errors. Actual tooltip-popup tests
confirm nonnegative content origins and no horizontal overflow with long values.
Native Full/Compact checks confirm peak corners, centered gauges and rounded
network scales. Signing and ZIP integrity pass; native stderr is empty.


## Parity slice 3: chart and tab readability — 0.13.10/build 33

Chart axis, resource, selected-reading and time labels use 12px text. Gutter
measurement includes every tick, including intermediate network ticks that can
be wider than the maximum label, in each chart mode and both languages.

Inactive data tabs adapt WinMon's Candy, Copper, Crystal and Slate colors and
use the finish's muted color elsewhere. Colors meet 4.5:1 contrast against both
header and window surfaces. Selected tabs keep their existing underline and
use the theme text color. Dynamic resources update when the appearance changes.
Regression tests cover actual tab selection/foreground across every theme and
12px gutter measurement across every chart mode in English and Spanish.

Validation: all 201 Mac tests, three release-workflow tests and collector/launchd
smoke checks pass with zero build warnings/errors. Rendered Candy, Copper,
Crystal and Slate views retain readable tabs and the selection underline.
Native 0.13.10 checks confirm larger chart labels; stderr is empty. Strict
signing, ZIP integrity and SHA-256 verification pass.

## Parity slice 4: table interactions — 0.13.11/build 34

All three table searches have accessible clear controls. Processes and Usage
have row menus for their existing actions; Jobs has Properties, Copy details
and Refresh only. Menu callbacks re-resolve the exact selected lifetime or
executable/job identity before acting, retaining historical and protected-target
restrictions and the existing termination confirmation.

Usage adds Show processes in the action bar and row menu. It returns to Live,
clears restrictive app/pin filters, and uses an explicit case-sensitive path:
query, applied before row limits. Clear search exits this filter. Jobs headers
sort in either direction, keep unavailable values last and persist direction.

Validation: 205 full-suite tests plus the added popup/row-targeting regression
pass (206 tests total), alongside three release checks and collector/launchd
smoke. Native 0.13.11 search clearing restores the inventory and keyboard focus;
Jobs exposes sortable headers. Actual headless popup geometry confirms the
read-only context menu opens for the requested row. Package signing passes.

## Parity slice 5: units and headings — 0.13.12/build 35

Memory retains binary KiB/MiB/GiB units. I/O rates and totals use adaptive decimal
KB/MB/GB units, consistently across Processes, Jobs, Usage, disk gauges, chart
labels and resource details. Values remain one decimal, including zero; missing
or invalid readings remain unavailable. Rate headers and ranking choices read
I/O, while disk resource names remain Disk / Disk 2. Usage details no longer
append a second, fixed unit after an already formatted value. CSV raw-byte
contracts remain stable. Tests cover boundaries, rounding promotion, Spanish
formatting, row totals/rates and unchanged binary memory.

Validation: all 206 tests, three release checks and collector/launchd smoke pass;
the Release build has zero warnings/errors. Unit assertions distinguish decimal
I/O from unchanged binary memory at matching byte values and verify invalid
readings, rounding and localized one-decimal output.

## Parity slice 6: shared action-bar state — 0.13.13/build 36

Changing any tab's collapse control updates Processes, Jobs and Usage together,
including chevrons and the existing single-row collapsed layout. A shared
ActionsHidden preference survives restart. Older settings inherit their saved
Processes choice; the legacy field stays synchronized for downgrade compatibility.
Settings changes preserve the live choice. Regressions exercise each tab's toggle,
legacy migration, serialization and Settings merge.

Validation: all 208 tests, three release checks and collector/launchd smoke pass,
with zero build warnings/errors. Native Jobs → Usage → Processes checks confirm
shared collapse and expansion, restored to the original expanded Jobs view.
The remaining main-window gauge-detail rate helper now delegates to the decimal
formatter; its focused unit regression passes after that cleanup.

## Parity slice 7: estimated disk capture rules — 0.13.14/build 37

Automatic Capture adds Disk and Disk 2 percent rules in WinMon's resource order.
They use MacMon's capped estimate from read/write operation times, explicitly
labeled as estimated I/O activity in Settings and reports. Existing preferences
migrate both rules to disabled. Disk 2 remains unavailable without a selected
second disk; absent timing counters and source-change baselines break runs.
The shared rule engine retains duration, cooldown and hysteresis behavior.
Markers attach to the appropriate primary/second disk chart lane; saved report
metadata accepts the additional metrics. Regression checks exercise missing/gap
readings, second-disk absence, peak provenance, cooldown/re-arm and Settings
serialization. Runtime reporting keeps the selected source names at the peak.

Validation: 211 full-suite tests, three release checks and collector/launchd
smoke pass with no build warnings/errors. Final rule ordering, Settings layouts
and report reloads pass 15 focused tests after the ordering/report refinements
(213 tests total). Synthetic peak reports retain their exact disk metric and
sample key after saving and reloading. Existing native disk baselines cover
source changes and missing operation counters.

## Parity slice 8: Usage attribution and Jobs depth — 0.13.15/build 38

Usage has an explicit Not attributed CPU time/share footer, aligned with the
table columns but outside selectable/ranked apps. Search, app-only and row-limit
filters do not hide this machine-wide session total. Copy Usage includes it;
I/O and process count remain unavailable for the unattributed row.

Jobs retains session-only inventory observations, bounded to 120 snapshots and
100,000 job references, collected only during ordinary visible-tab polling.
Capture resolves the last inventory at or before the selected monotonic sample
within 15 seconds; missing, expired or pre-session observations stay unavailable.
Captured process metrics join only that captured sample's exact lifetime. Live
sampling/polling can continue without changing the displayed capture; Refresh is
disabled in Capture mode. No inventory is persisted or reconstructed by PID.

Workers opens a read-only tree with per-process CPU, memory and I/O. Native
parent/child lifetime tokens must share the Unix domain and be ordered by start
time; reused parent PIDs, unknown domains, cycles and other loaded job roots are
excluded. Limits are 512 nodes / 16 levels below the root. Reparented workers cannot reliably be
attributed and are explicitly excluded. Job table totals remain direct-process
only. Properties/Copy details include this bounded tree. History, identity,
re-arm/filter behavior, and English/Spanish minimum-size dialog rendering have
focused regressions; screenshots confirm aligned cells and readable notes.

Validation: all 223 tests pass in a fresh full run against unchanged final
binaries, followed by three release-workflow tests and collector/launchd smoke.
The Release build has zero warnings/errors. The exhaustive compact matrix also
passes in an isolated host. Final focused regressions cover frozen captured
metrics/trails while live inventories change, dynamic search-clear localization
and worker-column alignment in English/Spanish at minimum size.

Native 0.13.15 checks confirm decimal disk/row rates, shared action-bar state,
exact executable navigation from Usage, the Not attributed footer, unavailable
pre-session job captures, retained current-session Jobs captures and a read-only
worker tree containing verified descendants. Disk rules appear in resource order
with both disabled by default; Settings was cancelled without changing rules.
The final app is open on live Jobs with temporary search filters cleared. Strict
ad-hoc signing, ZIP integrity and SHA-256 verification pass; native stderr is empty.

## Parity slice 9: chart toolbar and contextual export — 0.13.16/build 39

Auto follows Capture with an 8 DIP gap, independently of the centered Live/Capture
switch. The selector remains 120 DIPs and time chips stay right aligned. Narrow
English/Spanish layouts cover enabled/disabled Auto with up to 200 captures.
Export starts with Processes, Usage, or resource history according to the active
view (Jobs and Compact use resources); data and time choices remain independent.
The header-layout regression now drains pending layout after changing tabs before
looking for lazily created controls.

Validation: all 223 regressions pass (222 in the ordinary host and the exhaustive
compact appearance matrix in its own host); Release build has zero warnings/errors.

## Parity slice 10: retained selection and Usage drilldown — 0.13.17/build 40

Process actions resolve the selected lifetime/group independently of the ranked,
filtered ListBox. Search and Top limits can hide its row without clearing the
action identity. Missing observations and reused PIDs cannot enable termination;
historical actions remain read-only.

Usage clears restrictive filters and selects Grouped by executable identity.
Running apps open Live; exited apps use their exact retained LastActive SampleKey.
Missing, expired, case-mismatched or unrelated executable samples show a localized
notice without moving to another moment. Existing boot provenance and pin guards
remain in force. Regression tests cover these paths, including a hidden selection,
Top limits, PID reuse, live/exited navigation and expired captures.

Validation: three focused navigation tests and all 225 ordinary regressions pass
with zero build warnings/errors. The compact matrix passed unchanged in slice 9.

## Parity slice 11: interactive capture inspection — 0.13.18/build 41

Capture opens an interactive, themed flyout with Copy, Return to Live and Open
report when a matching saved file exists. Copy carries the displayed snapshot
text and keeps the card open; live sampling does not replace that text. Report
association uses both clocks and survives sample expiry; expired samples disable
Copy. Report generation is cached while inspecting the same sample. The Auto
menu also refuses to copy a different moment after its selected peak expires.
Hover remains a noninteractive tooltip.

Left/Right step samples, Home selects the oldest visible sample, and End/Escape
return to Live. Option+Left/Right navigate automatic captures, with wall-time
ordering across boot-clock domains and saved-report fallback for expired peaks.
Tab focuses card actions; navigation works from those buttons. Compact view,
Return to Live and chart detachment close the flyout. Auto, time chips and grouping
chips retain their text-only presentation.

Validation: 229 ordinary tests plus the exhaustive compact matrix pass, including
17 focused chart/card/navigation tests. Three release-workflow checks, packaged
collector/launchd smoke, strict ad-hoc signing, ZIP integrity and SHA-256 pass.
Native 0.13.18 checks confirm chart-click capture, keyboard Copy without leaving
Capture, Return to Live and End, contextual Processes/Usage export defaults and
live gauges during inspection. Headless tests cover both languages, exact report
targets, expiry, Option arrows and keyboard focus. Native stderr is empty.

Updater work appeared concurrently in the shared checkout during final checks.
Those changes are excluded from this slice; an isolated snapshot validates the
parity patch independently of the ongoing updater implementation.

## Parity behavior follow-up

Pinned process rows retain `ProcessPins.Resolve` order independently of ranking;
only unpinned rows are sorted. Settings follows a theme's paired palette while
Classic or the previous pair is selected, preserving custom choices. Colorblind
and High-Contrast palettes bind distinct resource trace patterns into attached
charts and the draft Settings preview.

Jobs resolves its action identity from the displayed inventory independently of
search, status and Top filters. Details and Workers revalidate that identity and
the displayed sample when invoked; a restarted host needs matching fresh readings.
Removed jobs and unavailable captured inventories disable actions.

Sparkle's close callback marks an update restart. After sampling stops, MacMon
writes a separate bounded history/Usage handoff, including counted process
lifetimes, even when ordinary restart history is off. The next launch claims it
once, requires the same boot within ten minutes, rebases last-active sample keys,
and restores accounting before live sampling. Invalid or incomplete handoffs fall
back to ordinary startup. Ordinary quits keep their existing history preference
and fresh Usage behavior; protected ordinary history files remain protected.

Verification: zero-warning Release build, 244 ordinary regressions, the isolated
exhaustive compact rendering matrix, and ten final focused parity regressions
(including two additional damaged-handoff cases) pass. All 13 release-tool checks
and native collector/launchd smokes pass. Colorblind and High-Contrast chart PNGs
were visually inspected. Actual signed two-version Sparkle installation still
requires the release credentials and native release validation.


## Hardware inventory parity slice

Info now reads an independent, on-demand inventory through
`MacHardwareInventoryReader` in the macOS adapter. A fixed `system_profiler -json
-detailLevel mini` request supplies whitelisted hardware, memory-device, graphics
and mounted-volume specifications. `sysctlbyname` supplies model/build, CPU counts,
processor fallback and installed bytes; existing block-driver discovery supplies
whole disks; .NET interfaces supply adapter type, state, reported link speed and
unicast addresses. Discovery does not change selected monitoring sources or run
on the sampler. Profiler output is bounded to two million characters, 16 JSON
levels and 256 devices per category, with a 15-second timeout and cancellation.
Serial numbers, platform UUIDs and volume UUIDs are not retained in the inventory.

Hardware/processor/memory summaries open expanded; detailed categories collapse.
Copy includes all categories regardless of expansion and records observation time.
Unavailable sources are explicit and do not discard readable CPU/RAM/disk/network
metadata. A failed refresh retains the last snapshot with a warning. Close cancels
discovery and suppresses late UI updates. English and Spanish labels wrap at the
existing 480 by 350 minimum. GPU memory is a reported specification, and no shared
RAM is presented as dedicated VRAM. APFS volume capacities/free space are not
summed; disk images are distinguished by their reported device names and scope.

`--hardware-smoke` reads native inventory without opening a window and prints
specification/count summaries. `tools/verify.sh --smoke` includes it. Native
validation on the M2 Pro finds the model/chip, 10 physical/logical cores, 16 GiB RAM,
one GPU, whole disks, mounted volumes and network adapters. Intel DIMM and multiple
GPU schemas have fixture coverage; native Intel validation remains outstanding.


## Localization completeness — English and Spanish

The explicit embedded `en.json` and `es.json` catalogs cover 597 keys. Dynamic
status messages, process/Usage properties, launchd state/details/worker trees,
resource explanations, capture reports and accessibility descriptions use
`UiText.Get`, `Format` or `Interpolate`. Interpolated templates retain numeric and
date format specifiers. Data identities, executable paths, units and OS diagnostic
text keep their original values. CSV column names/UTC numbers and capture ownership
markers/JSON metadata remain invariant. Saved report bodies remain snapshots in
the language used when they were written. Capture-card text caches invalidate on
language changes; bound ranking placeholders and chart help/choices refresh.

`tools/LocalizationAudit` uses the SDK's Roslyn assemblies without a NuGet package
to find literal/conditional/interpolated UI keys and XAML localization markup.
It checks source coverage, duplicate keys, catalog parity, nonempty translations
and exact format placeholders/specifiers. `tools/verify.sh` builds and runs it.
Negative tooling tests prove missing keys and changed placeholders fail the audit.
Runtime regressions cover reports, unchanged CSV bytes, metadata reload, language
switching and narrow Spanish dialogs. Native/process names are never translated
as labels. Additional WinMon languages remain a subsequent translation slice;
the exposed language IDs stay System, en and es.

## Jobs presentation performance — October 26, 2026

Release-mode subsystem profiling used `--collector-benchmark` and
`--presentation-benchmark` on this Apple Silicon Mac. The collector observed 472
processes at a median 6.78 ms/capture, 7.19 CPU ms/capture and 1,125,838 allocated
bytes/capture. Process presentation measured approximately 1.2–1.6 ms for
individual rows and 3.5 ms for grouped rows with 850 processes and 120 samples.
These paths were left unchanged in this pass.

Jobs history previously built a complete lifetime dictionary for every retained
observation even when a row limit or search hid most jobs. It now allocates trails
only for visible, verified lifetimes and fills them in one pass through the
observations. Jobs sharing a direct process reuse its values. Sparse selections
first check visible PIDs, then require exact lifetime equality before associating
a reading. Missing values, inserted sleep gaps, memory readings across explicit
gap samples, shared scaling and freshness requirements remain covered by tests.

The benchmark now also includes a top-20 selection and an unmatched search.
Using 600 jobs and 31 observations (seven batches of 20 refreshes after 20 warmups):

| Jobs scenario | Before ms/refresh | After ms/refresh | Before bytes/refresh | After bytes/refresh |
| --- | ---: | ---: | ---: | ---: |
| All 600 | 1.670 | 1.728 | 1,807,772 | 667,192 |
| Top 20 | 0.361 | 0.309 | 1,241,696 | 209,856 |
| No search matches | 0.321 | 0.090 | 1,204,224 | 173,264 |

Allocations fell by 63%, 83% and 86%, respectively. The full-list timing is
slightly higher; its benefit is reduced allocation, while sparse selections also
improve latency. Timing varies with JIT and desktop activity. These synthetic
measurements exclude Avalonia rendering and do not establish sustained whole-app
CPU usage or resident-memory reductions.


## Compact View rendering matrix — October 27, 2026

The exhaustive Compact View rendering test previously created a new window for
all 1,064 combinations inside one test case. That long silent case exceeded a
30-second test-run inactivity guard; earlier full-suite measurements recorded
that it accounted for most of a roughly five-minute run.

The matrix now reports 266 independent theme/palette/gauge-style cases. Each
case reuses one window across both widths (720 and 1000) and both second-disk
states, retaining every rendering, gauge-style, bounds and text-fit assertion.
A `finally` block closes the window and resets appearance even on assertion
failure. The isolated matrix passed in 8.4 seconds with the same 30-second
inactivity guard, without reducing the combinations or raising the timeout.

Full `bash tools/verify.sh --smoke` validation passed: 525 ordinary .NET tests
(including all 266 rendering cases), 15 release-tool tests, the localization
audit, and native collector, launchd and hardware smoke checks. The .NET suite
completed in 30 seconds; the Release build had zero warnings or errors. The
opt-in documentation gallery renderer remains excluded from ordinary runs.


## WinMon 4.0.6 parity stages 1–4 — November 10, 2026

MacMon 0.14.0/build 42 refreshes MonCore, separates chart display from retention,
updates gauge peaks, and adds logical-processor charts. `ChartConfiguration`
records resource masks, range, focus and control visibility independently per type.
Focus choices share a configuration. Switching snapshots the outgoing view;
Settings reset is deferred until Save. Malformed/null/duplicate entries normalize
without discarding valid settings. An unconfigured second disk retains its checked
state. The logical-processor view enables CPU and hides its unused resource legend.

`RetentionSeconds` defaults to 1800 for new preferences. Existing settings migrate
from their old HistoryRange, including the legacy two-minute retention; all four
retention choices remain available. Chart range changes no longer resize or evict
history. Ranges exceeding retention fall back to two minutes without erasing the
saved longer chart choice. Ordinary restart and update handoff loading use retention,
not the visible range. Both panel disclosures preserve the last expanded divider
ratio; header controls restore the chart and activity tabs restore the activity
panel. Hidden charts skip redraw work; sampling and Usage accounting continue.

Gauge peaks use a bounded thin observation queue (at most 1024 entries/ten minutes),
never retaining process frames. The selected window is 60/120/300/600 seconds.
Each peak carries its own native value, wall timestamp and monotonic age; ties
choose the newest sample. Disk native values are throughput at estimated activity
peak, not a separate throughput maximum. Shared GPU memory is not presented as
dedicated memory; unavailable native values fall back to percentages. Source
changes clear the corresponding readings; unavailable current values hide peaks.
The corner reuses WinMon's MIT-licensed arc/tick vector. Full, Compact and chart
legend keyboard focus retain resource details, including peak time and age.

Network display rates now use decimal byte units. The capture editor converts
MB/s to/from the original stored Mbps thresholds without rounding; neither
sampling nor stored capture rule semantics change. Adapter specifications retain
bit-rate link speeds. CSV identifiers, raw byte counters and report ownership
metadata stay invariant.

`DarwinSystemReader` calls host_processor_info(PROCESSOR_CPU_LOAD_INFO), validates
the returned count and releases its Mach VM buffer on every path. Per-processor
user/system/idle/nice differences use unsigned 32-bit rollover semantics. Baselines,
missing data, topology-count changes and sleep gaps leave readings unavailable.
Whole-machine CPU and process CPU calculations retain their previous semantics.
No performance/efficiency-core labels are inferred from processor indices.

`CpuChart` draws an adaptive grid on fixed 0–100% scales. Each cell maps its local
x coordinate to the shared history selection. Capture markers, arrow navigation,
time range and missing-reading gaps work in the grid; small cells retain exact
values in pointer tooltips and the accessible chart description. The bounded
layout/history count is 256, rather than inheriting WinMon's Windows-specific
64-processor persistence limit. Native validation here covers ten M2 Pro cores;
64-core layouts use synthetic samples and Intel hardware remains unverified.

Mac history format 4 stores nullable processor arrays and reads formats 1–3 without
inventing processor readings. Ordinary history and Sparkle update handoff share
this serializer. Count/value validation and atomic replacement preserve earlier
history if saving invalid data fails. Older app versions preserve unknown formats
through the existing unsupported-version guard.


The local package normalizer gives DLLs fixed timestamps. During the refresh,
MSBuild retained a previous MonCore DLL when its size and timestamp matched the
new version, despite correctly updated dependency locks. `Directory.Build.targets`
therefore forces only MonCore's copy-local reference into each output after the
SDK copy step. This also applies to ordinary incremental developer builds; it
avoids copying every framework dependency or requiring a clean build. The
constructor opt-out regression fails against the stale DLL and passes against
the actual selected package. Packaging continues to use a fresh staging bundle.


### Validation and performance evidence

`bash tools/verify.sh --smoke` passes with zero build warnings/errors: 537 MacMon
regressions, the 626-key English/Spanish catalog audit, 15 release/localization
Python checks, and native resource, launchd and hardware smokes. The collector
reports ten logical processors on this M2 Pro: all unavailable on the baseline
sample and all available on subsequent intervals. The independent patched
MonCore suite passes 197 tests. Two final clean bootstraps produce the same
MonCore 4.0.6-macos.2 package SHA-256:
`352fba6a42849e1acd86c5c2097a285e0f93f964cbf4f7d44a903aa796a1ac59`.
The app and test output DLL hashes also match the selected package's DLL.

The focused renderer covers English/Spanish, Dark/Light, the resource legend and
collapsed panels, plus 1/10/64-processor grids with cell-local selection. Relevant
PNGs were inspected under `artifacts/parity-stage1-4`. The separate self-contained
arm64 development app and ZIP live under
`artifacts/parity-stage1-4/package/osx-arm64`; ad-hoc signatures, ZIP checksum and
native bundle smokes pass. This is a local development package, not Developer ID
notarization or an update-enabled signed distribution release.

Two sequential alternating before/after pairs compare the previous repository
commit with this implementation. The temporary baseline adds the same thin
benchmark harness, without changing production behavior. Each presentation number
is a median of the existing seven batches; the table gives the median of the two
runs. The gauge harness is now part of `--presentation-benchmark`.

| Scenario | Before ms | After ms | Before bytes | After bytes |
| --- | ---: | ---: | ---: | ---: |
| Collector, 394–395 processes | 7.75 | 7.70 | about 1,015,552 | 1,021,744 |
| Individual rows with trails | 1.132 | 1.433 | 1,084,224 | 1,097,826 |
| Grouped rows with trails | 3.418 | 2.964 | 520,092 | 523,440 |
| Top 20 Jobs | 0.301 | 0.348 | 209,856 | 209,856 |
| Two-minute gauge peaks | 0.031 | 0.063 | 1,800 | 3,264 |
| Ten-minute gauge peaks | n/a | 0.248 | n/a | 3,264 |

A diagnostic repeat with tiered compilation disabled produced individual-row
medians of 1.424 → 1.403 ms, grouped rows 2.425 → 2.399 ms, and Top 20 Jobs
0.366 → 0.352 ms. The ordinary timing differences therefore do not establish a
consistent existing-view regression. The individual-row allocation increase is
13,600 bytes for 850 process records (16 bytes per record) plus negligible harness
bookkeeping, consistent with MonCore's added file/product-version fields. Native
collection adds nullable per-core arrays; observed process count still affects its
allocation, so the collector delta is not a pure per-core measurement.

Peak bookkeeping intentionally does more work: it retains thin observations for
up to ten minutes, selects the matching native value/time and formats the new
labels. Its measured default cost grows by about 0.032 ms and 1,464 bytes per tick;
the longest window remains below 0.3 ms in these ordinary synthetic runs. The
controlled diagnostic measured 0.015 ms for two minutes and 0.046 ms for ten.
These are subsystem measurements on one active desktop, excluding UI rendering,
sustained whole-app CPU/RSS, physical sleep/resume, external-display changes and
Intel/older-macOS acceptance. The new history format, topology changes, rollover,
missing intervals and settings migrations have deterministic regression coverage.

Detailed run evidence is in ignored artifacts: `parity-stage1-4-verify.log`,
`parity-moncore-final.log`, `parity-moncore-repro.log`,
`parity-performance-final.json`, `parity-performance-no-tiering.json` and
`parity-stage1-4-package.log`.


## Connections — stage 5, November 10, 2026

MacMon 0.15.0/build 43 adds native endpoint inventory, the Connections activity
tab, bounded Capture history and CSV export. It does not implement per-process
traffic counters or a privileged service.

### Native collection

`DarwinSocketApi` reads PROC_PIDLISTFDS and PROC_PIDFDSOCKETINFO directly from
libproc. `tools/check-endpoint-layout.c` statically verifies every consumed offset,
the 8-byte descriptor and 792-byte socket structures, and the address-family/type
constants against both arm64 and x86_64 SDK layouts. Runtime validation remains
Apple Silicon only. Socket ports are decoded in network byte order; IPv4-in-IPv6
PCBs, IPv6 scope indices and Darwin's explicit TCP states are handled separately.
Unknown states remain unavailable; unexpected TCP/UDP layouts mark coverage
incomplete. Unbound port-zero sockets, non-IP, raw and non-TCP/UDP sockets are excluded;
UDP does not acquire a peer or TCP state in this inventory. No DNS, payload access,
shell commands, service installation, elevation or connection-control calls occur.

The sampler's verified process batch supplies Unix-microsecond identities. BSD
lifetime and executable-path checks bracket each process's descriptor/socket scan.
A changed lifetime or path discards every endpoint from that process. Socket opaque
handles plus generation counters deduplicate duplicated descriptors within a PID;
these opaque handles are not retained, displayed or exported. Shared sockets can
still appear under different owning processes, so counts are observed process/socket
pairs rather than a unique machine-wide socket census.

Descriptor buffers grow with slack and retry up to four times, capped at 32,768
file descriptors per process. A pass caps candidate processes at 4,096, socket
queries at 32,768 and published endpoints at 16,384, with a 150 ms best-effort scan
budget checked between calls. A native call is not itself given a hard timeout.
Limits, denied processes and failed socket reads mark coverage incomplete. An
actually empty readable inventory differs from enumeration failure. These partial
states do not clear useful readable endpoints or discard other resource readings.

### Session, presentation and persistence

`MacFrameSource` attaches endpoints to its CapturedFrame; MonitorSession queues
and drains them with the corresponding sample. Recording is independent of tab,
window visibility and chart selection. CPU baselines do not invalidate a successful
point-in-time endpoint observation. History uses the existing 100,000 endpoint/owner
reference budget and requested retention. MacMon enables connection history but
sets `retainConnectionProcessSamples: false`; retained samples contain no process
list, only bounded endpoint-owner metadata, avoiding indirect process-history
retention outside its own budget. Connection history is not restart-persisted.

`ConnectionsView.Update` consumes one displayed capture and current process sample.
`ConnectionsPresentation` groups through the Mac exact-path identity policy. Missing
paths stay separate by lifetime and cannot be pinned. Exact executable pins survive
process restarts, remain in insertion order above ranked rows, do not use Top slots,
and are filtered by search/App Only. Missing pins remain saved without synthetic
rows. Selected group identity is resolved independently of visible/filter-limited
rows. TCP/UDP/name ranking, ascending direction, Top, filters, pins and the fourth
activity tab persist. Searches remain session-only. The action drawer participates
in the existing shared state. All new labels, coverage notices and TCP states have
English/Spanish translations.

Properties and Copy details contain complete observed endpoints with time and
coverage, without depending on the visible row count. Context menus retain their
captured row and observation. Show in Processes requires an observation completed
within 2.5 real monotonic seconds, a live view and an exact lifetime/path match in
the current full sample; it rechecks before switching. Freshness uses the unrebased
completion timestamp, never the resource-history clock offset. Historical, missing,
changed and stale observations cannot navigate as live identities. Capture lookup
requires the exact sample; it never substitutes nearest or current endpoints.

Resource/process/Usage export behavior stays unchanged. Connections export starts
from the selected activity tab, snapshots its retained captures before the save
picker, and ignores presentation filters/grouping. The shared atomic CSV writer
keeps the Windows schema and appends lifetime_domain, observation_incomplete,
unavailable_processes, unavailable_sockets and limit_reached for portable captures.
creation_ticks is the opaque Unix-microsecond start token in these rows, not a
Windows FILETIME. Empty/unavailable captured inventories carry timestamp/availability
and coverage with blank endpoint fields. No network traffic counters are exported.
Addresses and executable paths are potentially sensitive local troubleshooting data.


### Stage 5 validation and measured cost

The full `bash tools/verify.sh --smoke` run passes 555 MacMon regressions, all 15
Python tooling checks, the 672-key localization audit, both SDK architecture ABI
checks, and native resource/Connections/launchd/hardware smokes with zero build
warnings or errors. The endpoint integration tests use disposable ordinary-user
IPv4/IPv6 listeners, exact established TCP peers, duplicated socket descriptors,
and connected UDP sockets without sending datagrams. They verify socket deduplication,
Unix lifetime association, port/address byte order and absent UDP peer/state fields.
Fixture checks cover PID reuse, executable changes, malformed/unsupported layouts,
unbound sockets, empty versus unavailable inventories, work limits and failure
isolation from CPU/process collection. Presentation tests cover exact-path grouping,
unknown paths, pins/filters/ranking, historical/stale navigation, retention budgets,
settings migration, CSV defaults and all four shared action bars.

Headless PNGs for Dark/Light and English/Spanish were visually inspected under
`artifacts/stage5`: the new tab at minimum width, unavailable captures, the full
four-tab dashboard and complete endpoint properties. `--connections-smoke` prints
only counts, coverage and controlled-socket pass/fail, not addresses or process paths.
On this M2 Pro it verifies both families without scan limits, while reporting about
257 unreadable process inventories rather than claiming complete machine coverage.

The separate self-contained arm64 development app and ZIP are under
`artifacts/stage5/package/osx-arm64`. Ad-hoc signatures, native bundle resource,
Connections and launchd smokes, ZIP integrity and archive checksum pass. This does
not establish Developer ID notarization, Store distribution, Intel execution,
older-macOS behavior, long-duration leak resistance or physical sleep/wake acceptance.

MonCore's portable suite passes 199 tests. Two clean builds of the finalized
4.0.6-macos.4 package produce identical SHA-256 bytes:
`45124261bf8a8b11c672f383d95f252f5cb1446ff75bd5c7fafaeeeb9f782ab2`.
The pre-existing targeted copy step ensures incremental app/test outputs use this
exact package rather than a DLL with the same normalized timestamp.

Two sequential alternating packaged 0.14.0/0.15.0 comparisons observed exactly 372
processes in all collector runs. Before: median capture times 6.47/6.51 ms,
6.77/6.76 CPU ms and 997,096 allocated bytes per capture. After: 9.05/8.93 ms,
9.35/9.18 CPU ms and 1,425,773 allocated bytes. The new inventory therefore adds
about 2.50 wall ms, 2.50 CPU ms and 428,677 transient bytes at the one-second cadence.
This is the explicit cost of descriptor/socket enumeration, ownership/path rechecks
and endpoint snapshots; it is not an unexplained change to process CPU semantics.
The earlier cold Connections smoke took about 37 ms including normal collectors
and JIT, while its next capture took about 11 ms.

The synthetic presentation benchmark models 600 process owners and 4,800 endpoints,
grouped into about 150 executables. Across the two seven-batch medians, full display
preparation took 1.149 ms / 822,512 bytes, Top 20 took 1.046 ms / 817,808 bytes, and an
unmatched search took 1.415 ms / 1,301,520 bytes. These include grouping, ranking and
filtering, excluding icon loading and Avalonia rendering. Top still groups the full
inventory before ranking; search additionally formats candidate PID/endpoint text.
Existing process-row allocations remain 1,097,824 bytes for the same individual
workload; Top 20 Jobs remains about 209,856 bytes. Ordinary timings vary with tiered
JIT (individual rows ranged from about 1.09 to 1.87 ms after this change), while
other unchanged scenarios vary in both directions. They do not establish a
consistent existing-view timing regression or a whole-app CPU/RSS claim.

A separate packaged comparison with tiered compilation disabled measured existing
individual rows at 1.316 ms before / 1.366 ms after, grouped rows at 2.333 / 2.367 ms,
and Top 20 Jobs at 0.359 / 0.346 ms. Connections preparation measured 0.698 ms for
the full inventory, 0.680 ms for Top 20 and 1.299 ms for unmatched search. This
diagnostic reduces JIT variation; it does not replace the default-runtime results.

Raw evidence is retained in ignored artifacts: `stage5-verify.log`,
`stage5-moncore.log`, `stage5-moncore-repro.log`, `stage5-package.log`,
`stage5-renders.log`, `stage5-performance.json` and the controlled
`stage5-performance-no-tiering.json` diagnostic.


## Remaining parity goal — November 10, 2026

The active implementation order is:

1. Current-context launchd management: confirmed Start/Stop/Restart, captured-target
   revalidation, cancellation, partial-result reporting and a disposable native job test.
2. Compare refreshed WinMon workflows with applicable MacMon actions, inspection,
   filtering, history and exports; implement and verify concrete gaps.
3. Native per-process network accounting: investigate source coverage and identity,
   then add receive/send rates, bounded history and observed byte totals with explicit
   availability. No aggregate traffic is attributed to individual applications.
4. Available platform and release checks: sustained CPU/RSS, package/signature checks,
   Intel cross-build and minimum-OS review. Intel/older-macOS execution, physical
   sleep/wake/reboot and real Developer ID notarization require external evidence.

### Current-context job control — 0.16.0/build 44

The default LaunchdView shares one MacLaunchdReader for discovery and control, so
reader-local context identity cannot be confused with another observer's context.
Start and Stop use the installed launchctl(1) manual's current-bootstrap-context
`start label` and `stop label` commands. Manager names do not prove a canonical
`gui/`, `user/` or `system/` service domain; production code never invents one.
No plist configuration, persistent enable/disable state, other bootstrap domain,
privileged helper or elevation is involved.

All three actions require confirmation. The confirmation captures the exact job,
context, reported PID and full observed process lifetime, independent of filtering
and ongoing refreshes. A fresh inventory must match before a command is sent.
Running jobs without verified Unix lifetime identity, self-hosts, historical views
and invalid/option-like labels are ineligible. Commands use ArgumentList without a
shell. Native launchctl operations have bounded output and a three-second timeout.
The controller serializes requests; closing the view cancels pending work.

Stop is asynchronous and launchd may automatically restart the job. Restart sends
Stop, then polls for up to five seconds between bounded reads. A verified replacement
lifetime is reported as a policy restart; an observed stopped job receives Start.
The old instance is never treated as a successful restart. Missing jobs, discovery
errors, timeouts or a failed Start report an incomplete restart after Stop. Successful
commands are described as accepted requests, not promises about eventual state.
The job label remains the command target: launchd can change its process after the
preflight check, so this is a service action rather than atomic process termination.

The explicit native test uses a unique `org.macmon.control-smoke.*` label, a temporary
plist and `/bin/sleep 300`, exercises Start/Restart/Stop, then removes the job and
plist in finally. It runs only with `MACMON_LAUNCHD_CONTROL_SMOKE=1`; existing jobs
are never mutated by tests. The test's known `gui/<uid>` domain is solely for creating
its disposable fixture after confirming an Aqua bootstrap context.

Validation for this slice: `MACMON_LAUNCHD_CONTROL_SMOKE=1 bash tools/verify.sh --smoke`
passes 564 Mac tests, 15 Python tooling tests, the 689-key English/Spanish audit,
both native endpoint ABI compilation checks and resource/Connections/launchd/hardware
smokes, with zero build warnings/errors. The disposable lifecycle test passes without
elevation. Headless tests cover cancellation, captured-target confirmation through a
refresh, filtering, historical controls and narrow translated layouts; the generated
Spanish layout was visually inspected. Earlier read-only menu expectations were
updated to include disabled controls when no matching inventory exists.

### Native traffic-source investigation in progress

Apple's [network-statistics protocol](https://github.com/apple-oss-distributions/xnu/blob/main/bsd/net/ntstat.h)
provides per-source counts, provider identities and process unique identifiers.
The [kernel implementation](https://github.com/apple-oss-distributions/xnu/blob/main/bsd/net/ntstat.c)
allows some providers without elevated privileges on macOS configurations, while
other providers and descriptor extensions have additional checks. These are private
interfaces, not a stable documented third-party contract. A read-only control-socket
probe on this macOS 26.6 host, effective UID 501, successfully subscribed to kernel
TCP/UDP and userland TCP/UDP/QUIC providers. It retained only response/error counts,
not addresses or process names, under ignored `artifacts/network-research`.

This demonstrates subscription availability only. It does not yet validate counting,
flow coverage, reset/wake behavior, lifetime attribution, loss detection or older-OS
layouts. Traffic presentation remains unavailable until those contracts and a
controlled loopback byte-accounting test are implemented. Subscription failure will
need an explicit fallback; no machine-wide byte counter can stand in for process
traffic. No helper, extension, entitlement or persistent network configuration was
installed during this investigation.


## Native per-app traffic — 0.17.0/build 46

Monitoring Settings now offers an ordinary-user opt-in for per-app transport
counters. Sampling stays independent of tab/window visibility. Disabling releases
the native socket on the sampling thread; re-enabling creates a fresh observation
session, including when an off/on change happens between sampling ticks. Resource,
process and endpoint sampling remain useful when traffic collection fails.

`DarwinTrafficTransport` opens the private `com.apple.network.statistics` datagram
control socket. The small `libMacMonCollectors.dylib` C shim handles `ioctl`'s actual
variadic ABI; a fixed-signature managed import is incorrect on arm64. The native
library is built from source for the selected runtime, copied transitively to app
and test output, published beside the single-file host and signed with the bundle.
It does not install or register a helper. Its control lookup/address structures
are SDK-checked for both architectures. All subsequent calls have fixed signatures.

`DarwinTrafficProtocol` validates aggregate message lengths and exact known
TCP/UDP descriptor sizes, handles poll continuations, and fails closed on unknown
layouts. It consumes source identifiers, cumulative transport byte counters,
process unique IDs, main-image UUIDs and continuous-clock source timestamps. It
never interprets or retains descriptor address, domain or payload fields. Kernel
TCP/UDP and available userland TCP/UDP/QUIC sources are observed; connection-wide
and UDP-subflow providers are excluded. Provider availability is separate from
validated protocol coverage. Controlled native accuracy currently covers IPv4 and
IPv6 TCP/UDP on this Apple Silicon macOS 26.6 host; userland/QUIC coverage and
other macOS versions need further platform evidence. All readings are labeled
provisional/incomplete rather than a complete machine census.

`DarwinTrafficOwnership` joins the source's unique ID and image UUID to libproc's
56-byte private unique-identifier observation, with BSD lifetime/path checks on
both sides. PID alone never assigns a source. Accounting keys include the full
Unix lifetime, exact path and image UUID. An exec can therefore keep its PID/start
identity while its previous executable's observed totals remain in a separate
segment. A changed owner begins a counter baseline. A final close can update a
previously verified source after its process exits; an unverified short-lived
owner stays missing. Existing flows start at a baseline, while sources born after
subscription can include their initial counters. Counts are observed transport
bytes, including loopback, rather than adapter/wire-byte estimates.

The reader caps active sources at 32,768 and retained attribution segments at
8,192, uses a reusable one-MiB receive buffer, and bounds each subscription/poll
pass to 150 ms and 65,536 messages. Saturating counters and capacity/loss/ownership
reasons remain explicit. Unknown layouts or failed polls close the socket and
retry after five seconds without discarding observed totals. Native loss, counter
rollback, missing intervals and wall/monotonic discontinuities suppress affected
rates; they never fabricate zeros or interpolate missed traffic. Rates use actual
monotonic elapsed time. A native call itself has no hard cancellation guarantee.

MonCore 4.0.6-macos.8 introduces optional sampling-source-owned `ObservedNetwork`
frames. Native observations already have a session baseline and are not processed
again by the optional Windows service snapshot session. Source counters, attribution
and clocks reach the exact retained ConnectionCapture. Native readings carry their
path/image UUID, explicit current/retired segment state and source session ID; Windows positional constructors and defaults
are unchanged. History uses the existing 100,000-reference budget and thin sample
retention; traffic is not saved across restarts.

Connections now ranks received/sent traffic, includes traffic-only executable
groups, and offers rates, session totals and retained 1/5/10-minute counter differences.
An exact segment baseline and matching observation session are required for period
subtraction; later captures and different sessions cannot fill a missing baseline.
Short retained spans are displayed explicitly. Old executable totals never borrow
current endpoints. Live rate freshness and process navigation still require current
observations, while Capture mode preserves that moment's rates and totals. Properties
and Copy disclose the selected byte window and raw observed counts. Endpoint CSV
semantics remain unchanged. New labels and diagnostics are translated in English
and Spanish.

The 30-second row trails use native attributed paths/full identities to index only
visible owners and scan each frame once. This avoids rebuilding full owner maps and
executable groups for every historical frame. In the initial 600-owner/4,800-endpoint
synthetic diagnostic, preparation allocations fell from 8,467,240 to 1,416,588 bytes
for Top 20 rates/trails and from 8,800,776 to 1,743,360 for period bytes/trails. These
are diagnostic preparation costs, excluding icons/rendering; packaged comparisons
and sustained measurements are recorded separately below when available.

`--traffic-smoke` uses disposable IPv4 and IPv6 loopback TCP/UDP sockets through the
complete MacFrameSource/portable-frame pipeline. Each family transfers 131,072 TCP
plus 8,192 UDP bytes and requires exactly 139,264 received and sent bytes for its
own process, with positive rates. It passes here and now runs in `verify.sh --smoke`
and matching-architecture packaging. Deterministic tests cover strict framing,
continuations, bounds, PID reuse, exec, final close, denied ownership, native loss,
rollback and wake gaps. Integration tests cover opt-in/reset, captured-session
boundaries, historical totals, unavailable rates, traffic-only rows and translated
layouts. Raw evidence is under ignored `artifacts/network-research`.


Late-discovered sources may add their provable post-subscription bytes to session
totals, but those earlier bytes are never spread over the newest interval. A rate
stays unavailable until an adjacent baseline exists. Unknown live members block an
executable group's rate; retired members contribute retained totals without blocking
otherwise known live rates. Row trails apply the same distinction. Source capacity
can recover after a close without re-counting previously observed sources or
backdating a late source's current rate. These cases have dedicated regressions.
The finalized dependency is 4.0.6-macos.8; the intermediate .5/.6/.7 packages are not reused
for these changed bytes.


Launchd follow-up: discovery and confirmed control share a MacLaunchdReader and
its reusable native enumeration buffer. Read operations are now serialized, so a
background discovery refresh cannot resize/use that buffer during control preflight.
A blocked-runner regression verifies command/read ordering through an overlap.

Final full verification after these fixes passes **589 MacMon tests**, **200 portable
MonCore tests**, **15 tooling tests**, the **718-key** bilingual catalog audit,
both-architecture native compile checks and all resource/endpoint/traffic/launchd/
hardware smokes. The explicit disposable launchd lifecycle test also passes. Both
traffic families still report exactly 139,264 received and sent bytes through the
complete sampling pipeline. Evidence: `artifacts/network-research/verify-final.log`.


Native readings carry separate cumulative interval-localized received/sent counters
for bounded byte windows. Session totals also retain provable post-subscription
initial bytes discovered late. Such unlocated initial bytes do not enter a recent
window, even when that executable already had an earlier retained counter. Only
known adjacent intervals commit to the interval counters; loss/wake gaps remain
partial. Dedicated tests verify this distinction in the collector and presentation.


The finalized 4.0.6-macos.7 package reproduces the initial locked SHA-512 content
hash in all three application/test lock files. Its SHA-256 is
`26f3d37135b564f6ac6f28380bdcab5b5086eee377aab4dad43ee9fe1c3b1c29`.
The final Apple Silicon bundle passes strict signatures, ZIP checksum/integrity and
both exact-byte traffic smokes. Intel compilation, native C compilation, signing
and ZIP validation pass; no Intel runtime smoke was claimed on this arm64 host.

Two sequential packaged 0.16.0/0.17.0 comparisons disabled tiered compilation and
reversed collector order in the second trial. Final matched 372-process runs:
0.16.0 off took 8.36/8.76 ms wall and 8.49/8.62 ms CPU per capture; 0.17.0 traffic
on took 8.50/8.27 ms wall and 8.62/8.40 ms CPU. All 100 enabled measured polls were
available. Allocation grew from about 1,441,207 to 1,496,591 bytes per capture,
about 55.4 KB for native traffic. In the second matched off comparison, 0.17.0
allocated 1,441,215 bytes: an eight-byte capture-record difference. Wall timings
varied in both directions; these runs do not establish a measurable collector CPU
regression or a whole-application CPU/RSS claim. The first final off 0.17 run had
374 observed processes and is not used as a matched allocation comparison.

The final 600-owner/4,800-endpoint/31-frame presentation workload measured
2.190/2.167 ms and 1,370,688 bytes for Top 20 rates/trails; period bytes/trails took
2.416/2.367 ms and 1,704,176 bytes. Endpoint-only preparation retains roughly 31 KB
of additional transient row/index state; unchanged process/Jobs/gauge workloads
remain independently reported in the raw results. This is preparation rather than
rendering or icon loading. A sustained GUI run is still needed for the broader
application CPU/RSS requirement. Raw final evidence is
`artifacts/network-research/packaged-performance-final.json`.


A resource-capture baseline reset marks the next traffic interval missing while
retaining the native socket, observation session and known byte totals. An unrelated
CPU/resource failure cannot silently start fresh traffic totals. The next adjacent
traffic observation establishes a usable rate again; the missed interval does not
enter localized byte-window counters. Collector and sampling integration regressions
cover this cross-feature contract.


### Runtime security baseline and Windows compatibility

The optional full WinMon cross-build first failed NuGet audit with NU1903 for its
SDK-selected ILCompiler 10.0.12. Microsoft's
[.NET Brotli decoder advisory](https://github.com/dotnet/runtime/security/advisories/GHSA-p3jp-9v83-76w9)
also lists macOS runtime packs below 10.0.14. MacMon now pins RuntimeFrameworkVersion
10.0.14 for consistent build/publish graphs, and matching-architecture packaging
executes `--runtime-smoke` from the bundle and requires the actual runtime to be
at least that patched .NET 10 version. Development build 46 includes this baseline.

The official installer added .NETCore.App 10.0.14 alongside 10.0.12 under the
existing user-local .dotnet directory, using `--skip-non-versioned-files --no-path`.
The SDK and shell configuration were preserved. The entire Mac verification suite
then passed on the updated shared-runtime environment, and the self-contained
bundle reported `.NET 10.0.14`. No advisory suppression was added.

The full pinned WinMon solution, including app, Windows adapter, network service,
setup/probe projects and test assemblies, cross-builds with zero warnings/errors
when passed `-p:RuntimeFrameworkVersion=10.0.14 -p:EnableWindowsTargeting=true`.
This verifies compilation only; it does not execute Windows tests or claim an
installer/native-AOT publish on macOS. Windows source dependency pins were not
changed by this MacMon task. Logs: `winmon-crossbuild.log`,
`winmon-crossbuild-patched.log`, `winmon-app-crossbuild.log` under the research
artifact directory.

A clean portable package rebuild after the runtime update changed DLL bytes.
The old 4.0.6-macos.7 feed artifact was restored from its original cache; its identity
was not reused. The patched-runtime baseline therefore uses a new immutable
4.0.6-macos.8 package and fresh lock hashes, with reproducibility rechecked below.
Earlier same-runtime performance comparisons remain structural diagnostics for
the pre-patch runtime. Final on/off comparisons use one patched bundle to isolate
traffic cost; before/after application measurements also include the runtime update.


The final patched-runtime dependency is **4.0.6-macos.8**, reproducible across clean
builds, matching all three lock-file SHA-512 hashes. SHA-256:
`9dd7b77f2e55ec81c1497d73c8fe291e45c258b532ef016489a71be1e201d2f1`.
The complete patched-runtime verification passes **589 MacMon tests**, **200 portable
tests**, **15 tooling tests**, **718 catalog keys** and native smokes. Latest logs:
`verify-runtime14-final.log`, `moncore-runtime14-final-repro.log`,
`package-runtime14-final.log` and `package-intel-runtime14-final.log` under the
network research artifact directory.

Remaining active-goal work: compare the pinned WinMon workflows/action/inspection
surfaces with MacMon and close applicable differences; run sustained GUI CPU/RSS
validation with native traffic/history active; verify declared minimum-OS constraints
against the published runtime/native libraries; complete remaining available
release checks and clearly distinguish physical Intel/older-macOS/sleep-wake and
Developer ID/notarization evidence that requires external hardware/credentials.

Final patched-bundle traffic on/off measurement (tiering disabled, order reversed
in the second trial): the matched 371-process pair measured 8.38 ms wall / 8.52 ms
CPU with traffic off and 9.03 ms wall / 8.98 ms CPU with traffic on. Transient
allocation grew from 1,435,711 to 1,489,399 bytes per capture: 53,688 bytes, plus the
reader's retained one-MiB receive buffer and bounded source/owner state. This is
about 0.65 wall ms and 0.46 CPU ms of additional collection work at the one-second
cadence in this scenario. All 100 measured enabled polls were available. The first
pair had 371 versus 373 observed processes and is not treated as an exact matched
allocation comparison. These burst collector figures do not replace sustained GUI
measurements. Raw data: `patched-runtime-performance.json`.

Final build 46 archives for arm64 and x64 pass ZIP checksums/integrity and strict
code signatures. The arm64 archive executes its runtime smoke as .NET 10.0.14 and
passes both exact-byte traffic smokes. Intel execution remains unverified. Native
traffic is opt-in under Monitoring; live socket/traffic state and user preferences
were not installed or changed by packaging. The separate user-local .NET runtime
installation used for verification is recorded above.

## Workflow parity follow-up — 0.18.0/build 47

The comparison uses WinMon 4.0.6 at commit
`53474689c5bc5edfaa4e6dba858cfc0864dad3e8`, including its control XAML,
MainWindow action handlers and portable CSV contracts.

| Workflow | MacMon result / remaining distinction |
| --- | --- |
| Processes | Individual/grouped executable views, ranking, row limits, search, app/pinned filters, histories, properties/copy, Finder reveal and confirmed lifetime-checked termination are present. Windows process identity and Explorer calls retain macOS equivalents. |
| Usage | Session CPU/I/O/memory totals, ranking/search/app filter, properties/copy, process navigation, Finder reveal, copy/reset and CSV are present. |
| Jobs / Services | Current bootstrap-context loaded-job inventory, status/search/ranking/history, worker inspection, properties/copy and confirmed Start/Stop/Restart are present. This follow-up adds persisted scope-qualified pins/pinned-only and raw retained-job CSV. The optional Include workers choice now aggregates the verified host and observed descendants; a separate Workers dialog expands the observed tree. Totals and trails exclude other job hosts and never replace the host control identity. Other domains and persistent enable/disable state are not inferred from launchd manager names. |
| Connections | Exact-executable grouping, endpoint counts/properties/copy, live process navigation, app/pinned/search filters and bounded capture inspection are present. Native optional traffic adds rates, totals and histories. This follow-up shows rate and byte columns simultaneously, adds the 30-minute byte window and a direct route to traffic settings. Endpoint CSV intentionally follows the shared endpoint-only contract. |
| Charts / captures | Refreshed gauge/chart modes, per-mode configuration, focused/logical CPU layouts, live/captured inspection, automatic captures, retained history and resource/process CSV are covered by the stages 1–4 tests. |
| Settings / platform | Native network/disk choices, traffic enablement, charts, appearance/language, history, captures, startup/shortcut, compact mode and update surfaces exist. Windows ETW/service installation has no macOS analogue: native traffic uses an ordinary-user control socket and exposes partial/unavailable observations. |

The Connections traffic-layout preference migrates old rate/window choices once;
existing rate sorts remain rate sorts and existing window sorts become byte sorts.
Job pins identify display preferences by UID, manager and label across reader
restarts. Pins never substitute for the reader-local control identity or fresh
lifetime validation. Search/status filters still apply to pins, which do not
consume the Top limit. Job exports include observation timestamps and bootstrap
context plus reported PID/exit status and optional verified lifetime; no current
health, disabled state or worker totals are invented.

### GUI launch diagnosis

The first isolated diagnostic launch (PID 18146, November 10 at 12:01) aborted in
AppKit `_RegisterApplication` / `NSApplication` initialization while running
inside the command sandbox. The macOS report is
`MacMon-2026-11-10-120113.ips`. It occurred before a window or native collector
started. Retrying the same packaged executable outside that sandbox successfully
opened the Connections window with live rates and totals (PID 18381). This is a
launch-environment failure, not evidence of a traffic collector crash. GUI
profiling must run with access to the normal macOS GUI session.

The explicit `--diagnostic-profile` mode requires a separate marked absolute
profile directory and a bounded duration; it disables automatic update checks,
saves into that directory and records CPU/RSS/managed-memory and sample counts.
It does not collect process names, addresses or payloads in the diagnostic JSON.
The ten-minute run uses `artifacts/parity-audit/gui-profile`; its immutable bundle
is `artifacts/parity-audit/profile-package/osx-arm64/MacMon.app`. That bundle
predates the Jobs pins/export and minimum-OS metadata corrections, so its
measurement applies to the new Connections layout and traffic monitoring.

Follow-up verification (`artifacts/parity-audit-verify-final.log`): 598 application/
collector tests, 15 Python release/update tests, 726 bilingual catalog keys and
zero build warnings/errors. Native resource, IPv4/IPv6 endpoint, exact 139264-byte
Rx/Tx traffic, current-context launchd and hardware smokes pass. English/Spanish
Jobs and Connections renders were inspected. Ordinary settings SHA256 still
matches the pre-profile value. The sustained profiling session and final 0.18.0
arm64/x64 packages remain pending at this checkpoint; the goal remains active.

### Observed worker totals

Jobs now supports a persisted **Include workers** choice, off by default to
preserve existing direct-process readings. CPU, resident memory and I/O sum only
the verified host plus descendants with ordered native lifetimes. Other loaded
job hosts form traversal boundaries. PID reuse, invalid domains, stale observations
and missing host lifetimes cannot associate workers. Missing constituent readings
leave that metric unavailable; truncating a tree at 512 nodes/16 levels leaves
all totals unavailable. Approximate sums exclude reparented/unobserved workers,
and resident sums may count shared pages multiple times.

The 30-second worker trail resolves the retained inventory at each sample, rather
than projecting today's job-host boundaries backward. Absent, stale or changed-
context inventory leaves gaps. Root process identity remains separate from the
aggregate, so worker presentation cannot change confirmed Start/Stop/Restart
targets. The existing Workers dialog provides the expanded tree and its individual
metrics. One observation index is reused for job presentation, with historical
root storage limited to visible lifetimes.

Synthetic 200-job/400-worker/31-sample measurement: the first implementation used
10,724,664 bytes/refresh for All and 6,464,728 bytes for Top 20. The reduced index
uses 8,359,200 and 2,932,080 bytes respectively (22%/55% less), with measured
medians 2.836/1.102 ms. These diagnostic runs exclude rendering, use one host and
do not establish a whole-app CPU claim. Raw output is under
`artifacts/parity-audit-workers-optimized-performance.txt`.

The host is arm64/macOS 26.6.2. The signing identity metadata query returned zero
valid Developer ID Application identities (`artifacts/parity-audit/platform-gates.json`).
Developer ID signing/notarization and physical Intel/macOS 15 execution remain
external release gates; neither ad-hoc signing nor cross-compilation proves them.

### Ten-minute GUI measurement

An isolated visible Connections window ran for 600.365 seconds at one-second
sampling, Top 20, traffic enabled and 1800-second retention. It recorded 599 timer
observations; all were visible, none reported unavailable traffic, and the maximum
timer interval was 1.005 seconds. The collector retained 601 resource/connection
samples. Warm seconds 60–600 consumed 3.414% of one core (0.341% of this ten-core
machine). The last-minute CPU value was 3.992% of one core. Compilation, tests and
packaging also ran on the host during this diagnostic scenario.

RSS median grew from 328.086 MiB at seconds 60–120 to 693.781 MiB in the final
minute (range 673.297–710.703 MiB). History was still filling and had not reached
its retention/entry budgets, so this run does not establish a steady memory
plateau or long-term leak freedom. GC.GetTotalMemory(false) is an uncollected
managed-heap estimate, not a retained-object measurement. A separate two-minute
retention rollover run is recorded below when complete. No collection failure,
crash or history-memory limit occurred. Ordinary settings SHA256 matched before
and after. Raw metadata-only samples and derived calculations are in
`artifacts/parity-audit/gui-profile/diagnostic-samples.json` and `summary.json`.

### Original-plan audit at the 0.18.0 checkpoint

This checkpoint does not complete the original eight-stage plan. Re-reading the
initial review confirms these explicit items still need implementation or evidence:

- Stage 6: inline worker expansion within Jobs (the existing modal Workers tree is
  useful but is not inline expansion). Pins, conservative worker totals, control
  confirmations and job CSV now have implementation/test evidence.
- Stage 7: Hardware/Guide/About organization, feature walkthroughs and “Show me”
  navigation; bounded privacy-conscious local logs; application version/build
  metadata; menu-bar behavior; display-change/window-position recovery. Hardware
  inventory and a version label alone do not satisfy the complete supporting flow.
- Stage 7 localization: German, French, Japanese, Korean, Polish, Brazilian
  Portuguese, Russian and Simplified Chinese, matching WinMon's eight additional
  resource catalogs. Current MacMon still supports English and Spanish only.
- Stage 7 acceptance: translated layouts, keyboard navigation, accessibility labels
  and narrow-window rendering; new metadata discovery must stay off UI refresh paths.
- Stage 8: explicit, evidence-based capability decisions for process GPU/GPU Usage,
  private-memory equivalents, handles, priority changes and dumps. Native traffic
  is implemented; those other capabilities still need their own decision record.
- External release acceptance: physical Intel and minimum-supported-macOS execution,
  physical sleep/wake/reboot and display changes; Developer ID notarization and a
  signed Sparkle upgrade. These need hardware/credentials beyond the validated
  arm64 host. Current development packages do not claim release parity.

Current final-package evidence: arm64 and x64 0.18.0/build 47 archives pass strict
ad-hoc signatures, ZIP integrity and SHA256 checks, with macOS 15 minimum metadata.
The arm64 bundle passes its actual .NET 10.0.14 runtime smoke, resource/endpoint/
traffic/launchd smokes; the x64 execution smoke is explicitly skipped on arm64.
`artifacts/parity-audit/final-package/validation.json` records the results.
The full source check passes 601 tests, 15 tooling tests and 733 bilingual catalog
keys, with zero build warnings/errors (`parity-audit-complete-verify.log`). A small
localized row-limit-width correction additionally passes 15 focused layout/Jobs
checks and regenerated English/Spanish worker renders (`parity-audit-final-layout.log`).
The MonCore .8 feed digest and all three locked content hashes still match the
reproduced package. The goal remains active for the unfinished items above.

### Retention rollover measurement

A second isolated visible Connections run used the same immutable profiling bundle,
traffic enabled, Top 20 and **120-second retention**, for 300.643 seconds. All 299
recorded observations were visible, none reported unavailable traffic, and the
maximum timer interval was 1.002 seconds. Resource and connection counts both
remained at 120 from the first rollover through shutdown. The warm run averaged
4.100% of one core on this ten-core host.
RSS median was 286.477 MiB at seconds 120–180 and 293.656 MiB in the last minute;
last-minute range was 292.438–295.547 MiB. The corresponding uncollected managed
heap medians were 81.362 and 83.277 MiB. This provides measured eviction/rollover
behavior and a much smaller memory range than the still-filling 30-minute history
scenario; it does not establish multi-hour leak freedom. Raw samples/calculations
are in `artifacts/parity-audit/gui-profile-rollover/`. Ordinary settings SHA256
again matched before and after, and the profiling process exited successfully.
The ten-minute process also exited successfully. Both profiling bundles omitted
later Jobs changes, so the measurements apply to Connections/native traffic and
history behavior, not a sustained Jobs-worker scenario.

## Supporting experience — 0.19.0/build 48

This milestone adds inline Jobs host/worker expansion, Hardware/Guide/About tabs,
feature walkthroughs with Show me navigation, current bundle version/build metadata
and bounded local diagnostics. It continues the original stages 6–7; desktop
behavior and eight additional languages remain open.

Inline expansion uses verified observed lifetimes, excludes other loaded hosts
and preserves job ranking/Top limits. State is session-only, limited to 32 expanded
jobs and 2048 displayed process rows, with tree node/depth limits still enforced.
Visible process trails join full lifetime identities and keep gaps. A changed
bootstrap context clears expansion; a refreshed host rebuilds descendants from
its new identity. Worker context menus expose only properties/copy, and keyboard
focus can reach these read-only rows. Their actions cannot send job commands.
A selected-job resolution bug was also fixed: worker metrics now receive the full
inventory, retaining other jobs as boundaries rather than resolving against a
single-job subset.

Guide topics cover Processes, Jobs, Usage, Connections, logical processors,
Monitoring, Captures and Export. Show me closes Info and routes to the matching
view/settings; it does not enable traffic, authorize actions or trigger exports.
Hardware still refreshes asynchronously. Guide source literals are included in
the localization audit. English/Spanish narrow-window renders and destination
selection have dedicated checks.

Application version/build comes from current Info.plist metadata, using a bounded
background plutil conversion (XML/binary support), two concurrent reads, 128 cached
bundles and one-minute cache expiry. Input/output sizes and wait times are limited.
This occurs only when opening/copying properties, never in row refresh or sampling.
The selected immutable process observation and view mode are captured before
awaiting. Metadata is explicitly labeled current disk data, which may differ from
a historical or still-running executable. Missing/invalid fields stay unavailable.

Diagnostic files live under the selected app profile's Diagnostics directory.
There is one private writer lease per folder, a 512-entry DropOldest queue and five
files of at most 2 MiB each. Files are owner read/write and the directory is owner
only. Linked/public destinations are rejected without repair. Failures disable or
retry logging without changing monitoring; queued losses are counted on recovery.
Shutdown drains best effort for two seconds. Normal startup/window/sampling, first
healthy/recovery, preference defaults, capture/save failures and normal shutdown
are recorded. Portable Trace warnings/errors feed the same listener; raw trace
text and arguments are omitted, except safe exception metadata. Unhandled-domain
and unobserved-task hooks preserve the existing crash/observation policy.

Records contain UTC time, random session ID, code-owned event, numeric runtime/app/
OS versions and architecture, and optional exception type/HRESULT/native error,
eight inner types and up to 24 method names. Messages, source paths/line numbers,
process names, PIDs, endpoints, command lines and monitored samples are not written.
Warning/error duplicates are coalesced for a minute with bounded tracking. Entries
are limited to 4000 characters. Nothing uploads logs. About opens the actual active
folder or shows an unavailable/failure notice. Native crashes, kills and power loss
may prevent any final log entry; logging is not a native crash reporter.

### 0.19.0 verification and startup corrections

Full verification passes **615 tests**, 15 release/update tooling tests and a
570-source-key/776-key English-Spanish catalog audit, with zero build warnings or
errors (`artifacts/parity-support-final-verified.log`). Native resource, IPv4/IPv6
endpoint, exact-byte traffic, launchd and hardware smokes pass. Log tests cover
privacy, coalescing/overflow, rotation, writer leases, storage failure/recovery and
linked/public directory rejection. Version metadata tests use both XML and binary
plists without launching their fixture applications. English/Spanish inline tree
and Guide renders were inspected at narrow sizes.

The first packaged GUI walkthrough verified Info → Guide → Show me → Jobs and a
native host's inline expansion. It also revealed two startup issues: the chart
range restore called the interactive range handler, reopening a saved collapsed
chart; and a newly added diagnostic subscription was removed during history batch
restore without being reattached. Startup now restores range without the interactive
expand action and suppresses only repaint during the history batch. A real-window
regression saves/restores both collapsed panels in an isolated profile.

The corrected final arm64 bundle ran a separate 30-second native check with both
panels collapsed. All 30 observations kept the chart and activity body hidden;
resource and connection histories grew from 1 to 30, with traffic available.
Both collapse flags remained saved after shutdown. The log contains Started,
WindowReady, SamplingStarted, FirstHealthySample and Stopped; directory/file modes
are 0700/0600. Ordinary settings SHA256 is unchanged. Evidence:
`artifacts/parity-support/gui-profile-final/validation.json`. This verifies startup
and logging behavior, not a new sustained performance result.

The synthetic inline presentation addition for 20 expanded hosts/40 workers and
31 history instants measures 0.418 ms and 143,800 bytes/refresh, excluding rendering.
Raw output: `artifacts/parity-support-presentation-performance.txt`.

Final arm64 and x64 0.19.0/build 48 archives pass strict ad-hoc signatures, ZIP
integrity and checksum checks, with macOS 15 minimum metadata. The arm64 package
executes its actual .NET 10.0.14 runtime and all packaging smokes; x64 execution is
explicitly skipped on this arm64 host. Validation and checksums are under
`artifacts/parity-support/final-package/validation.json`. The earlier package
folder preserves the pre-startup-fix GUI artifact; use **final-package** for the
current milestone.

Remaining original-plan work: menu-bar behavior, display-change/window-position
recovery, closer native app classification, the eight additional language catalogs
and their layout/accessibility acceptance, and explicit advanced capability
decisions/evidence. Locale candidates reuse 179–181 exact English-value matches
per language from the pinned WinMon resources, with 595–597 entries still needing
translation/review. They are preparation artifacts only, not selectable runtime
languages. Provenance and candidates are under
`artifacts/parity-support/language-candidates/`. External physical hardware,
sleep/wake/display-change and Developer ID/signed Sparkle acceptance gates remain
as documented above. The goal remains active.

## Desktop integration and application registration — 0.20.0/build 49

The optional native menu bar offers Show/Hide, Full/Compact, Settings, Info and
Quit, with live CPU/memory status and a high-resolution monochrome template icon.
Minimize-to-menu and close-to-menu preferences are independent and normalize off
when the menu bar is disabled. Hiding requires a native menu exporter; unknown
close reasons, programmatic closes, app/OS shutdown and an unavailable exporter
do not take the hide path. Quit uses the existing normal save/drain/shutdown flow.
A Dock reopen activation and the global shortcut reveal the window without changing
monitoring. Hidden windows continue sampling/Usage/captures while skipping window
redraw and visible-only job polling. Menu labels/state refresh in NativeMenu's
NeedsUpdate event; macOS does not use TrayIcon.Clicked for this workflow.

Preferences store separate Full/Compact physical anchors (X/Y only). Normal visible
move events update the active mode; minimized/maximized/switching states do not
overwrite it. Startup restores the selected mode. Screen/scaling changes and
reveal operations recover against current work areas with each target display's
scale, including negative coordinates and disconnected monitors. Invalid display
data and anchors are rejected. Oversized minimum windows retain reachable top-left
controls rather than claiming every control fits on an undersized display.

The recovery policy is pure; screen events only apply its result on the UI
dispatcher. Events are coalesced, maximized/fullscreen windows are left to the OS,
and the screen subscription and icon are released during shutdown. Tests cover
mixed scales, negative/disconnected displays, invalid/small work areas, independent
positions, real isolated startup recovery and programmatic close behavior. Physical
monitor hot-plug/fullscreen acceptance remains an external gate.

Application properties/copy now query NSRunningApplication on demand in a bounded
background operation. BSD lifetime and exact executable path are checked before
and after the registry query; the returned PID/path must also match, and terminated
objects or unknown policies are rejected. Only user applications are tracked by
this API, so a nil result is labeled Not tracked rather than inferring a global
process role. Registered regular/accessory/prohibited policies map to regular,
accessory/background application descriptions. No visible-window status or
frontmost state is inferred; existing bundle-based App Only semantics are preserved.
Grouped details explicitly describe the representative PID. Historical details
label this as current registration data, which may differ from the selected sample.
Unknown/mismatched identities remain unavailable.

Sources: installed AppKit NSRunningApplication.h (atomic/thread-safe properties,
run-loop caveats, user-application tracking and policy definitions),
[Apple's API reference](https://developer.apple.com/documentation/appkit/nsrunningapplication),
and [Avalonia 12.1.4 TrayIcon](https://github.com/AvaloniaUI/Avalonia/blob/12.1.4/src/Avalonia.Controls/TrayIcon.cs)
plus the locked package XML for Screens.Changed, NativeMenu.NeedsUpdate and
IActivatableLifetime.Reopen. Objective-C getters use their declared pointer,
pid_t/int, NSInteger and BOOL return widths. Native checks inspect self and reject
a changed Unix start token; no window lists, screen capture, administrator access
or additional privacy permissions are requested.

The isolated 240-second 0.20 desktop run completed 235 observations. Every one
reported a native menu exporter, a visible window and available traffic; history
reached its 120-frame retention. An intentionally disconnected anchor (50000,
50000) recovered to (920,150), and ordinary settings SHA256 stayed unchanged.
Programmatic timed close completed despite Close to menu bar being enabled.
Evidence: `artifacts/parity-desktop/gui-profile/validation.json`. This run did not
exercise interactive menu commands or physical display changes.

## Advanced process inspection — 0.21.0/build 50

Properties/Copy additionally read current physical footprint, open file count and
Unix nice value. These are native metrics with distinct names, not replacements
for Windows private commit, handles or priority classes. Reads share the two-slot
bounded background inspection path, recheck exact BSD lifetime/path around all
queries, label grouped inspection as the representative PID and never change
historical frames. Missing individual metrics stay unavailable.

The open count comes from returned `PROC_PIDLISTFDS` records across all descriptor
types, capped at 32,768 with at most four retries. An initial implementation used
`pbi_nfiles`; source review found that XNU fills it from allocated file table
capacity. That implementation was corrected before the final package; only
**final-package** in the parity-capabilities artifacts is the accepted candidate.
No additional descriptor pass was added to periodic sampling.

Info → About now states the native metrics and the unavailable per-process GPU,
GPU Usage accounting, priority-changing and process-dump capabilities. Detailed
semantics, native API evidence, permission boundaries and future implementation
requirements are in [MACOS-CAPABILITIES.md](MACOS-CAPABILITIES.md). This is an
explicit capability decision under stage 8, not a claim of Windows API equivalence.

The first 0.21 native walkthrough displayed footprint/open files/nice, registered
Regular application, and bundle version/build 0.21.0/50. It also exposed two
desktop issues. The default application menu still offered About Avalonia, and
Hide/Show raises Avalonia's Opened event again. That event restarted the sampler
and attached a second diagnostic timer. The native log recorded two WindowReady /
SamplingStarted events and a transient MacTrafficReader NullReferenceException.
The 0.21 packages are therefore **not accepted** desktop candidates.

## Reopen lifecycle correction — 0.22.0/build 51

MainWindow startup now runs once per window; reveal operations keep the original
sampler and history. Application startup likewise attaches diagnostic/update
startup only once, regardless of subsequent Opened events. A real-window
Hide/Show regression asserts that the original startup task is retained. The
native application menu declares localized About MacMon and Settings (⌘,),
reusing normal reveal/activation and opening the About section directly. Avalonia
continues supplying Services/Hide/Show All/Quit. Source: pinned
[Avalonia 12.1.4 application menu exporter](https://github.com/AvaloniaUI/Avalonia/blob/12.1.4/src/Avalonia.Native/AvaloniaNativeMenuExporter.cs).
The resource capability implementation remains as described above; corrected
accepted artifacts belong under `artifacts/parity-reopen/final-package/`.

The corrected 0.22 native run exercised application About → About section,
native close/reveal, Full → Compact, native minimize/reveal, Compact → Full and
native application Quit. It ended normally after 83 seconds with 79 observations,
including 43 hidden and 23 compact observations. Traffic remained available in
every observation. Resource and connection histories grew while hidden and never
reset across reveals. The log contains exactly one WindowReady, SamplingStarted,
FirstHealthySample and Stopped, with no TraceError or sampling outage. Separate
full/compact anchors persisted and ordinary settings SHA256 stayed unchanged.
Evidence: `artifacts/parity-reopen/gui-profile/validation.json`. This is functional
reopen acceptance, not another sustained performance benchmark. The status-item
menu's individual command selection was not exercised by the native UI tool;
its model commands have headless coverage, while native close/minimize/reveal
and application Quit behavior were exercised directly.

Final source validation reports 632 passing tests (one opt-in native control
fixture skipped), 15 Python tooling tests, 805 matching English/Spanish catalog
keys with zero audit errors, and zero build warnings/errors. Package smokes pass
resource, IPv4/IPv6 endpoints, exact-byte traffic, launchd, application
registration, process-resource inspection and hardware on arm64. Both 0.22/build51
archives pass strict ad-hoc signature, ZIP integrity and SHA256 checks; metadata
requires macOS 15. Intel execution is skipped explicitly on this arm64 host.
Checksums/metadata: `artifacts/parity-reopen/final-package/validation.json`.

## German localization — 0.23.0/build 52

The German catalog covers every English catalog key, including process/job
confirmations, current native resource semantics, diagnostic privacy text,
Connections rates/totals/coverage, chart/accessibility descriptions and Guide
navigation. 181 exact English-value matches reuse the pinned WinMon German
resources; the remaining text is translated for MacMon. Source resource names and
hash are in `dependencies/winmon-ui/localization-de-provenance.json`.

UiText now selects a catalog by canonical language ID instead of a Spanish-only
branch. System language walks parent cultures (for example de-AT/de-CH → de and
es-MX → es); an explicit selection wins and unsupported system languages fall
back to English. Numeric/date formatting continues using CurrentCulture, so an
English interface does not overwrite German regional formatting. Settings keep
the language choice as a draft until Save; existing binding sources refresh when
it is applied. Only complete catalogs appear in the runtime language choices.

Layout loops now enumerate all enabled languages for chart controls, main/compact
chrome, tables/actions/search, captures, jobs/worker details, connections/traffic,
hardware and Guide/About. The German confirmation row exposed overflow at the
480-pixel process dialog minimum; it now wraps right-aligned actions onto another
line. Tests additionally exercise German settings sections and process details,
regional parent selection, existing labels switching de/es/en, preference
round-trip and byte-for-byte invariant CSV under German numeric culture.

The other seven planned catalogs remain incomplete and are not offered in the
language picker. Headless renders do not establish native text rendering or
assistive-technology acceptance; native German acceptance is recorded below when
observed.

Rendered inspection also found the German Automatic captures navigation caption
clipped in the fixed-width settings sidebar. Navigation captions now use an
optional constrained icon/text grid and wrap; title-bar captions retain their
single-line layout. The settings render test checks caption bounds within the
sidebar in addition to rendering all four sections. At 480 pixels, the process
confirmation action row wraps while keeping Copy, Cancel and Confirm reachable.

The application menu's framework-supplied Services/Hide/Hide Others/Show All/Quit
headers are localized on NeedsUpdate without replacing their native callbacks or
Services submenu. The bundle declares all complete catalog IDs in
CFBundleLocalizations and en as CFBundleDevelopmentRegion; packaging rejects
incomplete catalog key sets/empty values. Tests require the embedded catalog IDs
to match runtime language choices. These keys describe manually managed app
localizations; see [Apple CFBundleLocalizations](https://developer.apple.com/documentation/bundleresources/information-property-list/cfbundlelocalizations)
and [CFBundleDevelopmentRegion](https://developer.apple.com/documentation/bundleresources/information-property-list/cfbundledevelopmentregion).

Final 0.23 source validation reports 641 passing tests (one opt-in native control
fixture skipped), 15 tooling tests, zero warnings/errors and 809 matching keys in
all three catalogs with zero localization audit errors. The renders include 24
German views/variants, including settings, process details/confirmation, workers,
connections, captures, Guide and hardware. The additional navigation wrap check
passed in the subsequent full accepted verification run. Log:
`artifacts/parity-localization-accepted-verify.log`.

The native German walkthrough ran for 123 seconds / 118 observations. It verified
German startup and accessibility names, native application menu headers, wrapped
settings navigation, an English draft canceled without applying, German → English
→ German via Save without restart, and German native process resources,
registration and version/build. Native localized Quit completed normal cleanup.
Every observed traffic sample stayed available; histories never reset; there was
one WindowReady/SamplingStarted/Stopped and no TraceError or sampling outage.
Ordinary settings SHA256 stayed unchanged and the isolated profile saved de.
Evidence: `artifacts/parity-localization/gui-profile/validation.json`.

Both 0.23.0/build52 development archives pass strict ad-hoc signature, ZIP and
SHA256 validation. Both declare de/en/es and en development language, require
macOS 15, and include the private native collectors. Arm64 package smokes pass;
x64 execution is explicitly unverified on this host. Metadata/checksums:
`artifacts/parity-localization/final-package/validation.json`. Seven language
catalogs and their acceptance remain; the overall goal is active. This run did
not change OS language settings or execute a complete VoiceOver interaction pass.

## French localization — 0.24.0/build 53

French adds a complete catalog for launchd controls and workers, native process
resources, endpoint/traffic coverage and byte windows, diagnostics privacy,
captures, charts, accessibility descriptions, settings and Guide/About. It reuses
181 exact English-value matches from the pinned WinMon resource; source identifiers
and hash are in `dependencies/winmon-ui/localization-fr-provenance.json`. The
remaining entries are translated for MacMon. The language picker uses Français;
System resolves fr-FR/fr-CA through their supported fr parent. Unsupported system
language fallback is tested with nl-NL, independently of supported parents.

The existing enabled-language layout loops now cover all four catalogs. French
is also included in minimum-size settings and process-confirmation renders,
current native resource details, preference normalization/round-trip and invariant
CSV checks under fr-FR numeric culture. The first renders revealed clipped left
labels for retention and gauge peak windows. Settings label text now wraps inside
its existing grid column; tests compare rendered text width to the label bounds
in every settings section. No chart ranges, identifiers or metric units change.

Japanese, Korean, Polish, Brazilian Portuguese, Russian and Simplified Chinese
remain incomplete original-plan catalogs. This milestone does not close the goal.

Accepted source checks: 646 passing tests (one opt-in native control fixture
skipped), 15 tooling tests, zero warnings/errors, 810 matching keys in en/es/de/fr
and zero localization audit errors. Rendered inspection covers 24 explicitly
French-tagged views/variants, including corrected monitoring labels, confirmation
actions, workers, captures, connections, hardware and Guide. The glyph-width
check excludes trailing spaces at wrapped line ends. Log:
`artifacts/parity-french-accepted-verify.log`.

Both 0.24.0/build53 development archives pass strict ad-hoc signature, ZIP and
SHA256 checks. They declare de/en/es/fr, en development language and macOS 15
minimum. Arm64 package resource, endpoint, exact-byte traffic, launchd,
registration, process-resource and hardware smokes pass; Intel execution remains
unverified. Metadata/checksums:
`artifacts/parity-french/final-package/validation.json`.

Native French UI acceptance is **pending**: computer use reported the Mac locked
and unable to unlock automatically. The isolated native binary nevertheless
completed its 180-second sampling/timed-shutdown run normally, with one sampler
startup, no diagnostic errors/outage and ordinary settings unchanged. This proves
binary collection under that condition, not French visual/interactive acceptance.
The run and its explicit scope are recorded in
`artifacts/parity-french/gui-profile/validation.json`. The user has been asked to
unlock; no OS language settings or security settings were changed.

While native observation is pending, six remaining candidate catalogs were
refreshed against the current 810-key English catalog and pinned WinMon resources.
Ambiguous exact-English matches remain untranslated instead of picking an
arbitrary resource. Preparation summary:
`artifacts/parity-language-preparation/summary.json`. Japanese has 183 reusable
entries and 80 new draft translations, leaving 547; the drafts are artifact-only
and are not enabled or packaged. The full goal remains active.

## Japanese localization — 0.25.0/build 54

Japanese now has a complete catalog, including launchd confirmation/worker
semantics, native current process resources, traffic coverage and byte windows,
chart/capture navigation, hardware, Guide/About and diagnostic privacy text.
183 entries reuse unambiguous exact English-value matches from the pinned WinMon
Japanese resources; 627 MacMon-specific entries are translated separately. One
ambiguous upstream English-value match remains excluded from reuse. Provenance:
`dependencies/winmon-ui/localization-ja-provenance.json`.

The runtime picker adds 日本語 and System resolves ja-JP to ja. All five catalogs
contain 811 keys with matching placeholders. The regional data test additionally
checks ja-JP numeric culture, native resource labels, grouped representative-PID
scope, language preference normalization and invariant CSV bytes. The capture
control check recognizes Japanese 自動 and 有効/無効 rather than assuming the
short Auto label is identical in every language.

The enabled-language layout tests now include Japanese. Rendered inspection of
minimum-width settings, process confirmation and long Guide text shows readable
CJK glyphs, correct wrapping and reachable actions using this Mac's fonts. There
are 24 explicitly Japanese-tagged rendered views/variants under
`artifacts/parity-japanese/render/`; this is headless rendering, not native window
interaction or a full VoiceOver pass. Native interactive French/Japanese
acceptance remains pending the user's unlock response. No repeated unlock
attempt or OS setting change was made in this milestone.

Source validation: 650 passing tests (one opt-in native control fixture skipped),
15 tooling tests, zero build warnings/errors and zero localization audit errors.
Log: `artifacts/parity-japanese-verify.log`. Remaining original-plan catalogs are
Korean, Polish, Brazilian Portuguese, Russian and Simplified Chinese. The goal
remains active.

Both 0.25.0/build54 development archives pass strict ad-hoc signature, ZIP and
SHA256 verification, declare de/en/es/fr/ja and en development language, and
require macOS 15. Arm64 package collector smokes pass, including controlled
IPv4/IPv6 exact-byte traffic, application registration and native process-resource
inspection. x64 execution is explicitly skipped on this host. Checksums/metadata:
`artifacts/parity-japanese/final-package/validation.json`. No new interactive GUI
run was started while the unlock response remained pending. Korean preparation
has been refreshed to the current 811-key source in
`artifacts/parity-korean/ko-source.json`; it remains outside runtime resources.

## Korean localization — 0.26.0/build 55

Korean adds a complete catalog for process/job controls and observed workers,
current native resource semantics, endpoint/traffic coverage and byte windows,
charts, captures, hardware, Guide/About and diagnostic privacy. 183 entries reuse
unambiguous exact English-value matches from pinned WinMon resources; 628 entries
are translated for MacMon, including the two ambiguous upstream English matches.
Provenance: `dependencies/winmon-ui/localization-ko-provenance.json`.

The picker adds 한국어 and System resolves ko-KR through ko. All six catalogs
have 812 matching keys and preserve format placeholders. The regional details
check covers ko-KR formatting, current native footprint/open-file/nice labels,
representative-PID scope, preference normalization and byte-identical CSV. Capture
status checks now compare full translated prefixes so an enabled word cannot
match inside a disabled label; short labels include Korean 자동.

Enabled-language layout tests include Korean, with 24 explicitly tagged views
under `artifacts/parity-korean/render/`. Minimum monitoring settings, process
confirmation and long Guide content were visually inspected: Hangul glyphs are
readable, labels wrap and actions remain reachable. This is headless rendering
using macOS fonts, not native window interaction or a full VoiceOver pass.
French/Japanese/Korean native walkthroughs remain pending the unlock response.

Validation: 654 passing tests (one opt-in native control fixture skipped), 15
tooling tests, zero build warnings/errors and zero localization audit errors.
Log: `artifacts/parity-korean-verify.log`. Polish, Brazilian Portuguese, Russian
and Simplified Chinese remain incomplete. The full goal remains active.

Both 0.26.0/build55 development archives pass strict ad-hoc signature, ZIP and
SHA256 checks, declare de/en/es/fr/ja/ko with en development language, and require
macOS 15. Arm64 package collector smokes pass, including IPv4/IPv6 endpoints,
exact-byte traffic, launchd inventory, application registration and process-resource
inspection. x64 execution is explicitly skipped on this host. Checksums/metadata:
`artifacts/parity-korean/final-package/validation.json`. No interactive GUI run was
started without an unlock response. Polish preparation is refreshed against the
current 812-key English catalog in `artifacts/parity-polish/pl-source.json` and
remains outside runtime resources.

## Polish catalog — 0.27.0 / build 56

Polish is enabled with 813 matching keys across seven languages. It reuses 184
unambiguous English-value matches from the immutable WinMon 4.0.6 Polish
resources; the source hash and resource map are recorded in
`dependencies/winmon-ui/localization-pl-provenance.json`. The remaining native
MacMon text is translated directly, with consistent capture terminology and
manual translations for the two ambiguous matches. The preparation baseline is
`artifacts/parity-polish/pl-source.json`; future catalogs must refresh that
baseline as keys are added.

Parent-culture resolution covers pl-PL. Polish resource details preserve numeric
culture, process identities and byte-identical CSV; existing labels refresh on
language changes. All enabled-language table/chart/capture/Guide tests include
Polish, and minimum settings/detail/confirmation checks include long Polish
labels. Twenty-four explicitly Polish-tagged renders are under
`artifacts/parity-polish/render/`; settings, Guide and detail/confirmation renders
were inspected. `tools/verify.sh` passes 658 application tests and 15 release-tool
tests, with zero build warnings/errors and zero localization-audit errors. Log:
`artifacts/parity-polish-verify.log`. Brazilian Portuguese, Russian and Simplified
Chinese catalogs remain incomplete. The goal remains active.

The Mac was unlocked for native acceptance. A first isolated French run observed
startup and translated native menu labels, but the UI tool returned stale menu
targets and no screenshot after opening the menu. The process exited normally
through the application shortcut; this does not establish direct menu-command
selection. A fresh isolated run avoided that tool issue and verified French
monitoring settings, saved French→Japanese→Korean→Polish switching, Japanese Guide
text/layout, Korean and Polish Connections, Korean and Polish monitoring settings,
and Cancel preserving Polish after an unsaved English selection. Both runs
ended normally. Their metadata-only validation records are under
`artifacts/parity-polish/gui-profile/` (47 observations over 51.6 seconds) and
`gui-switch-profile/` (117 over 120.4 seconds). Each has exactly one sampler,
available traffic throughout, growing retained histories and no diagnostic
errors. The ordinary settings hash is unchanged. This is targeted native
acceptance, not exhaustive coverage of every localized dialog or native menu
command. Localized property-dialog walkthroughs remain unverified.

The native walkthrough found a translated pin-header label overflowing its
28-pixel column. Process and Connections pin headers now use the existing pin
vector with a complete localized accessible name and tooltip. It also caught
past-tense history-restoration wording in the Japanese, Korean and Polish
setting descriptions; these now describe the option's behavior. The native
records above precede those final display/text corrections.

The final display/text corrections pass the full 658 application tests and 15
release-tool tests again. Both final 0.27.0/build 56 archives validate ZIP
integrity, SHA-256, strict ad-hoc signatures, macOS 15 floor and seven declared
localizations. The Apple Silicon package repeats native endpoint, exact-byte
traffic, launchd, application-registration and process-resource smokes; Intel
execution is not claimed. Records: `artifacts/parity-polish/final-package/validation.json`.
A final native run of that corrected Apple Silicon package verifies the pin
icon's complete Polish accessible name and process properties with footprint,
open files, Unix nice, application role, version 0.27.0 and build 56. It recorded
35 observations over 40.4 seconds, one sampler, available traffic and growing
histories, then quit normally without changing ordinary settings. Record:
`artifacts/parity-polish/gui-final-profile/validation.json`. French/Japanese/Korean
property-dialog walkthroughs remain unverified. The only MacMon crash report
present remains the earlier 12:01 sandbox application-registration abort; no new
report was produced by these native runs.

The next Brazilian Portuguese preparation baseline is freshly generated from
the 813-key English source in `artifacts/parity-portuguese/pt-BR-source.json`,
with 187 unambiguous upstream matches and 626 pending entries. It is not enabled
or shipped as a runtime language.

## Brazilian Portuguese catalog — 0.28.0 / build 57

Brazilian Portuguese (pt-BR) is enabled with 814 matching keys across eight
languages. The catalog reuses 187 unambiguous English-value matches from the
immutable WinMon 4.0.6 resources and supplies 626 MacMon entries plus its autonym.
The source hash and resource identifiers are recorded in
`dependencies/winmon-ui/localization-pt-BR-provenance.json`; preparation uses the
813-key baseline in `artifacts/parity-portuguese/pt-BR-source.json`. The supported
locale is specifically pt-BR: pt-PT retains the unsupported-culture English
fallback. Explicit selection is canonicalized without changing numeric culture.

Brazilian Portuguese joins all enabled-language resource/table/chart/capture/
Guide checks, plus minimum-size settings/details/confirmation checks. Details
preserve process identities, localized numeric culture and byte-identical CSV.
`tools/verify.sh` passes 663 application tests and 15 release-tool tests, with
zero build warnings/errors and zero localization-audit errors. Log:
`artifacts/parity-portuguese-verify.log`. After render review corrected articles
and adjective agreement around Configurações, all 48 localization/settings/
capture tests pass again and regenerate the affected renders. Log:
`artifacts/parity-portuguese-localization-final.log`. Twenty-four explicitly
pt-BR-tagged renders are under `artifacts/parity-portuguese/render/`; settings,
process details, connection details and worker layouts were inspected.

Russian and Simplified Chinese remain incomplete; no partial runtime catalogs
are enabled. The freshly generated Russian preparation baseline is
`artifacts/parity-russian/ru-source.json` (814 English keys, 187 upstream matches,
627 pending entries). The goal remains active.

Both final 0.28.0/build 57 development archives pass ZIP integrity, SHA-256,
strict ad-hoc signature, macOS 15 floor and eight-language Info.plist checks.
Apple Silicon repeats native endpoint, exact 139,264-byte traffic in each
direction/family, launchd, application-registration and process-resource smokes.
Intel is cross-built only; its execution is not inferred. Records:
`artifacts/parity-portuguese/final-package/validation.json`.

The isolated native 0.28 run verifies Portuguese table/pin accessibility,
monitoring settings and process properties with current footprint, open files,
nice, application role, version and build. Saved language changes proceed
Portuguese→French→Japanese→Korean→Portuguese. Reopened native properties in
French, Japanese and Korean show their localized current native readings,
platform caveats, application role and version/build; rendered CJK/Hangul text
is readable. These complete the property-dialog walkthroughs left pending in
0.27. An unsaved English selection is canceled and preserves Portuguese. The
run exits normally through application Quit. It records 146 observations over
150.9 seconds, exactly one sampler, available traffic throughout, retained
histories without resets, no diagnostic errors and an unchanged ordinary
settings hash. Evidence: `artifacts/parity-portuguese/gui-profile/validation.json`.
These are targeted dialog and language-workflow checks, not exhaustive
acceptance of every operating-system menu or hardware scenario. Direct native
menu selection and external hardware/signing gates remain as documented.

## Russian catalog — 0.29.0 / build 58

Russian is enabled with 815 matching keys across nine languages. The catalog
reuses 186 unambiguous English-value matches from pinned WinMon 4.0.6 resources,
with one context-adapted memory-pressure label, 627 MacMon translations and the
Russian autonym. The ambiguous process
count uses a count-neutral label; dynamic minute counts use an abbreviation to
avoid incorrect Russian inflection. Immutable source hash and resource map:
`dependencies/winmon-ui/localization-ru-provenance.json`. Preparation baseline:
`artifacts/parity-russian/ru-source.json` (814 English keys).

All enabled-language chart/table/capture/Guide checks include Russian; minimum
settings/detail/confirmation checks cover its longer labels. Parent resolution
covers ru-RU; details preserve numeric culture, exact process identities and
byte-identical CSV. `tools/verify.sh` passes 667 application tests and 15 tooling
tests with zero build warnings/errors and zero localization-audit errors. Log:
`artifacts/parity-russian-verify.log`. Twenty-four explicitly Russian-tagged
renders are under `artifacts/parity-russian/render/`; Connections, process
details, monitoring/capture settings and Guide layouts were inspected.

Simplified Chinese remains incomplete. Its fresh preparation baseline is
`artifacts/parity-chinese/zh-Hans-source.json`: 815 English keys, 189 unambiguous
upstream matches and 626 pending entries. This draft is not a runtime catalog.
The goal remains active.

The first isolated Russian native walkthrough verifies process table/pin
accessibility, process properties (current footprint, open files, nice, role,
version/build), Guide, monitoring settings, saved Russian→English→Russian
switching and cancellation of an unsaved English draft. It quits normally after
120 observations over 126.5 seconds, with one sampler, available traffic and
retained histories without resets. Ordinary settings are unchanged. Record:
`artifacts/parity-russian/gui-profile/validation.json`. This run precedes final
wording corrections found during the walkthrough.

The Russian Guide now uses the same Подключения name as the reused tab label.
Russian and Polish Normal statuses are adapted from WinMon's PriorityNormal
resource to memory pressure; provenance records these as context adaptations
instead of exact reuse. Polish critical-pressure agreement is corrected, and
the sorting descriptions avoid imposing one grammatical case on table and
column names. All 52 localization/settings/capture checks pass after these
text-only corrections; affected renders are regenerated. Log:
`artifacts/parity-russian-localization-final.log`.

Both final 0.29.0/build 58 development archives pass ZIP integrity, SHA-256,
strict ad-hoc signature, macOS 15 floor and nine-language Info.plist checks.
Apple Silicon repeats native endpoint, exact-byte IPv4/IPv6 traffic, launchd,
application-registration and process-resource smokes. Intel is cross-built only.
Records: `artifacts/parity-russian/final-package/validation.json`.

A final native run of the corrected package confirms Нормальное in memory
pressure and the corrected sorting accessible names. The Guide uses the same
Подключения name as the tab, and its scrolled Show me action visibly opens
Connections from Processes with live rates and totals. The run records 31
observations over 34.8 seconds, one sampler, available traffic throughout, no
history resets or diagnostic errors, and unchanged ordinary settings, then
quits normally. Record: `artifacts/parity-russian/gui-final-profile/validation.json`.
Direct native status-menu command selection and the documented external
hardware/signing gates remain outside this targeted acceptance.

## Simplified Chinese catalog — 0.30.0 / build 59

Simplified Chinese (zh-Hans) completes the original eight additional catalogs.
All ten enabled languages have 816 matching keys. Chinese reuses 189
unambiguous English-value matches from pinned WinMon 4.0.6 resources, adding
626 MacMon entries and the autonym. Source hash and resource map:
`dependencies/winmon-ui/localization-zh-Hans-provenance.json`; preparation uses
the 815-key baseline in `artifacts/parity-chinese/zh-Hans-source.json`. References
to Connections, Workers, Monitoring and Not attributed match the reused labels.

Culture checks resolve zh-CN/zh-SG through zh-Hans, preserve English fallback
for zh-TW, and allow explicit Simplified Chinese selection. Details preserve
numeric culture, exact process identities and byte-identical CSV. All enabled-
language chart/table/capture/Guide checks and minimum settings/detail/confirmation
checks include Chinese. Twenty-four explicitly zh-Hans-tagged renders are under
`artifacts/parity-chinese/render/`; monitoring settings, Guide and process details
were inspected for readable glyphs and wrapping.

The full verification passes 674 application tests and 15 release-tool tests
with zero build warnings/errors and zero localization-audit errors. It passes
again after adding count-only diagnostic fields for a final sustained Jobs-worker
measurement: inventory count/freshness, row/inline-worker/expanded-job counts and
the Include workers flag. These are read from existing in-memory UI state only
when explicitly profiling; no job labels, PIDs, paths or addresses are added to
the diagnostic samples. Log: `artifacts/parity-chinese-verify.log`.

The final scope audit found that earlier sustained runs predate later Jobs UI
changes. A final-build Jobs-worker/30-minute-retention run remains needed; the
original hardware/signing gates are still distinct from available machine checks.

### Rosetta traffic clock-domain defect found during final acceptance

Installed Rosetta allows additional x64 execution on this arm64 host; it does not
replace physical Intel acceptance. The first final x64 smoke sequence passed
runtime/resources/endpoints/launchd/application-registration/process-resources/
hardware, but its traffic fixture observed 131,072 instead of 139,264 bytes in
each direction: exactly the UDP portion was missing. The failure is preserved in
`artifacts/parity-completion-audit/rosetta/validation.json` with the pre-fix
executable hash.

A dual-architecture clock probe confirms native Mach timebase 125/3 and Rosetta
1/1, while hw.tbfrequency reports 24,000,000 in both. XNU nstat descriptors use
kernel mach_continuous_time timestamps, so comparing them directly with the
translated process clock made newly created UDP sources appear older than the
sampler. The transport now converts continuous raw nanoseconds to kernel ticks
using hw.tbfrequency, with UInt128 intermediates and fail-closed zero/overflow
handling. Ownership/lifetime/UUID checks and counter-baseline rules are preserved.
Probe source/output: `artifacts/parity-completion-audit/clock-probe*`. Primary
references: [Apple architectural timing guidance](https://developer.apple.com/documentation/apple-silicon/addressing-architectural-differences-in-your-macos-code),
[XNU nstat descriptor timestamps](https://github.com/apple-oss-distributions/xnu/blob/main/bsd/net/ntstat.c),
and [XNU hardware timebase](https://github.com/apple-oss-distributions/xnu/blob/main/bsd/kern/kern_mib.c).

The 20 focused traffic tests, including real loopback traffic and new conversion/
long-uptime/fail-closed cases, pass. The full suite then passes 678 application
tests and 15 tooling tests with zero warnings/errors and zero catalog-audit
errors. The additional Rosetta runtime retest and sustained scenario are still
pending at this point.

The isolated Chinese native walkthrough verifies table/pin accessibility,
process properties with footprint/open files/nice/role/version/build, monitoring
settings, saved Chinese→English→Chinese switching and cancellation of an unsaved
English draft. It quits normally after 111 observations over 115.8 seconds, with
one sampler, available traffic and growing histories; ordinary settings are
unchanged. Record: `artifacts/parity-chinese/gui-profile/validation.json`. A final
Usage-tab wording correction subsequently passes 64 focused localization/Guide/
settings/capture checks (`parity-chinese-localization-final.log`).

The corrected x64 bundle passes all eight smoke commands under installed Rosetta.
Both IPv4 and IPv6 now report exactly 139,264 received and sent bytes in the
controlled fixture. Record: `artifacts/parity-completion-audit/rosetta-clock-fixed/validation.json`.
This verifies x64 execution under translation, not physical Intel. Both final
archives pass strict ad-hoc signatures, ZIP integrity, SHA-256 and ten-language/
version/build/macOS 15 metadata checks; executable hashes are recorded in
`artifacts/parity-chinese/final-package/validation.json`. No Developer ID
Application identity is available in the rechecked public identity metadata
(`artifacts/parity-completion-audit/platform-gates-final.json`); private keys were
not exported or accessed.

The final appearance audit compares all 34 raw palette color branches and all
12 finish names with the pinned WinMon source; they match. Native solid surfaces
and contrast adjustments remain intentional platform adaptations. The immutable
MonCore .8 feed and every target in all three lock files still match. Records:
`artifacts/parity-completion-audit/appearance-audit.json` and `dependency-audit.json`.
The original full plan is preserved in `original-plan.txt` in that directory.

A 2,100-second final-build Jobs-worker run with 1,800-second retention, Top 20,
traffic and worker totals enabled is running in
`artifacts/parity-completion-audit/gui-profile-jobs/`. Its manifest pins the
immutable executable hash. A temporary idle-sleep assertion lasts only while
that process runs. The Mac is locked at the attempted UI confirmation; unlocking
has been requested to confirm/expand the workload. Do not infer visible rendering
or inline expansion from settings alone. The run remains live; its final
measurements and environment limitations have not yet been accepted.

At approximately 21:43 UTC the user unlocked the Mac. Native accessibility and
screenshots confirm Jobs selected, Top 20, CPU sorting, worker totals enabled,
chart collapsed, activity visible and 509 loaded jobs in the current context.
The populated ChatGPT worker tree was expanded: the host and 37 observed
descendants expose separate resource/history rows. A prior click also expanded
an empty worker tree while CPU sorting changed row order. Diagnostics will
provide precise expanded-job and inline-row counts over time; screenshots alone
do not establish the entire duration. The same isolated profiling process
continues without restart. TextEdit currently shows an Open panel rather than
a problem report; the earlier documented crash and subsequent native fixes are
not evidence of a new failure in this run.

The final 2,100-second run exited normally (2,098 diagnostic observations,
one sampler, traffic available and Jobs inventory fresh throughout). Resource
history reached its 1,800-sample cap, but connection history hit its 100,000-entry
budget at 1,448 seconds and ended with 1,156 observations. Memory acceptance
failed: resident memory grew from 313.7 MiB at 300 seconds to 4,252 MiB at 2,100
seconds; managed memory reached 3,906.9 MiB. Growth accelerated after inline
expansion. This result is a failure requiring investigation, not accepted
sustained validation. The exact result and analysis are preserved under
`artifacts/parity-completion-audit/gui-profile-jobs/validation.json`.

A focused headless regression repeatedly replaces expanded worker rows and
collects all 379 tracked replaced objects after 120 refreshes. A separate native
400-second investigation collects two managed heap snapshots successfully;
worker visuals/controls accumulate despite a stable 20 current Jobs rows.
The subsequent `dotnet-dump` heap attempt was unsuccessful: macOS denied
`task_for_pid` for the ad-hoc process and no core file was produced, despite the
tool reporting success. Its forked diagnostic child (PID 40582, parent 40473)
then crashed during pre-exec exit in PowerLog/log creation. Report incident
`E063E556-6566-45E4-9D95-5EC01C4433BB` at 16:09 is this diagnostic child,
not the still-live MacMon parent. The user saw that crash alert. Do not retry
native dump collection against this bundle; use the successful managed snapshots.

## Jobs visual lifetime correction — 0.30.1 / build 60 (under validation)

Managed heap graph traversal finds retained inline workers through native
accessibility peers and their former visual trees. The two snapshots contain
840 then 2,101 worker objects and 12,238 then 25,543 server draw-list visuals,
while only 20 current Jobs row models remain. The 400-second native investigation
ends normally with 1,417.5 MiB resident and 1,366.7 MiB managed memory.
Type-only paths are preserved in `heap-investigation/worker-root-paths.txt`.

Reusing only worker item arrays does not preserve controls: a new regression
detects their parent rows recreating the nested visual tree. Build 60 instead
uses stable observable Jobs rows and collection moves for sorting. For unchanged
exact worker lifetimes, order and tree positions, it updates the existing worker
models/readings in place. Topology or lifetime changes replace the affected worker
source; removed Jobs rows leave the displayed collection. No historical process
sample or inventory is mutated. The visual identity regression verifies the same
worker Border survives refresh, its CPU text updates, and PID reuse replaces the
old worker source. A collapse/collection regression verifies worker visuals can
be collected while the Jobs view stays open. Native memory acceptance is still
pending and the goal remains active.

The 0.30.1 stable-row prototype's early native heap contains 43 worker models,
but its five-minute snapshot contains 805 and 21,629 server draw-list visuals.
Replacing the whole nested source when any worker lifetime changes still
retires many unchanged visual trees. Build 61 keeps an observable worker list
and applies additions, removals and moves by exact process lifetime. Surviving
workers update their readings and depth in place. A reused PID replaces only
its old lifetime; the host visual survives. Job context menus snapshot the
original immutable job before any subsequent row refresh can occur, and reject
an action if that lifetime is gone. Twenty-one focused Jobs tests pass; native
and release acceptance of build 61 is still pending.

The build 60 prototype completed 500 seconds with a populated worker tree in
426 observations, fresh Jobs throughout, one sampler and available traffic.
Median resident memory over seconds 200–280 was 406.5 MiB versus 819.4 MiB in
build 59's shorter heap investigation. The remaining accumulation of detached
visuals made that a partial correction. Both investigations include managed
heap collections and other development activity, so these are not controlled
CPU measurements. See `worker-stable-profile/comparison.json` in the audit.

Build 61 passes 682 application tests with the native disposable launchd test
enabled, 15 tooling tests and the catalog audit, with zero build warnings or
errors. Both development archives pass ZIP integrity, executable identity,
strict ad-hoc signatures and version/build/macOS 15/ten-language metadata.
All eight x64 smoke checks pass under Rosetta, including exact directional
IPv4/IPv6 fixture bytes. Physical Intel and release signing gates remain as
documented. Evidence: `worker-reconcile-verify.log` and
`worker-reconcile-package/validation.json` in the audit.

The build 61 Apple Silicon package started a fresh 2,100-second isolated
profile at 22:26:23 UTC with 1,800-second retention, Jobs Top 20, worker totals,
per-app traffic and a collapsed chart. A populated worker tree was confirmed
expanded on screen immediately after startup. The run is live and pinned to
its validated executable hash; there are no managed heap collections in this
run. Record: `final-jobs-rollover/run.json` and `ui-observation.json` in the audit.
The run completed 2,100 observations over 2,100.6 seconds and exited normally.
Job inventory was fresh throughout. Populated inline rows appeared in 2,013
observations, starting eight seconds after sampling began, with up to 43 rows.
Traffic stayed available and resource history held 1,800 samples throughout
the last five minutes. Connection history hit its entry budget at 1,218 seconds
and ended with 1,081 samples. Peak resident memory was 875.8 MiB, compared with
4,252 MiB on build 59. The median rose from 856.4 to 873.0 MiB between the first
and last 100-second windows after rollover. Final-window CPU averaged 6.33% of
one core. The ordinary settings hash matched. These measurements cover one
35-minute run and five minutes after the resource history reached capacity.
See `final-jobs-rollover/measurements.json` in the audit.

A separate build 61 menu session completed 237 observations over 240.8 seconds
with the native exporter available throughout. The desktop tool exposed the
application menu only, including after the status-menu focus shortcut. The
window stayed visible throughout the test. Direct status-item selection still
needs the manual check in RELEASING.md. See `build61-native-menu/validation.json`
in the audit.

The focused exporter regression invokes the callback that Avalonia uses for
menu item selection and checks that all seven items dispatch their matching
MacMon actions. The test passed. The manual check covers selecting commands
from the visible macOS status item. See `menu-exporter-dispatch-test.log` in the
audit.

## Current WinMon core migration — December 4, 2026

MonCore now targets WinMon 5.8.3 at `ba9e9a3e6558bada2e53f581d100d552a52113b3`.
The saved portability patch passes 1,603 portable tests from a clean pinned
bootstrap. MacMon's migrated source passes 682 tests with one explicit gallery
skip, the 15 release-tool tests, localization audit, dual-architecture C layout
checks and native smokes (including the exact 139,264-byte IPv4/IPv6 traffic
fixture in each direction). Final locked-package verification is tracked in
PARITY-STATUS.md.

Headless UI fixtures now use a temporary AppSupport profile, preserving the
user's real preferences and avoiding retention/range failures caused by a saved
two-minute setting. The Jobs layout fixture explicitly allocates its dashboard
split. A disk capture regression now requires a fresh consecutive hold after a
six-second gap, matching current MonCore's recovery behavior.

The existing 850-process, six-observation microbenchmark compared the previous
4.0.6-macos.8 package with current 5.8.3 source on this M2 Pro. Across seven batches
of 500 operations, grouped-ranking median changed from 171.30 to 90.92 µs
(37,219 to 37,216 bytes), and Usage from 12.26 to 13.21 µs (32 bytes unchanged).
The sub-microsecond Usage increase accompanies upstream accounting changes and
is below one microsecond per one-second update in this workload; it does not
establish whole-app CPU, native collection or sustained retention performance.
Raw local runs: `/private/tmp/macmon-core-perf-before.log` and
`/private/tmp/macmon-core-perf-after.log`. Re-run whole-app retention acceptance
when the new history/incident features land. No Windows runtime or Store checks
were executed in this migration.

## History investigations and saved incidents — 0.31.0/build 62

`IncidentWorkspace` freezes at most 3,600 retained observations and exactly aligned
traffic frames. `HistoryWindow` exposes CPU/memory/disk/network/GPU selection,
peak navigation, a keyboard-accessible timeline, before/during/after comparisons,
observed traffic and conservative process lifecycle differences. A single modeless
owned window holds one frozen investigation; the main MonitorSession continues sampling.
History has header modes for Detailed history, Longer trends and Saved incidents.
The comparison ListBox uses explicit process/PID/before/during/after/change columns;
the selected-moment table uses MonCore contributors and exactly matched captured
network readings, preserving missing values. Tables scroll horizontally on narrow
windows. `TrendsView` shares the trend presentation with the standalone wrapper.
The main window supplies a refresh callback that captures current retained samples
within the investigation context, traffic and the trend archive. Refresh preserves
metric and retained sample identity, falling back to the latest observation after
eviction; an opened recording returns to current history. Saved mode refreshes
only the library, and opening a file selects Detailed history. Empty refreshes
clear all prior comparison, contributor, traffic and lifecycle content.

`TrendChart` exposes minute selection through pointer input, Left/Right and
Home/End. `TrendsView` preserves selection by UTC minute across range/metric/archive
changes and presents the selected value, peak, observed seconds and UTC offset.
`HistoryTrendNavigation` maps all exposed metrics to the detailed resource and
matches peaks by UTC ticks, raw value and nonempty device identity. Legacy buckets
without a peak time can select a real reading within that minute. Gaps and ambiguous
clock/source buckets cannot supply observations. Expired peaks search at most the
newest 200 visible `.mmincident` bundles on a worker; bad files are skipped.
Selection, mode changes and window closure cancel searches so stale results cannot
replace the investigation. Saved previews use a cancellable, serialized background
read and show selected time, metric/trigger target and coverage without loading the
bundle into the active workspace. Expected read failures remain visible as preview
status. Neither operation restores live process actions or invents missing data.

`IncidentSaveDialog` adapts WinMon's four save ranges, filename validation,
location picker and explicit replacement confirmation. History freezes the recording
before opening the dialog and writes the selected range on a worker, using MonCore's
validated atomic `Save(path, overwrite)` operation. A newly created destination
cannot be replaced when the dialog approved a new file. The default is MacMon's
incident library; the last chosen folder is remembered and added to discovery for
that History window. Export retains its native picker and full-recording behavior.
`IncidentSaveRange` walks contiguous observations around the saved selection, using
the recording's own monotonic frequency (wall time only when monotonic timestamps
are absent), rebases selection, preserves gaps/process/traffic/trigger metadata,
filters event messages to retained wall-clock bounds, and keeps disk traces only
when their complete window is retained. All-range saves preserve the original
recording. Save/Cancel and failed writes never replace the active workspace.

`HistoryWindow.Shortcuts` handles exact Meta+S, Meta+O and unmodified Escape
on the tunneling key route, before chart and editor handlers. Save/Open invoke
the existing asynchronous actions and share their availability/busy guards.
A window-scoped native File menu exports the same Meta gestures so macOS does
not route History's Open command through the main window. Menu availability is
refreshed on operation/selection changes and native menu updates. Visible owned
dialogs block History commands; Escape in the save child remains its Cancel action.
Closing while an asynchronous picker is pending discards any later selection.
Toolbar tooltips and automation accelerators expose the gestures, and keyboard
shortcut help includes a translated History-specific line.

History's Events rail defaults to collapsed, matching WinMon, and remembers its
collapse state and width ratio in `MacPreferences`. The expanded sidebar groups
native crash/hang reports by application and termination reason (versions do not
split groups). Event selection, group selection and chart markers share MonCore's
wall/monotonic time mapping; readings more than two seconds away do not acquire an
invented selection, and ambiguous intervals remain marked approximate. Native
report PIDs are never promoted into process lifetime identities or live actions.

`MacHistoryEventReader` reads user/system `Library/Logs/DiagnosticReports` folders
and their Retired folders, plus a `log show --style ndjson` query for error/fault
entries over the frozen interval. Reads are unprivileged and off the UI thread.
The query uses argument-list parameters, a three-second subprocess deadline and
1 MiB output limit; the collector has a five-second budget and the UI a six-second
deadline. Diagnostic scanning reads the newest 512 files across its folders, with directory
metadata enumeration capped at 4,096 entries per folder, 4 MiB per report and
16 MiB total. Each source retains at most 250 events; shared incidents allow 500.
Unreadable/malformed sources, timeouts and collection limits are explicit. Valid
partial results survive a failure of the other source. Missing folders or empty
results only describe available records, not absence of crashes.

The parser follows [Apple's JSON crash format](https://developer.apple.com/documentation/xcode/interpreting-the-json-format-of-a-crash-report):
IPS files contain a metadata object followed by report JSON; only type 309 is
classified as a crash, using `captureTime` rather than the tracking timestamp.
Nonfatal/simulated records remain diagnostics. Legacy `.crash` and `.hang` headers
are supported; `.spin` requires an explicit hang event. Generic type-288 stackshots
are not classified as crashes or hangs. See also [Console report categories](https://support.apple.com/guide/console/view-reports-cnsl664be99a/mac)
and the installed `log help show` / `log help predicates` documentation.

Compact schema-1 `MacCrashSummary` JSON is carried in the existing event message
under the reserved `macOS DiagnosticReports` provider. Messages stay within the
shared 300-character bound, without raw stacks or executable paths. The transport
retains the shared `WindowsEvents` property and its Application/System coverage
keys for compatibility; Mac UI labels them Diagnostic reports/Unified log. Native
records leave Windows crash signatures and Windows lifetime fields unset. Frozen
workspaces retain these events for Save/Export; completed reads may enrich a save
snapshot before writing, without changing its frozen process/selection data.
Opening a saved incident never re-queries local logs. Refresh, load and close cancel
pending reads and discard stale results. Copy details formats native summaries as
readable text rather than exposing the transport JSON.

`DiskIoInspection` and `HistoryWindow.DiskIo` add a Disk I/O detail tab with
selected-observation, centered ±15-second and entire-recording windows. Native
process rates already come from lifetime-verified `proc_pid_rusage` disk counter
deltas ([Apple's rusage fields](https://developer.apple.com/documentation/kernel/rusage_info_v2));
retained `ProcessUsage` contains only their combined rate. Device read/write rates
remain independent observations grouped by retained device label and slot.
The view therefore does not fabricate process read/write splits, operation counts,
file paths or per-device attribution. [Apple documents privileged `fs_usage` tracing](https://developer.apple.com/library/archive/documentation/Performance/Conceptual/FileSystem/Articles/FileSystemCalls.html);
this unprivileged monitor does not start that collector or silently substitute its
sampled estimates for operation traces.

Process groups use lifetime domain/token/PID plus ordinal executable path. Known
zero remains distinct from null/invalid rates. Means are sample means, peaks are
observed maxima, and estimated bytes integrate known rates over valid recorded
intervals (greater than zero and at most 2.5 seconds), clipping the left boundary of a centered window. Gap
samples and intervals following gaps or discontinuities cannot contribute estimated
bytes. Omitted/compacted process rows and missing readings are reported. At most
128 lifetime rows are displayed, ordered by mean I/O; device rows do not supply
an attribution denominator. Older recordings without valid interval durations can
still show retained rates but cannot acquire invented byte totals.

Analysis is lazy until the tab is opened or Copy details is requested and cached by
workspace, selection, range, source and language. Entire-recording results do not
recompute on selection navigation. Save/Export preserve the underlying observations;
opening or trimming an incident derives the view from its retained subset. Existing
`IncidentDiskTrace` payloads show their original volume/time, attributed/observed
operations and bytes, boundaries, losses and partial status. Unavailable traces do
not display fabricated zeros. These payloads keep the shared source-system volume
semantics; native sampled counters are never encoded as Windows ETW traces.

Imported observation timestamps display in the current local time zone.

`IncidentRecording` provides the shared versioned, bounded, gzip JSON format
under the Mac `.mmincident` extension. Writes validate before atomic replacement;
loads validate size, decoded budget, ordering and selection, and normalize the
source Stopwatch frequency. Library saves use unique names under Application
Support/MacMon/Incidents; export is an independent native save-picker operation.
Opening a file never restores live sampling or an actionable process selection.
Legacy automatic text reports and Mac history format remain separate.

MonCore 5.8.3-macos.6 validates network segments by lifetime domain, attribution
path and image UUID. Native incident comparison distinguishes paths across exec
and excludes inactive earlier-image rates; Windows lifetime grouping is preserved.
The clean bootstrap passes 1,604 portable tests. Five Mac regressions cover frozen
history eviction, durable save/reopen with Unix identity/selection, atomic failure,
and navigation/rendering across all ten languages in both light/dark themes.
Rendered English, German and Japanese layouts were inspected at 800×640.
Full verification and native acceptance are tracked in PARITY-STATUS.md.

Native acceptance on the isolated ad-hoc arm64 package: title-bar History opened
an investigation; Save incident produced a 145,035-byte bundle; Saved incidents
listed it; Open restored the selected comparison and captured per-app traffic.
The native walkthrough exposed Copy details remaining disabled after reload;
that state is fixed and covered by the async reload/error regression. Invalid
compressed files now report an error without replacing the open investigation.
The initial full feature run passed 686 Mac tests (1 gallery skip); final checks
include the additional reload regression.

History microbenchmark (M2 Pro, 3,600 observations × 128 retained process rows,
460,800 process references, compacted/partial native inventories): seven warmed
batches measured median capture 0.793 ms / 807,296 allocated bytes and comparison
0.640 ms / 408,984 bytes per selection. The snapshot retains immutable process
payloads rather than copying all rows. This measures frozen UI analysis, not a
new sampling path. Raw local output: `/private/tmp/macmon-history-performance.log`.

Final 0.31 checks: Release build with zero warnings/errors, 687 Mac tests passed
(1 explicit gallery skip), 841 matching localization keys with zero audit errors,
15 release-tool tests, dual-architecture layouts and all native smokes passed.
The isolated native diagnostic process was stopped after the walkthrough.

## Recovery and targeted automatic incidents — 0.32.0/build 63

`HistoryCheckpointWriter` schedules a bounded resource/process-history snapshot
about once per minute on the UI context, then writes it in the background. One
write can be pending; unrelated settings saves do not postpone the cadence.
Disabling retained history orders deletion after any in-flight write. Shutdown
awaits the checkpoint before its final save/delete. Unsupported recovered files
remain protected through the existing writable-history contract. This checkpoint
uses Mac history, not the Windows restart serializer; it does not restore socket
inventories or old traffic sessions.

`AutomaticIncidentRecorder` retains up to 30 seconds before the measured peak
through 30 seconds after the firing sample. It preserves the uncompacted peak,
exactly aligned native traffic and trigger metadata. Eight incidents can gather
context and eight writes can queue; one worker saves bundles serially. Closing or
disabling capture finishes pending incidents with the observations collected so
far. Bundles live under the text-report folder's Incidents subdirectory and are
listed alongside manual saves in History. Automatic retention keeps 200 owned
bundles and preserves manual library filenames and malformed/unrelated files.
Existing text report ownership, retention and notification behavior is retained.

Native scoped CPU/memory/network readings use exact executable paths or loaded,
case-sensitive Job labels. Memory thresholds are resident MiB. Job attribution
requires inventory observed no later than the source sample and within 15 seconds,
an exact native lifetime, one matching label and an unshared host PID. Workers
are excluded. Job rules keep discovery polling while their tab is inactive,
without rebuilding hidden rows. Network rules require every targeted member's
current exact-path/lifetime rates and an available native traffic session;
unavailable readings break the hold. MonCore 5.8.3-macos.6's optional scoped-reading
delegate preserves shared duration/gap/cooldown/hysteresis behavior; its clean
bootstrap passes 1,605 portable tests.

Native isolated arm64 acceptance saved an 80,222-byte periodic checkpoint and a
358,787-byte CPU-triggered incident containing 32 observations and 30.000 seconds
of post-trigger context, including 32 traffic observations. The test killed only
its diagnostic child after the checkpoint completed. Restart exited normally and
its first diagnostic tick already had 62 restored/current resource samples,
growing to 91; restart peak resident memory was 488.9 MiB. This is a short recovery
run, not sustained retention acceptance. Evidence and the tested app hash are in
`artifacts/parity-5.8.3/native-recovery-c54e00f7/validation.json`.

Deterministic regressions cover recovery without orderly close, disabling during
an in-flight write, failure preservation, pre/post context, bounded pending work,
shutdown completion, automatic retention, exact-path resident/CPU accounting,
stale/future/shared/reused Job hosts, native exec/domain traffic, inactive-tab
Job discovery and settings round trips. Targeted controls render across all ten
languages in light/dark themes; English/Japanese examples were inspected.

Final 0.32 verification: zero build warnings/errors, 699 Mac tests passed (one
explicit gallery skip), 860 matching localization keys with no audit errors,
15 release-tool tests, dual-architecture layouts and all native smokes passed.
Repeat the explicit recovery integration (about two minutes; fresh owned profile,
only its own test child is killed) with:

```sh
python3 tools/verify-recovery.py --bundle artifacts/osx-arm64/MacMon.app --output artifacts/native-recovery
```


## Durable Usage and resource archives (0.33)

`LongTermHistory` records only uncompacted `LiveSampleRecorded` observations; restored
resource samples never replay into accounting. Daily Usage retains 35 calendar days
in the persisted time zone and exact executable-path policy. Its boot epoch resets
only lifetime deduplication across reboots, preserving accumulated totals. Unknown
boot identity uses a fresh session epoch. Seven-day resource trends retain bounded
UTC minute aggregates, source identity, observed time and discontinuities. No Windows
commit/paging or unavailable native thermal metrics are mapped to different Mac readings.

Each archive has an independent exclusive profile lease, an asynchronous minute
checkpoint and a final orderly checkpoint. Invalid or locked archives are preserved
and reported. Disabling trends waits for the queued write before clearing its file.

Recent history additionally stores a bounded portable investigation sidecar keyed by
SHA-256 of the resource archive. A write lease makes pair reads/writes coherent; a
stale sidecar never joins a different resource snapshot. Core gzip decoding is bounded
and rejects invalid identities and readings before replacement. The resource archive’s
exact key mapping rebases Usage keys without rewriting native process-network clocks.
Only a verified same-boot subset is restored into the session’s investigation context.
The same correlated pair is included in the single-use updater handoff.

UI coverage checks use intentionally different session/archive totals, missing period
endpoints, both trend ranges, and unavailable metric data. Ten-language light/dark
renders cover Trends and minimum/default Usage tables.

0.33 validation: clean pinned core bootstrap passed 1,610 portable tests;
`tools/verify.sh --smoke` passed 706 Mac tests (one explicit gallery skip),
15 release-tool tests, 909-key localization audit and native resource/endpoint/
exact-byte traffic/launchd/identity/hardware smokes. Final targeted archive,
copy-header, update-handoff and minimum-toolbar checks passed 20 tests.

Native archive crash/restart evidence:
`artifacts/parity-5.8.3/archive-native/native-recovery-6f8a35b4/validation.json`.
The tested executable SHA-256 was
`8e47c22853ac5b40cf53952865fd374d9bb07d850a64f0c11c4904d54db91a93`.
Before forced stop it saved 61 correlated investigation frames, two resource minute
buckets and 59.999 seconds of daily Usage. Restart started with 62 resource samples
and ended with 91, extending daily Usage to 88.998 seconds; peak resident memory
was 424.36 MiB. The automatic incident retained 33 observations including native
traffic and 30.9995 seconds after trigger. This validates storage/recovery in the
ad-hoc arm64 package; final toolbar sizing, localized gap labels and copy headers
were subsequently checked by focused UI tests. It does not establish signing,
physical Intel, older-macOS or sleep/wake acceptance.


## Opt-in latency observations (0.34)

`MacNetworkProbeSampler` adapts the WinMon 5.8.3 source at
`src/MonCore.Windows/Monitoring/NetworkProbeSampler.cs` (MIT, pinned revision
`ba9e9a3e6558bada2e53f581d100d552a52113b3`). Its scheduling regressions derive
from the corresponding Windows test file. The macOS adapter owns this collector;
no Windows/native dependencies enter MonCore. It starts no task for an empty target
list, keeps one background request, rotates at a five-second global interval, and
consumes a completion once. Target revision invalidation also discards a pending
result when the user disables then re-enables the same targets between samples.
Cancellation never blocks the sampling/UI path.

Targets are optional, at most three unique hostnames or addresses, and validated
again before configuring the source. No traffic observation or latency option
enables the other. ICMP follows the system route, not the selected interface;
timeout, unavailable and reply are distinct. Timeline lookup uses host monotonic
time, excludes future/stale results and stops at an observation gap. Minute trends
keep the core’s independent per-target outcome/latency aggregates.

Mac history format 5 adds validated probe target/outcome/latency fields and still
reads formats 1–4. Incident bundles already use the core probe validation/schema.
`--probes-smoke` is internal loopback-only native release validation.
`tools/verify-probes.py --bundle artifacts/parity-5.8.3/package/osx-arm64/MacMon.app
--output artifacts/parity-5.8.3/probe-native` launches two marked disposable profiles,
only probes IPv4/IPv6 loopback, and verifies enabled observations persist into
incidents/minute trends while the disabled profile records none. It terminates
only its own child processes on failure.

0.34 validation: 721 Mac tests passed (one explicit gallery skip); complete native
smokes, 15 release-tool tests and 919-key localization audit passed. Probe settings
and frozen History rendered in ten languages and both light/dark appearances;
English controls/explanation and Japanese probe History inspected. Native packaged
acceptance evidence is
`artifacts/parity-5.8.3/probe-native/native-probes-4217cd7f/validation.json`.
Executable SHA-256:
`1684f17df5287c0610416674bc8815a09e0b92eb30fd6743927d76439dc433ef`.
Both disposable profiles exited normally after 45 seconds. Disabled retained zero
probe readings/minutes; enabled retained six incident readings and eight replies
across four per-target minute entries, exclusively `127.0.0.1` and `::1`.
This confirms loopback opt-in behavior and retention; external gateway/DNS targets
and physical network failures were not exercised.


## Named palette library (0.35)

Custom palette models/file rules adapt WinMon 5.8.3
`Preferences/CustomChartPalette.cs`, `NamedChartPalette.cs`, `ChartPaletteFile.cs`
(MIT, pinned revision `ba9e9a3e6558bada2e53f581d100d552a52113b3`).
The Mac editor exposes six resource colors. The seventh Temperature
channel is retained in import/export and supplies the solid Focus temperature
trace; it has no separate editor field. Original RGB channels are stored separately from
theme-adjusted chart/text colors. The existing contrast rules and system-theme
refresh apply equally to named custom palettes.

Settings uses a working library: editor changes, rename, import and deletion do
not mutate application preferences until Save; Cancel discards them. Stable IDs
preserve selection across restart and edits. Imports get new IDs, resolve
case-insensitive name collisions and validate the whole document before applying.
Format `winmon.chart-palettes`, version 1, interoperates with WinMon files, including
the temperature channel. Limits are 256 entries, 64-character names, six/seven
opaque #RRGGBB channels and a 1 MiB input/output budget. Exports replace atomically.
An entry-level converter isolates malformed palette preferences from unrelated
settings. Invalid selected IDs fall back to Classic; built-ins cannot be deleted.

Verification: 729 Mac tests passed (one gallery skip), 15 release-tool tests,
944-key localization audit and native package smokes passed. Final scroll-safe
editor layout passed three additional focused UI tests. Ten-language light/dark
library/editor renders are in `artifacts/parity-5.8.3/palette-ui-accepted`; English
library, German and Japanese editor were visually inspected.

The native picker/editor walkthrough was attempted on December 4, 2026. The desktop
tool reported that the Mac was locked and automatic unlock failed. No native
palette picker/save/relaunch acceptance is claimed. This remains an explicit
manual gate; automated file, persistence, cancellation and contrast checks passed.


## Current-target acceptance (0.35.1/build 67)

December 4, 2026: final local checks passed 730 Mac tests (one explicit gallery
skip), 15 release-tool tests, the 951-key ten-language localization audit, both
SDK ABI/collector architecture checks and native arm64 smokes. The accepted x64
artifact also passed runtime/resource/probe/endpoint/exact-byte traffic/launchd/
application/process-details/hardware smokes under Rosetta. This is translated
execution on Apple Silicon, not a physical Intel claim. Packages use .NET 10.0.14
and ad-hoc signatures; the inspected arm64 entitlement set contains only allow-jit.

A subsequent calendar-boundary review found that year 1 or 9999 could not safely
represent a full local archive day. Usage now reports that range unavailable
before calendar arithmetic. Eleven focused Usage/palette/Guide checks pass,
including both boundary dates, live custom-color application and Cancel isolation.
The accepted-package artifacts include this guard.

Three-minute retention acceptance:
`artifacts/parity-5.8.3/final-retention/native-retention-106e427b/validation.json`.
Tested executable SHA-256:
`b30f6bc93bb9f8b0d9bf5b564e070887cb33a5dca9376c6980ef257ef49852a4`.
The isolated app ran 180.876 seconds, exited normally, and held both resource
and connection histories at exactly 120 samples throughout the final 31
observations. Daily Usage recorded 179.999 observed seconds, resource trends
held four minute buckets, and the correlated investigation contained 120 frames.
Peak resident memory was 273.47 MiB; final-window median was 263.67 MiB and CPU
10.33% of one core. All 31 final observations had fresh Job inventory and available
traffic. Worker totals were enabled but no rows were expanded, so this does not
validate populated inline-worker rendering. Original named-palette colors and
selection survived shutdown. This package preceded only the calendar guard;
the acceptance-profile path never exercises that historical date selector.

`tools/verify-retention.py` supports a marked disposable profile with `--seconds`
and `--retention`. The current default-window run uses 2,100 seconds with
1,800-second retention, Jobs/worker totals and per-app traffic enabled, latency
probes disabled, and a named palette. Progress contains process counts/CPU/RSS
only; final archives stay in the disposable profile. It terminates only its own
child if the shutdown deadline expires. Results of the corrected compact-codec run are recorded below; the earlier
build-61 35-minute result is not substituted for them.

The native UI walkthrough remains blocked by the locked desktop. The specific
unlocked-desktop, physical hardware, sleep/reboot/display and Developer ID/
notarization/signed-upgrade procedures are in RELEASING.md. The capability
review was refreshed against the installed macOS 26.5 SDK and current primary
Apple/.NET documentation, preserving the explicit unavailable metrics.


### Palette-operation shutdown correction (0.35.2/build 68)

The final lifecycle review reproduced an owner-quit regression: a pending palette
operation cancelled the owner window’s close, potentially leaving an already
stopped application open. The failing focused regression demonstrated this before
the fix. Settings now blocks only a direct user close during that operation;
owner/application shutdown remains possible. Closed dialogs discard pending
imports/editor results, and a closed picker cannot start a new export. Native picker cancellation/disposal after owner close is consumed without an
unhandled asynchronous exception. Existing atomic settings-save close protection is retained. Thirteen focused palette and
desktop integration checks pass, including closing the owner with an unresolved
operation and completing that operation after the dialog has closed.

This correction changes only Settings ownership/close handling. The current
0.35.1 sustained profile does not open Settings and uses the identical collectors,
sampling, retention and archive implementation. Its executable hash is retained
with its measurements; it will not be relabeled as an unperformed 0.35.2 UI run.

Final shutdown-fix verification passed 732 Mac tests (one gallery skip), 15
release-tool tests, 951-key localization audit and native smokes.

The first default-retention run was intentionally stopped after roughly nine
minutes to address checkpoint metadata duplication. At the 425-frame checkpoint,
the compressed investigation file was 10,480,168 bytes and decoded to 77.57 MiB.
A later frame contained 368 Usage observations and 49 native network owners;
repeating their metadata projected beyond the existing 256 MiB decoded bound.
This is a discovered archive-codec issue, not completed sustained acceptance.
The partial profile is `default-retention/native-retention-4bff6936`; its nonzero
exit reflects termination of the verified owned diagnostic child for this fix.


### Compact investigation metadata (0.36.0/build 69)

The dense 1,800-frame / 500,000-Usage-observation regression reproduced the
original 256 MiB decoded-archive failure. MonCore 5.8.3-macos.8 writes format 2
with shared Usage/process-owner tables and validated indices. It retains format-1
loading and the existing compressed, decoded and reference budgets. A missing
owner index is rejected, rather than borrowing entry zero. Metadata sharing keeps
full lifetime domains and exact paths; native network clocks remain unchanged.
The first compact candidate used a separate .7 identity; .8 includes the completed
required-index validation. Existing package identities were not overwritten.

Clean pinned bootstrap passed 1,613 portable tests; the application passed 732
Mac tests (one gallery skip), 15 release-tool tests, 951-key localization audit,
dual-architecture ABI/collector checks and native arm64 smokes. All three locks
match the canonical .8 package hash. The x64 candidate passed native smokes under
Rosetta, including IPv4/IPv6 loopback and exact 139,264-byte traffic each way.

Re-encoding the actual stopped native checkpoint reduced decoded bytes from
95,345,522 to 37,518,256 and compressed bytes from 12,172,784 to 3,729,939. Save took
300.94 ms and allocated 22,429,952 bytes; the result reopens with its original
correlation. This legacy-file conversion is separate from native live encoding:
at the restarted run’s 485-frame checkpoint, format 2 decoded to 17.12 MiB and
compressed to 2.61 MiB, with 436 Usage metadata entries and 52 process metadata
entries, rather than repeating them in every observation.

Compact native recovery evidence:
`artifacts/parity-5.8.3/compact-recovery/native-recovery-26d4c66e/validation.json`.
Tested executable SHA-256:
`48a3fdd61066646081ffb158cc20f4a990ee5fc4e2a4a60debf75754bbd80712`.
Forced restart restored a checkpoint with 61 investigation frames and two minute
buckets, started with 63 resource samples and ended with 92, and extended daily
Usage from 60 to 90 observed seconds. The automatic incident retained 33 native
traffic observations and 31 seconds after trigger. Restart peak resident memory
was 568.91 MiB; no whole-run steady-state comparison is inferred from that peak.
The restarted default-retention run completed successfully; its final evidence
is recorded below.


## Completed current-core sustained acceptance

December 4, 2026, 0.36.0/build 69 and MonCore 5.8.3-macos.8:
`artifacts/parity-5.8.3/compact-default-retention/native-retention-6b5b54df/validation.json`
and `additional-validation.json`. The executable SHA-256 matches compact recovery:
`48a3fdd61066646081ffb158cc20f4a990ee5fc4e2a4a60debf75754bbd80712`.

The marked disposable native app ran 2,100.231 seconds with 1,800-second retention,
Jobs/worker totals and per-app traffic enabled, probes disabled, and a named
palette. It exited normally with 2,099 diagnostic observations. In the final
31 observations, resource history stayed exactly 1,800 samples and connection
history held 1,101–1,102 samples under its independent reference budget. All 31
had fresh Job inventory (509 jobs) and available native traffic (31 owners).
No worker rows were expanded, so populated inline-worker UI acceptance is not
inferred from this run. The desktop was locked; these performance conditions
are recorded rather than treated as equivalent to an unlocked interactive run.

Peak resident memory was 607.53 MiB; final-window median was 605.91 MiB and CPU
16.84% of one core. The first 100 seconds after rollover had median 594.10 MiB
and the final 100 seconds 599.66 MiB. These measurements establish this run’s
bounded rollover behavior, not a controlled performance comparison to build 61.

Daily Usage retained 2,098.999 observed seconds; resource trends held 36 minute
buckets. The final correlated investigation had 1,800 frames, including 1,102
traffic frames and 1,405 Usage frames / 499,995 observations, respecting the
500,000-Usage-reference budget. It decoded to 47.04 MiB and compressed to 6.87 MiB,
well within the unchanged 256/64 MiB safety bounds. Original named-palette colors
and selection survived orderly shutdown.

Using the production `IncidentWorkspace` and core incident save/load path against
the final checkpoint, the full retained History saved and reopened with 1,800
observations, 1,102 traffic observations and 149,469 process rows. The bundle
decoded to 142.53 MiB, compressed to 17.87 MiB and saved in 703.64 ms. Artifact:
`artifacts/parity-5.8.3/compact-default-retention/final-retained-history.mmincident`.
This is a direct storage/workspace acceptance check, not a native picker click.

Current implementation and local verification are complete. External/manual
release gates remain in RELEASING.md; no physical Intel/macOS 15, sleep/reboot/
display, locked-desktop picker/status-item, Developer ID/notarization or signed
Sparkle upgrade success is claimed. CLI, MCP and user-facing performance tools
remain follow-on work after initial release.


## Hardware sensors (December 5, 2026)

See [hardware sensor implementation and acceptance](HARDWARE-SENSORS.md). Native
acquisition is isolated in a bundled, read-only user-permission helper. The main
sampler consumes validated fresh snapshots without waiting on sensor I/O. CPU/GPU
temperature identities include acquisition generation; helper restarts and sleep
break continuity. Temperatures use a dedicated chart mode or a separate Focus axis,
never utilization percentages. Unit selection changes display only.

Mac restart history format 6 appends a bounded optional thermal payload and continues
to read formats 1–5. Fans are session-only in restart history. Incident recording
uses the existing portable schema and retains sensor observations. Existing minute
thermal trends retain maximum/minimum/coverage, with source changes unavailable.
Resource CSV keeps existing columns and appends absolute Celsius and CPU/GPU source
metadata. Empty temperature fields remain empty, and quoted multiline fields
remain intact. MonCore 5.8.3-macos.10 adds optional GPU acquisition metadata while
preserving legacy adapter-only identities.

Verification adds `--sensors-smoke`, dual-architecture helper syntax checking and a
packaged-helper smoke. `--collector-benchmark --hardware-sensors` permits a paired
collector comparison. Deterministic tests cover wire validation, zero RPM,
freshness, helper cancellation/timeouts/retry, staged Preferences, chart fallback,
rendering in both units and temperature history/incident/trend/CSV round trips.


### Gauge detail pullout

`GaugeDetailsStrip` supplies three clipped 24-DIP rows per resource and a 14-DIP
divider in Full and Compact views. Pointer capture tracks movement in window
coordinates and snaps at half the 72-DIP expanded height. Lost capture restores
the starting resting position. Up/Home collapse, Down/End expand, and Enter/Space
toggle. The focusable divider exposes localized help; trimmed labels and values
retain their full text in tooltips. The optional second disk changes both strips
to six columns.

`MainWindow.GaugeDetails` shares height in memory across view changes, refreshes
only the visible expanded strip using the current live sample, and grows Compact
by that height. No new sampling or persisted settings are introduced. Placement
recovery includes the expanded Compact height. `GaugeDetailReadings` uses macOS
memory pressure/compression and device capacity rather than Windows commit/queue
metrics, and preserves missing values and legacy aggregate disk semantics.

Validation: Release solution build passed with zero warnings; the full regression
suite passed 784 tests (one skipped), followed by 295 focused pullout, placement,
Compact and resource-detail checks after the final sizing and invalid-clock fixes.
Localization audit passed. Inspected Full and Compact renders in Light and Dark
at minimum widths, including the optional second disk. Render and test evidence
is under `artifacts/gauge-pullout/`. Native AppKit drag behavior was not manually
exercised; pointer and keyboard interactions were verified with headless input.


CPU detail rows are User, System and Fan. User is total machine CPU minus System,
only when both percentages are valid and consistent. Fan shows the maximum valid
observed system-fan RPM, including zero; its tooltip lists each named fan. Fresh
sensor metadata can confirm Fanless; disabled, stale or unknown readings show a
dash. The CPU subtitle retains frequency and temperature together, with temperature
units following Preferences. Frequency remains an estimate. Needle CPU gauges
include their subtitle, and CPU subtitle text fits narrow Full/Compact columns.

CPU layout validation: Release solution build passed with zero warnings, localization
audit passed, and 298 focused gauge, pullout, sensor and Compact tests passed.
Inspected Full/Compact minimum-width renders and the Needle subtitle. Evidence
is in `artifacts/cpu-gauge-pullout/`; native AppKit interaction was not retested.


Disk pullout rows end with Available, formatted from free bytes rather than device
size. The primary row falls back to the live Data-volume snapshot, identified in
its tooltip, matching the separate filesystem-capacity reading in resource details.
Secondary disks use only their own reported free bytes; an unavailable reading
stays a dash. Restored/no-live samples cannot display the volume fallback.


Chart mouse-hover previews have been removed, including hover crosshairs and
logical-processor tooltips. Click selection, capture cards, selected-time markers
and keyboard inspection remain available. The chart settings cog is 18 DIP
inside its existing 32-DIP button.

### Auto captures dropdown parity

The chart-header button follows WinMon's Auto captures label/count, trailing
chevron and bordered style. It appears when automatic captures are enabled or
capture history is nonempty. Its dropdown shows watching/off status, an empty
state or newest-first capture entries with colored markers and time/peak/age
details, followed by Open reports folder (count) and automatic capture settings.
Folder counting runs off the UI thread. Selecting a capture retains the existing
live peak, saved incident, then text-report fallback. New report metadata retains
the rule label, firing time and raw peak for localized details; older reports keep their
original label. Copy and report actions remain available through the capture
card. CaptureToolbarTests covers visibility, localized layout, empty/off states,
direct selection and menu actions.


### Pullout row refinement

CPU order is Fan / User / System; disks end in Free; GPU order is Temp / GPU /
Shared. Network rows are Session / Link / Interface. `MacNetworkSession` counts
observed receive/send counter deltas independently of the rate interval; missing
readings break delta continuity, interface changes/disconnects start a new session,
and counter rollbacks restart the affected direction. `MacActivityReader` reads
the selected adapter’s reported positive link speed without letting an unavailable
speed invalidate traffic counters. These values populate the existing portable
resource fields and use bytes for Session versus decimal bits/s for Link.

GPU clock/power investigation on the development M2 Pro found no clock/power
values in IOAccelerator PerformanceStatistics. IOReport Energy Model exposes
GPU Energy in nJ; a read-only 0.512-second probe observed 59,704,886 nJ, about
0.117 W over that interval. This supports pursuing an optional GPU-power estimate,
not claiming a completed collector or cross-model validation. GPU GPUPH exposes
OFF plus P1–P15; the observed voltage-state tables do not establish a validated
one-to-one clock mapping. Temperature remains pending a separate collector change.
Disk queue and response latency are not collected by the current macOS adapter.

The inspected block-driver Statistics also expose operation counts and cumulative
I/O times, so a future average I/O-time estimate is plausible. Their direct Latency
Time counters were zero and no queue-depth statistic was exposed in this inspection.
[Apple’s driver source](https://github.com/apple-oss-distributions/IOStorageFamily/blob/main/IOBlockStorageDriver.cpp)
records total transfer times in nanoseconds and counts completed operations.
Neither latency nor queue depth is implemented in this change. GPU probe scripts
are retained under `artifacts/pullout-refinement/` for reproduction.

Gauge tooltips follow WinMon’s 380-unit content width, 16-point resource-accent heading,
13-point body, shared label widths, right-aligned values, divider rules and separate
peak footer. Identity and long sensor rows can span both columns below their labels.
Mac descriptions, byte-rate units and peak measurements remain unchanged. The live
update timestamp remains available as status accessibility help; the header shows
Live or the waiting state. A 500-unit height cap and scrolling keep long macOS
definitions and sensor lists within the popup. Both gauge and checkbox tooltips
use the same view and styling in Full and Compact modes.

Validation: Release solution build passed with zero warnings; localization audit
passed; the full regression suite passed 795 tests (one skipped). Inspected the
Compact pullout with six resource columns. Logs, renders and read-only GPU probe
scripts are in `artifacts/pullout-refinement/`.


### GPU power and disk latency

Pullouts now show I/O / Latency / Free for each disk, with separate read/write
rates in the I/O tooltip. `DarwinStorageReader` reads completed operation counts
alongside accumulated nanosecond timings. `MacDiskSelection.ResponseSeconds`
uses the sum of time deltas divided by completed operation deltas. Aggregate mode
sums counters before dividing, weighting by operation counts. Missing counters,
resets, changed identities, invalid intervals and no completed operations produce
unavailable values. Existing portable response-second fields retain latency in
resource history; queue depth is not inferred.

`DarwinGpuPower` subscribes lazily to IOReport Energy Model, accepts exactly one
GPU Energy channel with known energy units, and uses monotonic counter deltas.
It is limited to a single identified Apple GPU in an arm64 process; ambiguous or
unsupported configurations stay unavailable. Missing samples, changed channel
generation/units/adapter, rollbacks and gaps require fresh baselines. IOReport
objects are released on disposal; no privileged process or service is launched.
GPU power does not depend on the hardware-temperature helper preference.

`MacFrameSource.GpuPower` is live metadata with a matching sample timestamp and
adapter identity; Reset clears it. This keeps watts out of unrelated portable
GPU power-percent fields. `SensorPresentation.GpuPowerText` rejects mismatched
metadata, and the GPU pullout now shows Power / Shared / GPU. Resource details
also expose Power. Power is not retained in resource history or CSV; latency uses
the existing portable fields. Native smoke prints both new readings.

Gauge tooltip introductions use one short sentence per resource. The full macOS
measurement explanation remains available by hovering the introduction and through
its accessibility help; numeric rows and the peak footer retain their measurements.

Validation: Release build passed with zero warnings, localization audit passed,
and the full regression run passed 802 tests (one skipped). Native GPU energy
sampling and latency arithmetic were exercised; minimum-width Full/Compact
renders were inspected. The arm64 bundle passed signing/runtime/collector smokes.
Its native smoke observed GPU power about 0.09–0.27 W and disk average I/O times
about 0.03–0.32 ms during those samples, with selected-disk latency also present.
The bundle was launched from `artifacts/gpu-power-disk-latency/package/osx-arm64/`;
logs and previews are in `artifacts/gpu-power-disk-latency/`. GPU power coverage
on other hardware/macOS versions has not been established by this run.

The GPU gauge subtitle shows temperature only (or — when unavailable or sensors
are disabled) in Full and Compact. Its device name is the last pullout row.


### Eight-area WinMon alignment — December 5, 2026

The remaining supported UI gaps against pinned WinMon 5.8.3 are implemented:
localized native menu command wording and Compact's Keep on top label; WinMon-sized
Preferences with narrow-field reflow and applied monitoring/capture status;
worker/pin/status filter order in Jobs; explicit resident-memory help in Processes
and Jobs; and wrapping selected-period coverage in Usage.

`CpuChart.Focus.cs` keeps native Focus readings separate from the shared resource
metrics. CPU adds System/kernel shading; Network draws receive solid/send dashed
on a common scale; Disk adds read/write throughput and latency detail lanes.
The detail lanes precede context resources and have double their vertical weight.
Every lane uses the same sample clock and pointer selection. Gaps and device
changes break auxiliary traces too; selected auxiliary readings have hollow markers.
The main disk chart uses the same fixed 0–100% estimated I/O activity as the
gauges, including Overlay, Small multiples and Heatmap. It reads
`DiskActivePercent` / `SecondaryDiskActivePercent` directly; unavailable timing
data remains a gap even when throughput is present. Focus I/O detail lanes keep
their independent throughput scale. This estimate differs from Windows active
time because concurrent operation durations overlap. Windows commit and dedicated VRAM are not inferred from
Mac pressure/compression/unified-memory readings. Overlay washes are limited to
one or two visible series. Focus scale updates scan native readings without
allocating a temporary direction array per sample.

Chart resource masks and ranges are stored by mode and, for Focus, by the focused
metric. New Focus configurations contain only their key metric; normalization
retains that bit and the cog disables its checkbox. Switching to Temperatures
preserves the prior Focus metric for restoration when sensors are disabled.
CPU/System legends share the top left, temperature sits at the top right, and
Network Focus fills only receive/download with WinMon's 0.14 opacity.
Auto captures is in the top title header with an unnumbered label. Numeric table
headers retain descending order on repeated clicks; text headers can reverse.
Displayed counts use the current culture's N0 grouping, while PIDs and stored
CSV/history data retain their original representation. File includes Close (⌘W),
which follows the existing window-close preference and lifecycle.

Connections uses combined receive/send sparklines independent of sort order,
shows selected-period bytes in its action bar and permits historical navigation
only to a matching retained process identity/path. Usage navigation likewise
preserves the selected sample and refuses expired captures. Navigation expands
the activity pane, reveals the selection and widens Top only when necessary.
The existing correlated investigation archive already saves endpoints and native
traffic for same-boot recovery; README's old session-only claim was corrected.
Shared search and row limits also replace inaccurate independent-filter wording.

`DashboardParityTests` covers Focus scales, gaps, legacy disk counters, auxiliary
lane selection, both chart appearances, captured Usage navigation, combined traffic
with missing directions, rebased endpoint/traffic recovery and narrow Preferences
in English, German and Japanese. Updated connection and resource-layout regressions
retain stale-live and missing-process rejection. Review renders are under
`artifacts/parity-eight-areas/`; full verification and native-package evidence are
in `artifacts/parity-final-verification.log` and `artifacts/parity-package.log`.
See PARITY-STATUS.md for the eight-area matrix and retained native differences.


Final validation: Release solution build has zero warnings/errors; all 825 Mac
regressions pass (one skipped gallery), all 15 release-tool tests pass, and the
1,174-key/ten-language localization audit reports zero errors. The final focused
UI/navigation run passes 58 cases. Native resource, IPv4/IPv6 probe, endpoint,
traffic, launchd inventory, application identity, process detail, sensor and
hardware smokes pass. The separate arm64 development package passes its bundled
.NET 10.0.14 and native collector smokes. It is ad-hoc signed, not a notarized
release. Package: `artifacts/parity-eight-areas-package/osx-arm64/MacMon.app` and
`MacMon-4.0.0-osx-arm64-dev.zip` in that directory. No Intel or macOS 15 hardware
acceptance is implied by this Apple Silicon run.


## Remaining eight-area parity — build 93

Temperature and disk-latency capture rules use Celsius and milliseconds, including
report units and native source-gap resets. Connections preserves preferred traffic
sorts when monitoring is off, disables unavailable choices, and distinguishes
unfiltered period totals from selected-session totals. Usage adds Total/Active
counts. Short Focus charts retain disk legends without overlapping context labels.
Fresh main windows open at 836 × 840; saved window sizes remain in effect.

Preferences selects GPUs by stable IORegistry path and retains missing selections.
Automatic selection follows the busiest readable adapter. CPU and per-GPU fan
choices are display channels, never fan controls; missing channels remain unknown.
Ambiguous adapter/sensor associations do not inherit another GPU’s temperature or
power. The CPU Focus preview follows the corresponding preference.

Suspend/Resume applies only to eligible live individual processes. Native signaling
uses the original audit token, verifies the same lifetime and owner, and excludes
MacMon, its ancestors and protected system paths. Only MacMon-owned stops can be
resumed. Quit resumes owned processes; a failed cleanup keeps the app open. POSIX
stops are not reference counted, and an unexpected crash can leave a process stopped.
Performance tools are excluded at the user’s request.

`RemainingParityTests` and `ProcessSuspensionTests` cover source gaps, units, sorting,
totals, fan drafts, adapter identity, short/light/dark layouts, signal ownership,
PID reuse and a disposable native child process. Verification evidence is in
`artifacts/remaining-gaps-verification-final.log`; review renders are in
`artifacts/remaining-gaps-renders/`.


## Selected physical disk temperatures (December 5, 2026)

`MacDiskSensorReader` owns an independent ten-second acquisition worker. Each
selected physical target is queried by a disposable `MacMonDiskSensorHelper`
process; at most two queries run concurrently, each with a five-second deadline
and 4 KiB response bound. No native query executes on the sampler or SMC worker.
`DarwinStorageReader` attaches driver/media registry IDs to its existing persistent
whole-disk identity. The helper revalidates the one whole-media child and a unique
ancestry to an NVMe SMART-capable storage device, then calls the Apple SDK's
`IONVMeSMARTInterface.SMARTReadData`. It performs no hardware configuration writes.

Selection changes invalidate immediately; exact identity matching prevents cached
values from crossing devices, reused BSD names or primary/secondary slots. Aggregate
and unresolved/ambiguous selections never become targets. Per-disk Stopwatch and
wall-clock freshness expire at thirty seconds, independently of SMC's five seconds.
Failed reads clear the affected temperature. Sampling gaps/reset and sleep invalidate
acquisition generations. History retains the optional physical sensor metadata via
MonCore 5.8.3-macos.12 and the existing bounded thermal JSON payload. Existing scalar
CSV columns are followed by optional disk device/sensor/source/generation fields.
Disk Focus uses a solid 1 DIP temperature overlay; the dedicated Temperatures chart,
incident inspection, minute extrema and CSV all consume the same sampled scalar.

`--disk-sensors-smoke` validates actual Apple SSD acquisition, selected primary and
secondary mapping, aggregate exclusion and disconnect/disable invalidation. Packaging
ships/signs the new helper and runs that smoke alongside the sensor checks. Detailed
scope and acceptance are recorded in [HARDWARE-SENSORS.md](HARDWARE-SENSORS.md).

Build 93 validation: 878 Mac tests pass (one gallery skip), 1,615 portable tests pass, 15 release-tool tests pass, localization has zero errors, and all native verification smokes pass. Release build has zero warnings/errors.


## History network I/O details

`NetworkIoInspection` reads the frozen `IncidentWorkspace` only. The sixth detail
tab follows selection and refresh with lazy workspace/index/range/language caching;
Copy details forces a fresh presentation if needed. It consumes the native
`MacTrafficReader` data already retained in `ProcessNetworkFrame`, without starting
a transport, querying processes, changing traffic preferences or collecting packets.
Identity includes lifetime domain/token, exact path, executable UUID and observation
session. Missing legacy paths require an unambiguous owner. Duplicate identities in
one observation are not counted twice. Separate interface counters use retained
interface ID and name and are never treated as process attribution denominators.

Selected byte columns are session totals. Range columns sum only monotonic,
adjacent (at most 2.5 seconds) interval-counter deltas within the requested range;
they do not use cumulative session counters, which may include bytes discovered
late. Baselines never cross gaps, missing/unavailable frames, missing processes or
collector sessions. Resets and missing directional counters produce no increment;
no valid increment means unavailable, while a valid zero delta remains zero.
Rates average valid current readings independently by direction, excluding warmup,
unavailable and discontinuity frames. Retained-only owners keep totals without
pretending to have a current rate. Coverage remains explicitly partial, including
native loss/ownership/capacity reasons. UI limits rows to 128 after ranking by mean
combined throughput; identity counts disclose truncation.

`HistoryNetworkIoTests` covers range boundaries, unknown/zero values, loss, gaps,
resets, lifetime/image/session separation, owner verification, bounded rows,
save/trim/reopen/refresh, and all ten languages in both themes.


## History event navigation and crash-group markers

History carries the original `ProcessUsage` identity alongside each moment row.
Selecting a mapped event with a `LinkedProcess` opens the moment tab, navigates to
its mapped observation when available, selects by full lifetime identity and exact
path, and scrolls after tab layout. A linked process absent from the contributor
list is appended with unavailable measurements; measurements from another moment
or a reused PID are never substituted. Event mapping includes retained traffic
owners as well as sampled process rows. Native diagnostic reports without a verified
lifetime remain unlinked, even if an application name or PID appears to match.

Crash-group selection is independent of the selected event. The key retains the
existing native kind/application/reason grouping; selecting a group navigates to
its latest report and emphasizes every member marker. Selecting a member keeps the
group; clearing it clears the selected event and highlights. Rebinding rows preserves
the group, while applying a different workspace clears stale group/process/event
selections. The chart uses the same emphasis for the selected event and group members.
`HistoryEventNavigationTests` exercises exact identity navigation, virtualized-row
scrolling, absent-process placeholders, PID/domain mismatch, group/member selection,
incident replacement and Light/Dark renders.


## Eight-area follow-up — build 94

Process-action results now have a visible, wrapping polite announcement in full
view and remain visible in Compact status. Owned processes distinguish a requested
suspension from a native confirmed stop in row and selection labels. No user
process is stopped during automated UI tests; the native signal fixture uses a
disposable child. Disk-temperature capture rules retain Celsius and the existing
device/sensor generation continuity checks, including source changes and gaps.

Collapsed full windows use minimum heights of 280/500/520 pixels depending on
which panes remain open, retaining 760 pixels with both open, plus expanded gauge
details and operation notices. Compact dimensions stay independent; small full
window sizes persist. CPU pullout falls back to Processes/Threads/System with
sensors off; partial thread sums are approximate and missing sums unavailable.
GPU Fan leads its column with sensors on, followed by native Power/Shared readings.

Custom global shortcuts record a physical macOS key and modifier combination,
preserving a display symbol for alternate keyboard layouts. They apply only on
Save, require Control or Command and a supported typing/function/arrow/Space key,
and keep native conflict reporting. Escape cancels recording; Delete clears.
Device/fan selectors expose concise accessible values. Usage labels now describe
seen/running counts consistently and archived running counts remain unavailable.
Performance tools stay excluded. Existing menu, chart and hardware fixes are
included without replacing native macOS semantics.

Focused verification covers disk source/generation resets, report units, custom
shortcut validation and recording drafts, confirmed suspension state, collapse
bounds, visible operation results and updated gauge rows. Evidence:
`artifacts/parity-followup-focused.log`, `artifacts/parity-followup-verified.log`
and `artifacts/parity-followup-renders/`.


## History network trend overlays and probes

`TrendChart` renders Receive with an independent dashed Send overlay and shared
maximum across available directional peaks. Directional continuity checks retain
partial-minute, source-change, restart and missing-minute boundaries. Send remains
a standalone metric. Both selected directional points and minute ranges use the
shared scale; send-only minutes remain visible without fabricating receive values.
Timeout marks are independent of throughput availability, limited to one mark per
visible pixel column, and restricted to the displayed network time range.

`TrendsView` shows directional coverage and both selected-minute readings. Its
selected-minute probe expander uses only that bucket's retained `NetworkProbes`:
per-target reply/timeout/unavailable counts and average/peak reply latency. It clears
when selection is absent, the metric changes or the archive is replaced; missing
probe records have an explicit empty state. Copy includes both directional rows,
probe archive summaries and the selected probe text. No probe sampler is invoked.
The History-only `CpuChart` flag draws timeout marks separately from crash/capture
markers; a mark selects the exact retained observation and shows the existing
five-second probe lookup. Gap samples never produce timeout marks.

`HistoryNetworkTrendTests` covers shared scaling including send-only data,
directional discontinuities, pixel-bounded probe-only markers, selected-minute
navigation/empty states, detailed marker navigation and ten-language Light/Dark
renders. Existing History navigation, event and native probe tests remain relevant.


## Asynchronous saved-incident library and preview coverage

`HistoryWindow.Navigation.RefreshLibrary` snapshots the configured folders and
runs `IncidentLibrary.ListFolders` on a worker. Saved mode entry, explicit Refresh
and successful Save share this path. Detailed-mode construction does not scan the
library. A cancellable semaphore serializes scans, including slow directory reads;
new refreshes cancel superseded scans and mode exit/close discard their results.
Cancellation is checked during file enumeration; a blocked filesystem operation
may finish later but cannot publish stale rows or status. Library enumeration
skips reparse points, handles missing folders as empty, propagates unreadable-source
errors into a recoverable localized state, deduplicates paths, orders newest first
with a deterministic path tie-break and retains at most 200 rows across folders.

Refresh clears obsolete preview data and disables Open until a row is selected.
The desired path survives superseded scans and is restored only if still present;
explicit user deselection and deleted files clear it. Preview reads remain serialized
and cancellation-protected independently of library scans. `SavedLibraryTask` allows
callers/tests to await completion without blocking the dispatcher. Preview summaries
include the saved event coverage for diagnostic reports and unified log, unknown,
unreadable and timeout states, plus collection limits. A bounded scroll area exposes
long translated summaries. Reading a preview never queries current system logs.

`SavedIncidentLibraryTests` covers background execution, stale scans, mode exit,
close, selection preservation/removal, unreadable/empty recovery, global bounds,
cancellation and ten-language Light/Dark preview renders. Existing navigation tests
now await asynchronous library completion explicitly.

Build 94 full verification: 925 passing Mac tests (one gallery skip), 15 release-tool tests, zero-warning Release build and a clean ten-language localization audit. Native collector smokes pass. All 53 supported custom shortcut key codes match the installed macOS SDK. Alternate-layout Control-character recording is separately regression checked before packaging.


## History trend summary context

`TrendsView.MinuteReading` shares selected-minute formatting across ordinary and
network overlay metrics, preserving source/clock/restart annotations even when
`Average` is unavailable. It never displays ambiguous source/clock values as
measurements. The header marks a minute in progress only when the frozen archive's
`EndUtc` lies strictly inside that minute; it does not consult the current clock.
This also covers probe-only minutes and clears at an exact minute boundary.

Memory-byte selections supplement the main byte reading with independently retained
memory percentage. Primary/secondary disk activity selections supplement their own
slot's independently retained read/write rates. Missing or ambiguous readings stay
unavailable; nonempty conflicting device identities prevent cross-source supplements.
Network directions retain separate break reasons and one shared minute header.
Copy uses the annotated summary and remains enabled for retained break-only values,
without inventing an available numeric reading. `HistoryTrendSummaryTests` covers
break states, boundaries, frozen archive semantics, related-reading units and source
separation, network annotations, and ten-language Light/Dark summary renders.

Packaged live review confirmed the new capture rows and shortcut draft controls. The computer-use key sender reports the same letter for distinct synthetic key requests, so physical-keyboard shortcut recording remains a manual review check; no shortcut draft was saved. A final visual check corrected the primary disk-temperature swatch to the existing StorageText resource.


## CLI/MCP Mac historical evidence and diagnosis — December 5, 2026

After device/sensor/traffic commit `b134b71`, both read-only hosts add detailed
checkpoint history, bounded DiagnosticReports/unified-log metadata, and Mac-specific
slow/freeze/crash diagnosis. The existing versioned history codec now belongs to
`MacMon.Runtime`; GUI restoration and repair remain GUI-owned call paths, while
headless readers use the nonmutating archive API. Shared query/analysis code keeps
CLI and MCP evidence, coverage, privacy and diagnosis semantics aligned.

Full verification passed with zero build warnings, 987 Mac tests (one skipped),
69 host tests, 15 tooling tests, native syntax checks and clean localization.
Published arm64 native/protocol smoke passed all 18 MCP tools and the new CLI
historical interfaces, including live diagnosis, source coverage, redaction,
missing-file preservation and clean shutdown. See [CLI/MCP contracts and acceptance](CLI-MCP.md)
for options, limits, evidence semantics and remaining platform/distribution gates.


## CLI grouping and CSV export — December 6, 2026

After pushing the two preceding host slices, CLI adds exact-path process grouping,
`watch --group`/`G`, raw-unit `--format csv` query output, and atomic unpaginated
resource/process CSV export from committed checkpoints or incidents. Group rows
preserve full member lifetimes without synthetic PID targets; missing resident
members withhold their sum. Public DTO projections keep private paths/keys out of
CSV, retain availability/coverage metadata and protect spreadsheet text cells.

Full verification passed: zero-warning Release, 987 Mac tests (one skipped), 84
host tests, 15 tooling tests, native syntax checks and clean localization. Final
CSV/JSON freshness regression brought the focused host suite to 85 passing tests.
Published arm64 native/protocol and watch PTY checks passed, including grouped CSV,
existing MCP contracts, grouping toggles and terminal restoration. See [CLI/MCP
contracts and acceptance](CLI-MCP.md) for CSV schemas, export limits and remaining
distribution/platform gates.


## CLI pins and saved preferences — December 6, 2026

After pushing `e992214`, watch adds `P` process/group pins, `N` pinned-only mode,
boot-scoped lifetime matching, exact-path group restoration and CLI-only view
preferences. `settings show/reset`, `--settings` and `--no-save` provide inspection,
backup recovery and isolated sessions. Preferences save after terminal restoration;
GUI settings and optional collector/disclosure startup choices are not persisted.
Private bounded files use atomic writes, an exclusive lock and content revision
checks to preserve invalid/future evidence and concurrent updates.

Full verification passed with zero build warnings, 987 Mac tests (one skipped),
105 host tests, 15 tooling tests, native syntax checks and clean localization. Final
focused host tests also passed after fixing visible pin decoration and preserving
selection. Native arm64 CLI/MCP smoke passed all existing contracts; the real PTY
accepted visible pins, saved view/pin restoration across host processes, Ctrl+C
saving, private permissions, reset backups and terminal restoration. Persistence
checks used disposable explicit files. See [CLI contracts and acceptance](CLI-MCP.md).


## CLI recording workflows — December 6, 2026

After pushing `ada71f0`, CLI adds bounded/threshold `.mmincident` recording and
opt-in resumable watch process/resource checkpoints plus seven-day resource trends.
All collection uses the existing host sampler. Incident buffers preserve gaps,
exact trigger peaks and source-owned traffic metadata; recording writers use private
atomic publication, ownership locks and content revisions. Watch recording drains
independently of display pause, retains original boot provenance across clock
rebasing, and saves on orderly/cancelled terminal shutdown. Existing readers,
diagnosis and CSV export consume the saved formats without GUI mutations.

Full verification passed: zero-warning Release, 987 Mac tests (one skipped), 119
host tests, 15 tooling tests, native syntax checks and clean localization. Published
arm64 recording, watch PTY and CLI/MCP native smokes passed, including native incident
round trips, optional traffic/events, threshold windows, cancellation preservation,
paused checkpoint growth and resumed history/trends across host processes. Tests used
disposable explicit recording destinations. See [recording contracts and acceptance](CLI-MCP.md).


## Shared package copy verification (December 6, 2026)

Normalized local packages can have equal DLL sizes and timestamps across versions.
MSBuild's copy optimization retained old MonCore.Headless/Terminal/Mcp assemblies
in ordinary application/test outputs even after updated package locks restored.
`Directory.Build.targets` now forces copy-local for MonCore and MonCore.*,
including transitive shared hosts. `tools/verify.sh` runs
`tools/verify-shared-packages.py` immediately after building: it checks the four
archives against the provenance manifest, every consuming lock hash and all 14
application/test DLL copies. Library projects need not copy package dependencies.
A deliberately staged old host DLL is rejected; rebuilding replaces stale copies.
Fresh self-contained publishes were verified separately against the same archives.
The first full test pass with stale host DLLs was not accepted as package validation;
the complete suite passed after the copy fix: 987 Mac tests, 192 host tests,
17 Python checks, zero localization errors and all ten native smoke commands.
The optional disposable launchd-control test was skipped, and the documentation
gallery remains explicit. Fresh arm64/x64 Swift compilation, strict ad-hoc arm64
app signing, bundled .NET 10.0.14 smokes and source-free CLI/MCP, PTY watch and
recording smokes pass. Native UI checks cover live readings, Connections, capture,
retained history, return to Live and clean exit with isolated profiles. The app
bundle and both published hosts contain the exact shared DLL bytes from the
manifest. Two clean source builds reproduced all four package hashes. The legacy
patch and bootstrap scripts were removed only after this final verification.

Logs/renders are under `artifacts/handoff/`; the accepted run is `verify-final.log`.
[Package provenance](../dependencies/moncore/README.md) records source revisions,
SDK, checksums and rebuild instructions. Intel runtime acceptance and the shared
fix's Windows desktop/Store/UI/performance checks remain outstanding. Package
archives remain local development artifacts; rebuild them from the pinned sources.


### Captured chart readings

`CaptureCard` keeps the WinMon three-column CPU/Memory/GPU, Disk/Disk 2/Network
order, with 11-point secondary readings below the resource-colored primary
values. Its bounded, scrollable body preserves the title/report banner and action
footer. With Disk 2 absent the remaining cards flow into the available cells.
CPU frequency/temperature reuse `SensorPresentation.CpuSubtitle`; memory shows
retained used/total bytes, GPU shows recorded temperature/shared memory, disks
show independent read/write rates, latency and temperature, and network shows
the recorded interface and upload in the regular secondary style beneath the
colored download reading. All values come from the selected `MonitorSample`, never
live adapter metadata. The current temperature-unit preference is passed when
refreshing the card, including language/settings changes. Interval gaps suppress
CPU frequency, temperatures and disk rates/latency while retained memory remains
a point observation. Legacy aggregate disk counters are presented under Disk.
Chart hover previews remain disabled. Capture-card tests cover retained readings,
units, gaps, missing/legacy fields, actions and localized light/dark renders.

## Background resource collector

`MacMon.Collector` is a self-contained per-user launch agent. `MacResourceTrendSampler`
uses the Darwin system reader without process/connection enumeration, traffic,
sensors, probes, CPU frequency or GPU power collection. `MacBackgroundRecorder`
serializes sampling and snapshots; recent and minute writes are independent and
bounded to one pending snapshot each. It retains its exclusive writer lease through
final flush. SIGTERM allows eight seconds for shutdown within launchd's ten-second
exit deadline. Health publication stays independent of checkpoint duration.

`MacBackgroundHistory` reads committed files without provisioning or repairing them.
Its storage validates private directory permissions, native uid ownership and
symlinks. `tools/check-background-layout.c` checks the Darwin stat ABI for both
architectures. Clear unregisters the agent, awaits writer exclusion and removes
recognized files under the same lease; generation checks invalidate late readers.
Mac history format 8 stores resource-only provenance and reads versions 1–7.
Incident export uses the updated portable codec. `MacBackgroundMerge` adapts the
portable interval merge to macOS sleep gaps and boot metadata while preserving
saved desktop keys. It does not replay imported readings into live notifications,
Usage, incidents or the session trend writer. Startup schedules one bounded
checkpoint handoff read rather than ongoing IPC or history streaming.

The Preferences page uses the existing Swift Service Management bridge with a
separate agent registration from main-app Open at login. Sparkle shutdown suspends
an enabled collector before replacement and requests resumption on the next launch;
a failed stop cancels installation. Explicit user enable/disable cancels a pending
update resume request. Signed lifecycle acceptance remains a separate gate.

`tools/package-app.sh` bundles the LaunchAgents plist and collector before signing;
the collector executable receives the .NET entitlements. Matching-architecture
packages run `MacMon.Collector --smoke NEW_ABSOLUTE_DIRECTORY`, which collects for
12 seconds in isolated storage and validates both final archives and health.
It never registers a service. See [design and acceptance](BACKGROUND-COLLECTION-DESIGN.md).

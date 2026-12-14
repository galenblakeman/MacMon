# MacMon / WinMon parity acceptance

## History accessibility — December 14, 2026

History Comparison and At this moment rows now have localized readable names,
including process/PID, labeled measurements, reading counts and unavailable values.
Native Dark/Light checks pass for retained history and both saved incident reopening
routes, with keyboard selection/navigation preserved. See the
[dated follow-up](comparison/history-accessibility-2026-12-14.md) for exact source,
bundle identity, validation and the remaining VoiceOver speech limitation.
The final smoke gate passed: 1,143 Mac tests (two skipped), 313 host tests and
37 Python tests; package smokes and signature verification also passed.
The [December 12 report](comparison/native-macos-followup-2026-12-12.md) remains
historical evidence; its remaining History row naming finding is addressed here.

## Performance tests — December 13, 2026

The desktop now has CPU/GPU, Memory, Disk and Network tests in one modeless window,
with one active test and a persistent named Stop action. Metal workloads replace
Direct3D; local-folder POSIX I/O replaces Windows disk flags. Network provider
consent, completed/partial outcomes and per-pass results remain explicit. See the
[design](PERFORMANCE-TESTS-DESIGN.md), [app guide](APP.md#performance-tests) and
[current evidence](performance-tests-goal.md). Native package/UI acceptance is
tracked there; historical deferrals below predate this implementation.

## Current follow-up — December 12, 2026

The current checkout is MacMon **6.0.4/build 98**, Avalonia **12.1.4**,
.NET SDK **10.0.401** (latest-patch roll-forward), runtime **10.0.14**.
The [December 11 native comparison](comparison/native-macos-2026-12-11.md)
records historical 6.0.3 evidence, including the original Saved incidents crash.
The [December 12 follow-up](comparison/native-macos-followup-2026-12-12.md)
records current changes, native verification and remaining acceptance limits.

Saved incidents Open now passes the Dark/Light native AX regression with the
existing preview fix. Connection row names and recording-based History thermal
availability are fixed in the scoped follow-up. The native gate completed with
1,028 Mac tests passing (one gallery skip), 313 host tests and 27 Python tests;
the report distinguishes native captures, derived fixtures and untested VoiceOver
speech. The History row naming finding recorded then is addressed by the December 14 follow-up above.

CLI and MCP are implemented in `src/MacMon.Cli` and `src/MacMon.Mcp`, with
shared runtime adapters and host regression tests. The deferral statements below
record initial-release planning; they do not describe current CLI/MCP availability.
That follow-up predates the performance tools described above.

All sections below are historical records for their stated dates, versions and
reference commits; their test counts and completion claims are not current native
acceptance evidence.

## Historical: Eight-area alignment — December 5, 2026

The current working tree further aligns the eight requested surfaces with local
WinMon 5.8.3 (`ba9e9a3e6558bada2e53f581d100d552a52113b3`).

| Area | Alignment and retained macOS differences |
| --- | --- |
| Menu | Export CSV…, Keep on top, Hardware info and MacMon Guide match reference wording; native application menus, Command shortcuts and Quit remain Mac-specific. Performance tools are excluded at the user’s request. |
| Gauges | Shared resource order, seven styles, peak markers and three-row pullout already match. Named fan selection preserves unavailable channels; GPU thermals require an unambiguous adapter association. Native pressure/compression, disk I/O/latency, interface and unified-memory/power readings remain explicit. |
| Preferences | Match 780 × 768 default and 640 × 320 minimum; retain 216-unit navigation with applied status labels, scrollable pages and persistent Save/Cancel. Field labels stack at narrow widths. Add stable GPU selection, named CPU/per-GPU fan choices, CPU Focus preview and temperature/latency capture thresholds. Sensor collection and updates retain Mac providers. |
| Charts | Add CPU System shading, dual network directions and disk read/write and latency lanes. Preserve gaps, device boundaries, shared network scales, detail-lane selection and native throughput units. Overlay washes stop above two resources. Short disk plots keep the read/write legend in the main lane and suppress labels that cannot fit. Windows commit and dedicated VRAM are not inferred. |
| Processes | Preserve shared header, supported metric columns, ranking, pinning, grouping and action bar. Add explicit resident-memory header help. Add confirmed Suspend/Resume for eligible live individual processes, with lifetime-bound native signaling and quit cleanup. Windows GPU/handle metrics, affinity and priority mutation remain unsupported. |
| Jobs | Order Workers/Pinned only before status as in Services. Preserve loaded launchd inventory, current-user controls, worker exclusions and resident-memory semantics. |
| Connections | Combined traffic history is independent of sorting; action bar shows selected-session byte totals; the unfiltered header shows period totals. Unavailable traffic sorts fall back to TCP while preserving the preferred sort. Historical process navigation stays at the retained moment and validates identity/path. Existing correlated restart archives already preserve endpoints and traffic on the same boot; older session-only documentation was incorrect. |
| Usage | Keep the complete selected interval visible in the wrapping coverage notice. Historical process navigation preserves the selected sample; live/expired identities cannot replace it. Add unfiltered Total/Active counts and show the selected dates once. Native CPU/I/O totals remain; per-process GPU time is unavailable. |

Search and row limits synchronize across the four activity tabs. The earlier
December 4 text describing independent controls was inaccurate; implementation
and shared-filter regression tests are the authority.

Validation for 4.0.1/build 93: zero-warning Release build, 878 passing Mac tests (one gallery skip), 1,615 passing portable tests, 15 release-tool tests, ten-language localization audit (1,250 catalog keys, zero errors), and native collector smokes. Thermal/latency rules, fan/GPU selection, short chart layouts, traffic sort fallback/totals and native disposable-child Suspend/Resume are covered. Light/dark English/German/Japanese renders were inspected. See `artifacts/remaining-gaps-verification-final.log`. Native Intel, macOS 15, signing and distribution gates remain separate.

## Remaining layout parity — December 4, 2026

MacMon 0.39.0/build 72 aligns the remaining dashboard layout with pinned WinMon
5.8.3: shared activity search/limit header, Processes/Jobs/Connections/Usage order,
sort/filter/count strip, popup chart resources, relative live time labels,
36-pixel minimum table rows and eight-pixel outer margins. Application actions
move to More/native menus; Compact's Full/always-on-top footer reduces its height
to 186 pixels while keeping controls out of the title bar. Saved tab selections
migrate through `TabOrderVersion=2`; search and limits synchronize across the four views.

Native macOS menu placement, supported metrics and Jobs terminology are deliberate
platform differences. CLI, MCP and user-facing performance tools remain deferred.

Verification: zero-warning Release build; 735 Mac tests (one gallery skip),
15 release-tool tests and 964-key localization audit pass. Final focused checks
cover 16 shell/popup tests, including real pointer opening of Auto Capture,
resource configuration and More, unchanged plot bounds, and dismissal on collapse.
Arm64 package/native collector smokes pass. English, German and Japanese minimum
width renders were reviewed. On the unlocked Mac, all four tabs expose their own
search/limit controls; a Process query survives switching through Jobs,
Connections and Usage. The 186-pixel Compact footer was visually checked.
The desktop-control tool omits the native popup windows from its captures.
On December 4, the maintainer visually reviewed build 72 and confirmed that the
gear/More menus look good, closing the remaining layout acceptance gate.
The layout-parity implementation and acceptance goal is complete. Separate
hardware, signing and distribution gates in RELEASING.md remain unchanged.

## Chart and toolbar alignment — December 4, 2026

MacMon 0.38.0/build 71 replaces the two Live/Capture buttons with one
Pause/Return to Live control (F8). The chart footer holds that control, selected
time, continued-collection status and time ranges. Header layout/configuration
stays left; History and Auto Capture sit right beside the collapse control.
The configuration button has a 38×36 target and a 22-pixel vector gear.
Full and Compact action toolbars now sit below the native title bar; Compact
height increases to 224 pixels to retain its gauge space.

Pause/resume tests retain the selected sample while new samples arrive without
opening a capture card. Explicit chart inspection still opens the card.
Minimum-width layout checks cover all ten languages; English, German and
Japanese footer renders were reviewed. CLI, MCP and performance tools remain
post-release work.

Verification: zero-warning Release build, 734 Mac tests (one gallery skip),
15 release-tool tests, 960-key localization audit and arm64 native package
smokes pass. Final icon/layout checks pass in 280 focused cases. On the unlocked
Mac, Return to Live and F8 pause/resume update the footer without opening a
capture card; the selected time and continued-collection status are visible.
Full/Compact switching confirms the separate action toolbars and preserved gauge
space. Build 71 was left running in Full/Live for manual testing.

## Native top menu parity — December 4, 2026

MacMon 0.37.0/build 70 exposes the WinMon initial-release File/View/Tools/Help
actions in the macOS top menu: open incident, export, Full/Compact, always on
top, History, hardware, Guide, keyboard shortcuts and About. Settings and Quit
stay in the standard application menu. All ten languages include the new labels.
CLI, MCP and user-facing performance tools remain deferred after initial release.

Verification: zero-warning Release build, 733 Mac tests (one gallery skip),
15 release-tool tests, 957-key localization audit, native package smokes and
eight final focused desktop tests pass. Native observation confirms all four
top-level menus, File commands and ⌘E routing to Export CSV. Stale menu-item
targets and empty modal accessibility trees prevent claiming a complete native
click walkthrough; that gate remains in RELEASING.md.

The unlocked palette walkthrough verified creation/edit/rename, Settings
cancellation/save, native export/import, collision naming and malformed-file
recovery. Disk evidence preserves original #123456 and renamed #ABCDEF colors
and the selected custom ID. Relaunch/contrast acceptance remains open.

## Initial release and follow-on scope

Release planning decision, December 4, 2026: MacMon CLI, MCP, and performance
tools are follow-on work after the initial release. They are not initial-release
requirements or release blockers.

| Feature | Planned delivery |
| --- | --- |
| MacMon CLI | Follow-on after the initial release |
| MacMon MCP server and diagnostic tools | Follow-on after the initial release |
| User-facing performance tools: Performance Tests window, CPU/GPU stress tests, and memory, disk, and network speed tests | Follow-on after the initial release |

This deferral does not include internal benchmarks, performance regression
checks, or release validation needed to ship the initial desktop app.

## Historical parity implementation plan — December 4, 2026

Target: WinMon 5.8.3, commit `ba9e9a3e6558bada2e53f581d100d552a52113b3`
(December 4, 2026). The current implementation evidence is recorded in this table
and the dated development entries. The 4.0.6 baseline below remains historical
and does not by itself establish acceptance against this newer target.

| Order | Initial-release work | Status |
| --- | --- | --- |
| 1 | Isolate UI test profiles; migrate current MonCore and rebase portable network/lifetime/retention contracts | Complete: MonCore 5.8.3-macos.2, clean pinned bootstrap, 1,603 portable tests, 682 Mac tests (1 gallery skip), 15 release-tool tests, localization audit and native smokes pass |
| 2 | History investigation with before/during/after comparisons and durable save/reopen incidents | Complete: 0.31.0/build 62; 1,604 portable tests, 687 Mac tests (1 gallery skip), localization/release/native smokes pass. Ten-language light/dark renders inspected; isolated native save/list/reopen/traffic walkthrough passed. Reload Copy/error handling has a dedicated regression. |
| 3 | Periodic recovery checkpoints, pre/post-trigger incidents, supported application/Job capture rules | Complete: 0.32.0/build 63; 1,605 portable and 699 Mac tests pass (1 gallery skip), 15 release-tool tests and native smokes pass. Isolated forced-stop/restart restored 62 samples; an automatic incident preserved 32 observations and 30 seconds of post-trigger context. |
| 4 | Historical-period, daily and weekly Usage; 24-hour and 7-day resource trends | Complete: 0.33.0/build 64; MonCore 5.8.3-macos.6, 1,610 portable and 706 Mac tests pass (1 gallery skip), 15 release-tool tests, 909-key localization audit and native smokes pass. Final targeted archive/layout checks: 20 pass. Isolated crash/restart preserved 61 investigation frames, two minute buckets and 60 seconds of daily Usage; restart extended Usage to 89 seconds without replay. Trend light/dark renders cover ten languages; minimum-size Usage and English/Japanese trend renders inspected. |
| 5 | Opt-in latency probes and network investigation | Complete: 0.34.0/build 65; 721 Mac tests pass (1 gallery skip), 15 release-tool tests, 919-key localization audit and native smokes including IPv4/IPv6 loopback echo pass. Ten-language light/dark settings/History renders; English settings and Japanese History inspected. Isolated disabled/enabled packaged profiles recorded 0/6 incident readings and 0/8 minute replies, respectively. |
| 6 | Named/custom chart palette editing and import/export | Complete implementation: 0.35.0/build 66; 729 Mac tests pass (1 gallery skip), 15 release-tool tests, 944-key localization audit and native package smokes pass. Final editor layout: 3 focused UI tests pass. Ten-language light/dark library/editor renders; English library, German and Japanese editor inspected. Unlocked native picker/cancellation/collision/error acceptance passed; relaunch/contrast remains open as recorded above. |
| 7 | Evidence-backed native capability review and release acceptance | Local implementation/verification complete: 0.36.0/build 69, MonCore 5.8.3-macos.8; 1,613 portable and 732 Mac tests pass (1 gallery skip), 15 release-tool tests, 951-key localization audit and arm64/Rosetta x64 smokes pass. The compact codec fixes the reproduced dense archive limit without raising safety budgets. Forced recovery and a 2,100-second default-retention run passed: resource history held at 1,800, bounded traffic/Usage shortened honestly, peak RSS 607.53 MiB. Full 1,800-observation incident save/reopen passed. Hardware/signing and remaining manual picker/status-item gates are recorded in RELEASING.md. |

The initial-release implementation goal is complete for the locally verified scope.
This is not a claim of signed distribution or completion of the external/manual
release gates. The native picker walkthrough has partial unlocked acceptance above;
physical Intel/macOS 15, sleep/wake/reboot/display, actual status-item selection,
Developer ID/notarization/stapling and a signed two-version upgrade remain in
[RELEASING.md](RELEASING.md).

At that initial-release planning date, CLI, MCP and user-facing performance tools were deferred; see the current status above for implemented CLI/MCP hosts.
Each slice requires applicable deterministic tests, native smokes, visual checks
for visible changes and performance/retention measurements for sampling or history
changes. Completion is recorded only after verification.

## Historical implementation and acceptance evidence

MacMon 0.30.2/build 61 completed the native Jobs retention run with incremental
worker updates. The earlier 0.30.0/build 59 sustained run exposed excessive
visual retention. Reference: WinMon 4.0.6,
`53474689c5bc5edfaa4e6dba858cfc0864dad3e8`. The original eight-stage scope is
preserved here; completed implementation is distinct from platform acceptance.
This is not a declaration of full parity or release readiness.

| Stage | Implemented behavior | Evidence and outstanding acceptance |
| --- | --- | --- |
| 1. Shared core | Reproducible MonCore 4.0.6-macos.8; Unix lifetime/path identities; bounded native ownership and byte windows; Windows defaults preserved. | `dependencies/moncore/README.md`, portable patch and locked package identities; full WinMon solution cross-build in parity audit. Windows execution remains unverified. |
| 2. Dashboard | Independent retention/chart ranges; collapse restoration; chart preferences; decimal interface throughput; source-aware histories. | Chart/configuration tests; corrected collapsed native startup in `artifacts/parity-support/gui-profile-final/validation.json`. |
| 3. Peaks | Gauge peak windows, time and reset/source semantics; chart-aligned resource details. | Gauge parity/history tests and package resource smokes. |
| 4. Logical CPU | Fixed 0–100% per logical processor; shared range/inspection and gaps. | Logical chart tests/renders and native logical-CPU smoke. No invented efficiency/performance mapping. |
| 5. Connections | Native TCP/UDP endpoint census; ordinary-user per-app receive/send rates, observed totals and history; partial coverage; executable groups and CSV. | IPv4/IPv6 endpoint smokes plus exact 139,264-byte traffic fixture each direction/family; native sustained and retention-rollover runs in DEVELOPMENT.md. |
| 6. Jobs | Current bootstrap-context jobs; fresh lifetime-checked confirmed Start/Stop/Restart; persisted pins; inline descendants; conservative optional totals; CSV. | Disposable user-job native control test, native Guide→Jobs→inline-host walkthrough, ancestry/unknown/limit tests. Other contexts and persistent launch configuration are intentionally outside the implemented control surface. |
| 7. Product/support | Hardware/Guide/About with Show me; bounded private diagnostics; current version/build and native application registration; optional menu bar and independent full/compact anchors. | 0.19 native support acceptance; 0.20 offscreen/menu-exporter/timed-shutdown run. 0.22 native close/minimize/reveal, Full/Compact and application Quit pass with a single sampler and growing hidden histories; status-item command selection remains unexercised by the native UI tool. Of the original eight additional languages, German, French, Japanese, Korean, Polish, Brazilian Portuguese, Russian and Simplified Chinese now have complete catalogs (816 matching keys across ten enabled languages) and enabled-language layout/format/accessibility-label checks. Native acceptance includes saved language switching and cancellation, monitoring settings, Japanese Guide, Korean/Polish Connections, and current native process properties in German/French/Japanese/Korean/Polish/Brazilian Portuguese/Russian. The 0.28 isolated run completes the previously pending French/Japanese/Korean property-dialog checks. The 0.29 native run verifies Russian Guide→Connections routing, properties, settings, saved language changes and cancellation. Chinese native settings, process properties, saved language switching and cancellation pass; final Guide text uses the same translated tab names. All original catalogs are implemented. Build 61 completed the 35-minute native Jobs and traffic run with expanded worker rows. See the measurements below. |
| 8. Advanced capabilities | Native current footprint/open-file/nice inspection; explicit GPU Usage/per-process GPU/priority mutation/dump limitations in About. | [Capability decisions and sources](MACOS-CAPABILITIES.md); dual-architecture SDK layout checks, exact-lifetime tests and controlled open/close descriptor fixture. The 0.21 native property walkthrough displayed footprint/open files/nice, Regular application and version/build. The 0.22 native run verifies corrected single-sampler reopen behavior and direct About routing. |

Available machine checks are on Apple Silicon/macOS 26. The x64 package passes its runtime, resource, endpoint, exact-byte traffic, launchd,
registration, process-resource and hardware smokes under installed Rosetta. This
found and corrected a process/kernel clock-domain mismatch. Translation does not
establish physical Intel execution. macOS 15 execution, physical sleep/wake/reboot and
display changes remain external hardware gates. Developer ID signing,
notarization/stapling and signed Sparkle upgrade acceptance require an appropriate
identity and release environment; the current development archives are ad-hoc
signed. See DEVELOPMENT.md and RELEASING.md for the detailed gate records.

Build 61 sampled for 2,100.6 seconds and exited normally. Job inventory was fresh
in all 2,100 observations and populated worker rows were present in 2,013.
Resource history held 1,800 observations throughout the final five minutes.
Connection history reached its entry budget after 20.3 minutes and ended with
1,081 observations. Traffic stayed available and the UI reports shorter byte
windows as partial. Resident memory peaked at 876 MiB, compared with 4,252 MiB
in build 59. Median resident memory rose from 856 to 873 MiB between the first
and last 100-second windows after rollover. CPU averaged 6.33% of one core over
the final five minutes. See `artifacts/parity-completion-audit/final-jobs-rollover/measurements.json`.


The remaining local acceptance check requires selecting commands from the
visible macOS status item. Build 61 had a native menu exporter throughout its
short menu session, and the focused regression verified dispatch for all seven
menu items. The desktop tool exposed only the application menu. See the manual
procedure in RELEASING.md.


## Eight-area follow-up — December 5, 2026, build 94

The remaining supported gaps from the build 93 review are implemented: visible
process-action results and native-confirmed suspension indicators; primary and
secondary disk-temperature capture rules; collapsed full-window minimum heights;
CPU sensor-off count fallbacks and GPU fan-first order; custom global shortcut
recording; concise GPU/fan accessibility values; Total/Running Jobs counts; and
consistent seen/running Usage help and archived unknown markers. The package also
includes the existing native Preferences menu-title, chart and hardware fixes.
Windows-only metrics, controls and performance tools remain excluded.

Verification: 925 Mac tests pass (one gallery skip), 15 release-tool tests pass, Release has zero warnings/errors, localization is clean, and native smokes pass. Evidence: `artifacts/parity-followup-verified.log`; final shortcut checks: `artifacts/parity-followup-final-shortcuts.log`.

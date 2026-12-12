# Native MacMon parity follow-up — December 12, 2026

MacMon **6.0.4/build 98** passes the current Saved incidents crash regression on this Mac in Dark and Light with native accessibility inspection active. Connection row names now describe the displayed app and measurements. History no longer enables a thermal overlay for a resource without recorded thermal observations. Partial recordings retain gaps and populated recordings retain their units and scale.

The [December 11 comparison](native-macos-2026-12-11.md) is historical **6.0.3** evidence, not the current defect list. Its original evidence remains intact. This follow-up is native macOS acceptance; headless regression tests and derived fixtures are identified separately below. Actual VoiceOver speech was **not** tested.

## Findings disposition

| Original finding | Fix / changed files | Current verification | Remaining limits |
| --- | --- | --- | --- |
| Saved incidents Open terminates app | Existing commit `10c43bd06a68214bd330f41e134cf0a4efb8996d`, already an ancestor of HEAD; no replacement fix needed | Dark and Light: save selected moment → Saved incidents → select → populated preview → Open; refresh, Command-click deselection/reselection, close with populated preview, and direct native-picker reopen succeed with AX inspection active. Four existing focused clearing tests pass. | Polite populated / Off-before-empty settings verified by tests and code; no VoiceOver speech or announcement audio acceptance. Historical crash is resolved in this tested scope. |
| Connection rows expose `ConnectionRow` / `ProcessUsage` internals | [ConnectionsPresentation.cs](../../src/MacMon/ConnectionsPresentation.cs), [ConnectionsView.axaml](../../src/MacMon/ConnectionsView.axaml) | Both native AX trees expose app/PID, TCP/UDP, receive/send rates, selected byte period/totals and coverage. Focused tests cover unavailable endpoints, unavailable traffic, zero, partial coverage and exclusion of paths/record internals. | AX inspection, not VoiceOver. Endpoint addresses remain in the explicit detail surface, not the concise row name. |
| History has active Temperature legend and 0–100 °C scale with no recorded thermals | [HistoryWindow.axaml.cs](../../src/MacMon/HistoryWindow.axaml.cs) derives sensor availability from displayed samples for the selected resource | Native retained/saved sensor-free history has no overlay; reopening it while live hardware sensors are enabled still has no overlay. Native thermal save/reopen retains scale. Complete/partial saved fixtures inspected in both themes; six missing middle readings remain a visible gap. Celsius and Fahrenheit verified. | Deterministic intermittent-coverage cases use explicitly derived fixtures, not a hardware fault. Dedicated temperature mode retains its existing unavailable message. |
| Current-looking parity documentation still defers CLI/MCP | [PARITY-STATUS.md](../PARITY-STATUS.md), annotation on original comparison, this report | Current dated section identifies 6.0.4 and implemented CLI/MCP; older sections explicitly scoped as historical. Local links checked. | Sibling galleries and Windows/Linux native acceptance were not changed or repeated. |

Regression coverage is in [NativeParityFollowupTests.cs](../../tests/MonCore.MacOS.Tests/NativeParityFollowupTests.cs). It tests retained and serialized/reloaded saved recordings, no data, gap-only readings, partial and complete CPU readings, GPU resource switching, and Celsius/Fahrenheit. Native captures below supply theme acceptance; these tests use Avalonia Headless and are not native screenshots.

## Source and environment

| Item | Observed value |
| --- | --- |
| Checkout / initial status | Existing `/Users/blakeman/MacMon`; clean before work; no applicable `AGENTS.md` in checkout or ancestor directories |
| Source | `b15252473486163d5ace41946df64c07d278f97f` plus the uncommitted source/test changes linked above |
| Product / GUI dependencies | 6.0.4, bundle build 98; Avalonia Desktop/Themes/Headless 12.1.4; net10.0 |
| SDK / runtime | `global.json`: 10.0.401 with `latestPatch`; installed SDK 10.0.401; host and self-contained package runtime 10.0.14 |
| Pinned shared packages | MonCore 6.0.2-macos.3; Headless/Terminal/Mcp 0.1.0-preview.4-macos.7; already present in local feed |
| OS / toolchain | macOS 26.6.2 (25G83); Xcode 26.6 (17F113); selected macOS SDK 26.5; osx-arm64 |
| Hardware | Mac mini (Mac14,12), Apple M2 Pro, 10 CPU cores (6 performance / 4 efficiency), 16 GiB RAM; integrated 16-core Apple GPU |
| Display | AppKit frame 1920 × 1080 points; mode 1920 × 1080 pixels; backing scale 1.0; visible frame `(0,85,1920,965)` |
| Date / locale | December 12, 2026, America/Chicago (UTC−06:00); app English; Classic palette |
| Devices | Primary physical `disk0 · APPLE SSD AP0512Z Media`; secondary None; fixed `en1`; Automatic GPU → Apple M2 Pro; all machine CPUs |
| Test bundle | `artifacts/native-followup-package/osx-arm64/MacMon.app`, fresh repository package, ad-hoc signature verified |
| Executable SHA-256 | `17f2cc748c144ad995abd72cd4ba320a4b3ea780cc47e9736eb3e93257341184` |
| Profile | Explicit marked `artifacts/native-followup-profile`; traffic on, probes/automatic captures off; sensors initially off, later on for thermal checks |

Versions were discovered locally before any external documentation lookup; none was needed for these changes. Inspected the subsequent fixes between the original comparison and HEAD, including preview clearing, traffic clock handling, saved metric/privacy fixes, CLI exports and MCP recording preservation. No dependencies or versions were changed. `tools/bootstrap-shared.sh` was inspected; its pinned immutable-source export was unnecessary because all required packages were staged. No sibling checkout was modified.

The executable command line was checked with `ps`: the first acceptance PID **49193** ran the exact follow-up bundle with `--diagnostic-profile` and `--diagnostic-seconds 3600`. Later thermal sessions used the same bundle and profile. The installed `/Applications/MacMon.app` was not used as evidence. `codesign --verify --deep --strict` completed with exit 0. The bundle's runtime smoke reports .NET 10.0.14.

## Commands and completed results

All commands ran from the checkout root. Logs and private recordings/CSV remain in ignored `artifacts/`.

```sh
# Focused final run: exit 0, 9 passed / 0 failed / 0 skipped
dotnet test tests/MonCore.MacOS.Tests/MonCore.MacOS.Tests.csproj \
  -c Release --no-restore -m:1 -p:UseSharedCompilation=false \
  --filter 'FullyQualifiedName~NativeParityFollowupTests|FullyQualifiedName~ClearingSavedPreview' \
  > artifacts/native-followup-focused-final.log 2>&1

# Full repository native gate: exit 0
bash tools/verify.sh --smoke > artifacts/native-followup-verify.log 2>&1

# Fresh app bundle and package smokes: exit 0
MACMON_PACKAGE_ROOT=artifacts/native-followup-package \
  bash tools/package-app.sh > artifacts/native-followup-package.log 2>&1

# Initial GUI launch; subsequent launches use the same arguments and different log names
artifacts/native-followup-package/osx-arm64/MacMon.app/Contents/MacOS/MacMon \
  --diagnostic-profile /Users/blakeman/MacMon/artifacts/native-followup-profile \
  --diagnostic-seconds 3600 > artifacts/native-followup-gui.log 2>&1

codesign --verify --deep --strict artifacts/native-followup-package/osx-arm64/MacMon.app
shasum -a 256 artifacts/native-followup-package/osx-arm64/MacMon.app/Contents/MacOS/MacMon
git diff --check
```

| Full gate stage | Completed result |
| --- | --- |
| Locked restore / Release solution build | Exit 0; 0 .NET warnings, 0 errors; build 4.83 s |
| Shared package provenance | 4 archives / 14 build outputs match locks and provenance |
| Startup inventory / C checks | XML/binary plist and bounded/error cases pass; arm64/x86_64 syntax/layout checks pass |
| Localization | CLI 208 keys; GUI audit 980 source keys / 1,357 catalog keys, 0 errors |
| Mac tests | **1,028 passed, 1 skipped, 0 failed**, 2 m 53 s; gallery intentionally skipped |
| Host tests | **313 passed, 0 skipped, 0 failed**, 1 m 18 s |
| Python tool tests | **27 passed**, 8.495 s; expected negative signing-test diagnostic precedes `OK` |
| Native smokes | Resources, probes, endpoints, traffic, launchd inventory, application registration, exact-lifetime process resources, disk sensors, hardware sensors and hardware inventory complete; gate exit 0 |
| Fresh bundle | Self-contained runtime and package resource/endpoint/traffic/launchd/sensor/application/process-resource smokes complete; package exit 0 |

The separate Swift startup checker emits the existing `sessionLoginItems` deprecation warning; the entire gate is not warning-free. No opt-in launchd control test was requested or run in this follow-up; no unrelated process/service was controlled.

Earlier attempts are not passes: the initial focused command without `-m:1 -p:UseSharedCompilation=false` failed under the sandbox with IPC socket permission errors (exit 1). The first native focused run had **7 passed / 2 failed**, exit 1, because the newly added thermal fixture used an invalid empty sensor-generation GUID. Correcting that fixture yielded the final 9/9 pass above. The full gate used the corrected source.

The first three disposable GUI instances were deliberately stopped with SIGTERM (exit **143**) while recovering native-menu tooling and changing only the isolated profile. The final thermal and Light export isolated sessions closed normally (exit **0** each). A post-close AX read automatically launched an extra instance of the same bundle without diagnostic arguments; it was identified by its executable path and stopped immediately with SIGTERM. No capture from that ordinary-profile relaunch is included, and no settings were changed through it. It may have sampled briefly; the profile-isolation claim does not cover that tool-induced relaunch.

## Native walkthrough and recording round trip

Dark and Light were selected through app Preferences and, for later thermal sessions, the isolated app profile on relaunch. System theme/display settings were not changed. Full-window captures are **1100 × 900** outer window pixels/points; minimum width is **800 × 900**; Compact is **1000 × 166**. History is **1000 × 788**, Preferences **780 × 796**, and CSV controls **510 × 579**. At scale 1.0 these outer bounds equal DIPs; content-only bounds are not asserted.

Both themes exercised live dashboard, Individual/Grouped Processes, pinned filtering, Jobs inventory, Connections, Session Usage, Startup, History, both incident reopen routes, Preferences and keyboard focus. Dark pinned `dotnet` while the verification workload was active (12 members); Light correctly retained it as unavailable after those processes exited. No workload was signaled or ended; the repository verification itself supplied sufficient CPU activity, so no additional stress process was needed. Startup was inspected first with Apple items hidden, then captured filtered to system LaunchAgents. Usage captures filter to the system ScreensharingAgent to avoid private executable paths. Connections captures expose counts/traffic, not endpoint details.

The Dark retained History snapshot held **368 observations**. Peak selected **2026-12-12 14:44:00.635733−06:00**, CPU **47.118301314459046%** (display 47.1%). Comparison was **36.1% before / 33.0% during / 26.7% after**. Saving ±30 seconds retained **40 observations**, including one startup gap, selected index **9**. Both Saved incidents Open and the direct native picker reopened that same moment and values. Light saved a second copy of the same selected investigation and repeated preview → refresh → deselection/reselection → Open. Both themes closed a populated preview safely. Useful populated preview information remained in the AX tree; automated tests verify Polite when populated and Off before clearing.

The native dashboard **Resource history / All retained history** CSV export contained **426 rows**. The selected UTC row `2026-12-12T20:44:00.6357330Z` matches incident CPU exactly, memory **12,386,566,144 bytes** exactly, and receive **58,353.256057851628 B/s** within floating-point representation. Thermal CSV cells remain empty for this sensor-free observation. The Light incident preserves all observations and the selected index after normalizing the loader's monotonic-clock rebase; wall timestamps and measurement values are unchanged. Private assertion results are in `artifacts/native-followup-roundtrip.json`. Native filename text entry initially inserted text into the default CSV name; the generated CSV was identified and renamed locally to `followup-resources.csv` before checking its contents. No measurement rows were edited.

After enabling native sensors in the isolated profile, a second live snapshot retained **20 observations / 1 baseline gap** and actual AppleSMC CPU/GPU plus NVMe disk temperatures. Native save/reopen retained its thermal overlay. Two explicitly **derived fixtures** from that recording test deterministic availability: `fixture-present.mmincident` keeps all **19 non-gap** observations; `fixture-partial.mmincident` removes only six middle CPU-temperature observations (**13/19** remain). The original native thermal recording is unchanged. The native chart displays the resulting gap without joining it, in Dark/Celsius and Light/Fahrenheit (30/40/50 °C ↔ 86/104/122 °F). The sensor-free original still has no overlay with live sensors on in either theme. This establishes recording-based presentation rather than a current-hardware check.

Keyboard verification includes Dark Peak → Tab with visible Previous focus and Light chart selection → Left → Tab with visible slider focus at the original interval gap. Full/Compact keyboard switching and Escape restoration worked. This is targeted keyboard navigation, not exhaustive assistive-technology certification.

Native menu targets sometimes became stale across tool calls (`element ID is no longer valid`), and native picker path/name entry occasionally needed explicit `setValue`. Opening and selecting Preferences within one tool interaction resolved the menu targeting issue; Light Preferences was finally inspected and captured. These are tool interaction observations, not a reproduced app crash. Earlier recovery restarts are disclosed above.

## Screenshot register

All **38** files below are unaltered native application-window JPEG captures. They were decoded, dimension-checked, and visually inspected, including contact sheets kept only in `artifacts/`. Purple titlebar/pointer indicators belong to the desktop-control session. No screenshot was fabricated or replaced by a headless render. No pixel redaction was needed: capture filters avoid private paths/endpoints; raw AX trees and incident/CSV files remain private. Preferences charts are illustrative preview data.

Common metadata is the environment above. Most captures use Celsius with sensors off. Dark narrow/Compact and thermal captures use sensors on; Light fixture/absent-sensors-on/keyboard/Preferences captures use sensors on and Fahrenheit. Earlier Light dashboard/tab/round-trip captures use Celsius with sensors off. The final Light export controls use Fahrenheit with sensors on. Themes are app themes, not OS settings.

| View / data | Dark | Light | Outer size |
| --- | --- | --- | --- |
| Live dashboard / Individual | [Dark](assets/native-macos-followup-2026-12-12/dark-dashboard.jpg) | [Light](assets/native-macos-followup-2026-12-12/light-dashboard.jpg) | 1100 × 900 |
| Grouped Processes / live | [Dark](assets/native-macos-followup-2026-12-12/dark-grouped.jpg) | [Light](assets/native-macos-followup-2026-12-12/light-grouped.jpg) | 1100 × 900 |
| Pinned / live or unavailable | [Dark](assets/native-macos-followup-2026-12-12/dark-pinned.jpg) | [Light](assets/native-macos-followup-2026-12-12/light-pinned.jpg) | 1100 × 900 |
| Minimum width / live | [Dark](assets/native-macos-followup-2026-12-12/dark-narrow.jpg) | [Light](assets/native-macos-followup-2026-12-12/light-narrow.jpg) | 800 × 900 |
| Compact / live | [Dark](assets/native-macos-followup-2026-12-12/dark-compact.jpg) | [Light](assets/native-macos-followup-2026-12-12/light-compact.jpg) | 1000 × 166 |
| Jobs / live inventory | [Dark](assets/native-macos-followup-2026-12-12/dark-jobs.jpg) | [Light](assets/native-macos-followup-2026-12-12/light-jobs.jpg) | 1100 × 900 |
| Connections / live | [Dark](assets/native-macos-followup-2026-12-12/dark-connections.jpg) | [Light](assets/native-macos-followup-2026-12-12/light-connections.jpg) | 1100 × 900 |
| Usage / live Session, system filter | [Dark](assets/native-macos-followup-2026-12-12/dark-usage.jpg) | [Light](assets/native-macos-followup-2026-12-12/light-usage.jpg) | 1100 × 900 |
| Startup / system filter | [Dark](assets/native-macos-followup-2026-12-12/dark-startup.jpg) | [Light](assets/native-macos-followup-2026-12-12/light-startup.jpg) | 1100 × 900 |
| Retained selected CPU moment / keyboard focus | [Dark](assets/native-macos-followup-2026-12-12/dark-history-selected.jpg) | — | 1000 × 788 |
| Saved list / populated preview | [Dark](assets/native-macos-followup-2026-12-12/dark-saved-preview.jpg) | [Light](assets/native-macos-followup-2026-12-12/light-saved-preview.jpg) | 1000 × 788 |
| Saved-list Open / sensor-free | [Dark](assets/native-macos-followup-2026-12-12/dark-history-saved.jpg) | [Light](assets/native-macos-followup-2026-12-12/light-history-saved.jpg) | 1000 × 788 |
| Native-picker reopen / sensor-free | [Dark](assets/native-macos-followup-2026-12-12/dark-history-picker.jpg) | [Light](assets/native-macos-followup-2026-12-12/light-history-picker.jpg) | 1000 × 788 |
| Resource CSV controls / native | [Dark](assets/native-macos-followup-2026-12-12/dark-export.jpg) | [Light](assets/native-macos-followup-2026-12-12/light-export.jpg) | 510 × 579 |
| Preferences / illustrative chart preview | [Dark](assets/native-macos-followup-2026-12-12/dark-preferences.jpg) | [Light](assets/native-macos-followup-2026-12-12/light-preferences.jpg) | 780 × 796 |
| Native thermal retained / saved | [Retained](assets/native-macos-followup-2026-12-12/dark-history-thermal-live.jpg), [saved](assets/native-macos-followup-2026-12-12/dark-history-thermal-saved.jpg) | — | 1000 × 788 |
| Saved complete thermal **derived fixture** | [Dark °C](assets/native-macos-followup-2026-12-12/dark-history-fixture-present.jpg) | [Light °F](assets/native-macos-followup-2026-12-12/light-history-fixture-present.jpg) | 1000 × 788 |
| Saved partial thermal **derived fixture** | [Dark °C](assets/native-macos-followup-2026-12-12/dark-history-fixture-partial.jpg) | [Light °F](assets/native-macos-followup-2026-12-12/light-history-fixture-partial.jpg) | 1000 × 788 |
| Sensor-free saved recording / live sensors on | [Dark](assets/native-macos-followup-2026-12-12/dark-history-absent-sensors-on.jpg) | [Light](assets/native-macos-followup-2026-12-12/light-history-absent-sensors-on.jpg) | 1000 × 788 |
| Keyboard gap selection / slider focus | — | [Light](assets/native-macos-followup-2026-12-12/light-history-keyboard.jpg) | 1000 × 788 |

## Remaining issues and acceptance boundaries

- Native AX inspection also exposed generated `HistoryComparisonRow` descriptions in History's comparison table. That separate naming issue remains; this change addresses the requested connection rows. Actual VoiceOver speech, duplicate announcements and focus order across every control remain untested.
- The full matched tab/theme walkthrough uses 1100 × 900. Minimum-width and Compact checks cover the dashboard layout in both themes; they do not repeat every tab at minimum width. Dark CSV values were checked against the same recording reopened in both themes. A separate Light Resource history / All retained history export also completed through the native picker; it contains 11 rows from the final live session, with CPU and Celsius thermal columns populated despite Fahrenheit display.
- Native menu targeting and automatic post-close relaunch behavior of the computer-use tool are recorded above. They do not invalidate the observed successful incident routes, but profile isolation was interrupted by the brief extra launch after shutdown.
- Physical Intel, macOS 15, Retina/multiple displays, sleep/wake/reboot, device removal, signing/notarization, upgrades, automatic capture triggers, calendar Usage, sustained retention and Windows/Linux native acceptance are outside this follow-up. No distribution readiness claim is made.

Implementation and acceptance were completed uncommitted for review; the user subsequently explicitly requested a commit. No publish, push, dependency upgrade or version bump was performed. Initial Git status was clean; final scoped paths are the three source files, the regression test, two updated documents, this follow-up and its screenshot directory. Local Markdown targets and all registered images were checked; `git diff --check` passes.

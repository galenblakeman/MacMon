# Native MacMon comparison — December 11, 2026

> **Follow-up, December 12, 2026:** This report preserves the original 6.0.3 evidence. See the [6.0.4 native follow-up](native-macos-followup-2026-12-12.md) for subsequent fixes and current verification; the findings below are historical observations.

MacMon 6.0.3 supports the principal live-monitoring and evidence tasks shared with WinMon and LnxMon. Native investigation, incident saving, direct file reopening, and CSV export worked. **Opening an incident from the Saved incidents list crashed the desktop twice**, once in each theme. This is the highest-priority finding. The same file opened through the native file picker and exported successfully, so the evidence was recoverable.

This is a native **macOS** acceptance session, with a documentation and gallery comparison against pinned sibling sources. It is not Windows or Linux native acceptance. Passing automated verification did not catch the native accessibility crash.

## Identity, environment, and version drift

| Item | Observed value |
| --- | --- |
| Repository root | `/Users/blakeman/MacMon` |
| Source commit tested | `775e5872afa7519775e7b4f692cc9ec887fdd123` |
| Working tree before work | Clean; no applicable repository `AGENTS.md` found |
| Product | MacMon **6.0.3**, bundle build **97**, Avalonia **12.1.4** |
| .NET SDK / runtime | **10.0.401** / **10.0.14**, `osx-arm64`; SDK agrees with `global.json` |
| Apple toolchain | Xcode **26.6**, build **17F113**; selected macOS SDK **26.5** |
| OS | macOS **26.6.2**, build **25G83** |
| Hardware | Mac mini, Apple M2 Pro, 16 GiB RAM, 10 logical CPU readings; integrated Apple GPU |
| Active display | AppKit frame **1920 × 1080 points**, mode **1920 × 1080 pixels**, backing scale **1.0 / 100%** |
| Available display area | AppKit `(0, 85, 1920, 965)`; display name empty in this session |
| Session date / time zone | December 11, 2026, America/Chicago (UTC−06:00); UTC logs cross into December 12 |
| Test package | `artifacts/native-comparison-package/osx-arm64/MacMon.app`, built here and ad-hoc signed |
| Isolated profile | `artifacts/native-comparison-profile`; ordinary preferences were not used for test captures |

The already-running `/Applications/MacMon.app` displayed **6.0.2**, one patch behind the requested MacMon 6.0.3 baseline. It was closed before using the fresh package. Every screenshot linked below is from the repository's **6.0.3** package, not the older installation.

| Starting reference | Source actually compared | Drift / evidence boundary |
| --- | --- | --- |
| WinMon 6.0.3 | [Pinned source `a7cc213e599c4f284569c093dfaf5919a0cb1345`](https://github.com/galenblakeman/WinMon/tree/a7cc213e599c4f284569c093dfaf5919a0cb1345), product metadata 6.0.3 | No source-version drift. Local `/Users/blakeman/WinMon` is 6.0.2 at `8d28221dba2604bb7e19e0d5dafcc454ada63736`; its behavior was not substituted for 6.0.3. |
| MacMon 6.0.3 | This checkout and fresh native package | No tested-source drift; installed app drift noted above. |
| LnxMon 6.1.0 | [Pinned source `702e18c2ca9fd7304995c03232abf1a4e00d9ccf`](https://github.com/galenblakeman/LnxMon/tree/702e18c2ca9fd7304995c03232abf1a4e00d9ccf), product metadata 6.1.0 | No source-version drift. The inspected dashboard gallery image visibly says **6.0.0**. |

WinMon's [gallery provenance](https://github.com/galenblakeman/WinMon/blob/a7cc213e599c4f284569c093dfaf5919a0cb1345/docs/example/README.md) identifies its main desktop examples as **6.0.0**, Windows build 26300, with illustrative identities and measurements in Windows-composed windows. Its dashboard image was inspected locally and verified identical to the pinned remote image by Git blob SHA `5cbf9686eaffa41c6b9abcb5fbf82bc04bcf6336`. These are native fixture captures from an earlier version, not fresh 6.0.3 observations.

LnxMon's [gallery provenance](https://github.com/galenblakeman/LnxMon/blob/702e18c2ca9fd7304995c03232abf1a4e00d9ccf/docs/example/README.md) describes a real sampled demonstration workload in an isolated Linux X11 display. The [dashboard image](https://github.com/galenblakeman/LnxMon/blob/702e18c2ca9fd7304995c03232abf1a4e00d9ccf/docs/example/dashboard.png) was inspected through the connected GitHub file tool (blob `2c88eb8dd58b7cbcf7727e1fb9b9c287c05f2033`). Its visible 6.0.0 label prevents treating it as a 6.1.0 visual acceptance capture.

## Evidence and inspection scope

**N** means observed in the running MacMon app or native commands during this session. **C** means current repository code inspection. **D** means documentation, including sibling documentation at the pinned commits. **F** means a fixture or example render. Status and evidence strength are separate: a documented Present feature is not a native pass here.

Inspected current MacMon `README.md`, `Directory.Build.props`, `global.json`, the project file, `docs/APP.md`, `docs/DEVELOPMENT.md`, `docs/MACOS-CAPABILITIES.md`, `docs/PARITY-STATUS.md`, the example gallery, native verification/package scripts, process/connection presentation, main-window shortcuts, and History navigation/layout code. Sibling sources were retrieved through the connected GitHub tools; anonymous web retrieval failed and was not used as evidence.

The December 4–5 MacMon parity entries target WinMon **5.8.3** and older MacMon builds. They are historical evidence. Their statements that CLI/MCP and per-process GPU work are deferred do not describe the current 6.0.3 implementation. LnxMon's parity document also retains December 6 references and older next-work statements; the current 6.1.0 App guide and README document TCP accounting and scoped captures. No old “complete parity” statement is accepted as current native proof.

## Native verification

Commands below ran from the repository root. Pinned shared packages were already staged, so bootstrap was unnecessary. Logs and private incident/CSV evidence remain in ignored `artifacts/`; only this report and screenshots are committed.

```sh
git rev-parse --show-toplevel
git rev-parse HEAD
git status --short
sw_vers
xcodebuild -version
xcrun --show-sdk-version
dotnet --info
system_profiler SPDisplaysDataType

bash tools/verify.sh --smoke \
  > artifacts/native-comparison-verify-native.log 2>&1

MACMON_PACKAGE_ROOT=artifacts/native-comparison-package \
  bash tools/package-app.sh \
  > artifacts/native-comparison-package.log 2>&1

MACMON_LAUNCHD_CONTROL_SMOKE=1 \
  dotnet test tests/MonCore.MacOS.Tests/MonCore.MacOS.Tests.csproj \
  -c Release --no-build --no-restore \
  --filter FullyQualifiedName~LaunchdControlNativeTests \
  > artifacts/native-comparison-job-control.log 2>&1
```

| Verification | Result |
| --- | --- |
| Locked restore and Release solution build | Exit 0; **0 build warnings, 0 errors**, build 14.35 s |
| Package provenance | Four archives and 14 build outputs match provenance and locks |
| Startup native checker | XML/binary plists, triggers, disabled state, paths, malformed/bounded inputs passed |
| Native C layout/syntax checks | arm64 and x86_64 checks completed successfully |
| Localization | 980 source keys, 1,357 catalog keys, **0 errors**; CLI 208 keys |
| Mac test suite | Final summary: **1,019 passed, 1 skipped, 0 failed**, 2 m 56 s |
| Host test suite | **193 passed, 0 skipped, 0 failed**, 55 s |
| Python release/tool tests | **27 passed**, 8.364 s; expected negative signature-test message appears before `OK` |
| Native resource smoke | Baseline unavailable, then CPU, 10 logical CPUs, memory, GPU, network, disks and own process observations populated |
| Probes | IPv4/IPv6 loopback replies, 0 / 1 ms |
| Endpoints | Own IPv4/IPv6 listen/established/UDP endpoints verified; overall coverage explicitly partial |
| Traffic | Controlled **139,264 bytes received and sent** for each IP family; Provisional/Incomplete attribution quality reported |
| launchd inventory | Current Aqua context, UID 501; 517 jobs, 262 reported running and lifetime matched in that smoke |
| Application / process details | Exact lifetime accepted, altered lifetime rejected; footprint, open files and nice readable |
| Sensors | Internal disk composite temperature, CPU/GPU sensor snapshots and named fan RPM; invalidation checks passed |
| Hardware inventory | Mac mini/M2 Pro, memory, GPU, disks, volumes and adapters populated |
| Package | Self-contained .NET 10.0.14; ad-hoc signature valid; package/native smokes exit 0 |
| Opt-in disposable job control | **1 passed** in 1 s; disposable user job Start → new-lifetime Restart → Stop, then bootout/removal |

The Swift startup checker emits a **`sessionLoginItems` deprecation warning** outside the zero-warning .NET build. Do not describe the entire verification log as warning-free. Ordinary verification leaves the explicitly opt-in job mutation test unexercised; the separate command above exercised it. The gallery renderer remains intentionally skipped.

An initial sandboxed `bash tools/verify.sh --smoke > artifacts/native-comparison-verify.log 2>&1` produced no output and was cancelled. The successful run used native host access. This cancelled attempt is not a test pass or a product failure.

Display metadata came from this read-only AppKit/Quartz query, run with the workspace module cache:

```swift
import AppKit
for screen in NSScreen.screens {
    print(screen.frame, screen.visibleFrame, screen.backingScaleFactor)
    if let n = screen.deviceDescription[NSDeviceDescriptionKey("NSScreenNumber")] as? NSNumber,
       let mode = CGDisplayCopyDisplayMode(CGDirectDisplayID(n.uint32Value)) {
        print(mode.width, mode.height, mode.pixelWidth, mode.pixelHeight)
    }
}
```

## Capture register

All 31 captures are unaltered native application-window screenshots, stored as JPEG bytes returned by the desktop tool. Dimensions below are **captured outer window bounds**, including chrome, in pixels; at the observed **1.0 scale** they also equal logical points. They are not measurements of content-only client areas.

Common metadata for **every capture**: English (`en`), Classic palette, Celsius, all machine CPUs, primary physical **disk0 · APPLE SSD AP0512Z Media**, secondary disk **None**, fixed network **en1**, GPU **Automatic → Apple M2 Pro**. Hardware sensors were off in the GUI; process traffic was on; probes and automatic captures were off. The selected disk was confirmed by live gauge accessibility descriptions and the isolated saved profile. History captures retain those source identities. Preferences preview devices and waveforms are illustrative, regardless of the actual selections in the host profile.

**Live** means real collection on this Mac, with verification and desktop-control overhead present; it is not a controlled performance benchmark. **Retained** means real observations held in History. **Saved** means the durable read-only incident. **Preview** means real Preferences controls with illustrative chart data. Startup is current configuration inventory, not measured running activity. At least the first dashboard capture shows native macOS traffic-light controls; later purple chrome indicators belong to the OS desktop-control session.

| View | Dark capture / window size | Light capture / window size | Data and capture-specific state |
| --- | --- | --- | --- |
| Full dashboard / Individual Processes | [Dark](assets/native-macos-2026-12-11/dark-dashboard.jpg), 1100 × 900 | [Light](assets/native-macos-2026-12-11/light-dashboard.jpg), 1100 × 900 | Live, CPU sort, Top 10; initial 30m window is mostly unobserved time |
| Narrow dashboard | [Dark](assets/native-macos-2026-12-11/dark-narrow.jpg), 800 × 900 | [Light](assets/native-macos-2026-12-11/light-narrow.jpg), 800 × 900 | Live, Grouped, 2m; minimum width reached by native dragging |
| Compact | [Dark](assets/native-macos-2026-12-11/dark-compact.jpg), 1000 × 166 | [Light](assets/native-macos-2026-12-11/light-compact.jpg), 1000 × 166 | Live; independent Compact width, peak window 2m |
| Grouped Processes | [Dark](assets/native-macos-2026-12-11/dark-grouped.jpg), 1100 × 900 | [Light](assets/native-macos-2026-12-11/light-grouped.jpg), 1100 × 900 | Live, exact executable groups |
| Pinned Processes | [Dark](assets/native-macos-2026-12-11/dark-pinned.jpg), 1100 × 900 | [Light](assets/native-macos-2026-12-11/light-pinned.jpg), 1100 × 900 | Live; dotnet pinned in Dark, MacMon pinned in Light, above remaining ranks |
| Jobs | [Dark](assets/native-macos-2026-12-11/dark-jobs.jpg), 1100 × 900 | [Light](assets/native-macos-2026-12-11/light-jobs.jpg), 1100 × 900 | Live current bootstrap context; Include workers off, All loaded |
| Connections | [Dark](assets/native-macos-2026-12-11/dark-connections.jpg), 1100 × 900 | [Light](assets/native-macos-2026-12-11/light-connections.jpg), 1100 × 900 | Live, Receive/s sort, Last 5 min, explicit partial coverage |
| Usage | [Dark](assets/native-macos-2026-12-11/dark-usage.jpg), 1100 × 900 | [Light](assets/native-macos-2026-12-11/light-usage.jpg), 1100 × 900 | Live Session totals; different sampling sessions after crash/relaunch |
| Startup | [Dark](assets/native-macos-2026-12-11/dark-startup.jpg), 1100 × 900 | [Light](assets/native-macos-2026-12-11/light-startup.jpg), 1100 × 900 | Current configuration, All types, Apple items hidden; 2 displayed items, 3 unreadable/limited sources |
| History selected moment | [Dark](assets/native-macos-2026-12-11/dark-history-selected.jpg), 1000 × 788 | [Light](assets/native-macos-2026-12-11/light-history-selected.jpg), 1000 × 788 | Retained; Dark 19:53:30, Light 19:55:14 local; CPU/Comparison |
| Reopened incident | [Dark](assets/native-macos-2026-12-11/dark-history-reopened.jpg), 1000 × 788 | [Light](assets/native-macos-2026-12-11/light-history-reopened.jpg), 1000 × 788 | Saved, same file and selected **19:53:30**, 60 observations; direct native picker |
| Preferences / Appearance | [Dark](assets/native-macos-2026-12-11/dark-preferences.jpg), 780 × 796 | [Light](assets/native-macos-2026-12-11/light-preferences.jpg), 780 × 796 | Native controls, illustrative chart Preview; both shells captured after theme application |
| Busy group properties | [Dark](assets/native-macos-2026-12-11/dark-process-properties.jpg), 660 × 508 | — | Live observation snapshot of dotnet group; resident sum, machine CPU, PID/lifetime details |
| Related connections | [Dark](assets/native-macos-2026-12-11/dark-investigation-connections.jpg), 1100 × 900 | — | Live, shared search `dotnet`, partial coverage |
| Related Usage | [Dark](assets/native-macos-2026-12-11/dark-investigation-usage.jpg), 1100 × 900 | — | Live Session, shared search `dotnet` |
| Saved list before failing Open | — | [Light](assets/native-macos-2026-12-11/light-saved-incidents-before-open.jpg), 1000 × 788 | Saved incident preview; original file selected, Open enabled |
| Export CSV dialog | — | [Light](assets/native-macos-2026-12-11/light-export.jpg), 510 × 579 | Native controls, Resource history / All retained history |
| Keyboard chart inspection | — | [Light](assets/native-macos-2026-12-11/light-keyboard-chart.jpg), 1100 × 900 | Retained startup baseline/gap, 19:58:18; collection continues and unavailable process baseline shown |
| Focus Network scale | — | [Light](assets/native-macos-2026-12-11/light-focus-network.jpg), 1100 × 900 | Live, receive solid/send dashed, common 0–5 MB/s axis; gauge independently describes download |

## Investigation and evidence round trip

1. Launched the fresh package with a marked disposable profile:

   ```sh
   artifacts/native-comparison-package/osx-arm64/MacMon.app/Contents/MacOS/MacMon \
     --diagnostic-profile /Users/blakeman/MacMon/artifacts/native-comparison-profile \
     --diagnostic-seconds 3600
   ```

2. CPU rankings identified `dotnet` as busy while verification was running: the individual dashboard showed PID 29995 at roughly 10.6% of machine capacity. Switched to Grouped, pinned the executable, searched `dotnet`, selected it, and opened Properties. The captured Properties snapshot reported **11.4% machine CPU**, **2.4 GiB resident sum**, 12 observed members and 206 threads, with five-second averaging and duplicate shared-page caveat. These values are time-specific observations, not an inference that dotnet caused an unrelated slowdown.
3. Followed the shared query into Connections and Usage. A dotnet connection group was observed with partial endpoint coverage. Session Usage showed accumulated CPU time and disk I/O, distinct from instantaneous rates. No production process was ended, suspended or restarted. The only service mutations were the repository's disposable launchd fixture, which removed itself in `finally`.
4. Pressed F7, selected a CPU peak and inspected **19:53:30−06:00**. Comparison displayed system CPU **28.6% before / 29.7% during / 26.8% after**, each with ten readings. The dotnet contributor remained visible in the comparison. Tab produced a visible focus border on Comparison.
5. Saved **±30 seconds**, yielding `artifacts/native-comparison-profile/Incidents/MacMon-20261211-195438.mmincident`, **694,241 bytes**, 60 observations. History reported “Incident saved.”
6. Selected that incident in Saved incidents, then Open: native termination. Relaunched and used **Open incident… → native picker** on the exact same file. Read-only History restored **19:53:30**, 60 observations, zero gaps in the saved range and 91 retained process rows at the selected moment. Repeated direct opening in Light successfully. Opening from the saved list in Light reproduced the crash.
7. **Export incident…** successfully wrote a second readable incident file. The attempted filename edit through the desktop tool inserted text into the suggested name; the actual result was `MacMon-2026121native-comparison-export.mmincident1-195527.mmincident`. This automation input artifact is not reported as a product defect. No existing destination was overwritten.
8. Read the original incident with the CLI and exported all 60 observations:

   ```sh
   src/MacMon.Cli/bin/Release/net10.0/MacMon.Cli export \
     --source incident \
     --file artifacts/native-comparison-profile/Incidents/MacMon-20261211-195438.mmincident \
     --kind resources --output artifacts/native-comparison-resources.csv --format json \
     > artifacts/native-comparison-export.log 2>&1
   ```

   Exit 0; response `status: ok`, `freshness: historical`, `observations: 60`, `rows: 60`. CSV contains **61 lines including header**. The CLI did not replace saved observations with live data.
9. After relaunch, native **⌘E → Resource history → All retained history → Export → Save** produced `artifacts/native-comparison-profile/Incidents/MacMon-ResourceHistory-20261211-195827.csv`. The app reported **“Exported 9 retained samples”**; the file has ten lines including header. This separate export covers the final live session, not the earlier saved incident.

Original incident SHA-256: `fd649f4e7680a71968dc06c8c2fbaee63166c85a1ff3e6166cdaf3074e294008`. Saved-incident resource CSV SHA-256: `f060dc7bed4e1df634fa1b378da00654b8bdd866d6b98a3cdea06dd60b91001d`. Incident files/CSV contain local process and endpoint evidence and are deliberately left out of the report-only commit.

## Feature matrix by task and measurement meaning

Statuses: **Present** = implemented for the stated task; **Partial** = limited coverage or a broken route; **Unavailable** = absent in the stated product scope; **Intentionally platform specific** = a platform-native replacement or non-equivalent OS facility. “Present (D)” does not assert native execution in this session.

Sibling feature evidence is the pinned [WinMon App guide](https://github.com/galenblakeman/WinMon/blob/a7cc213e599c4f284569c093dfaf5919a0cb1345/docs/APP.md), [WinMon overview](https://github.com/galenblakeman/WinMon/blob/a7cc213e599c4f284569c093dfaf5919a0cb1345/README.md), [LnxMon App guide](https://github.com/galenblakeman/LnxMon/blob/702e18c2ca9fd7304995c03232abf1a4e00d9ccf/docs/APP.md) and [LnxMon overview](https://github.com/galenblakeman/LnxMon/blob/702e18c2ca9fd7304995c03232abf1a4e00d9ccf/README.md). Mac measurement definitions are in [APP.md](../APP.md) and [MACOS-CAPABILITIES.md](../MACOS-CAPABILITIES.md).

| User task | MacMon 6.0.3 | WinMon 6.0.3 | LnxMon 6.1.0 | Meaning / limitation |
| --- | --- | --- | --- | --- |
| See live CPU, memory, disk, interface and GPU | Present (N) | Present (D/F) | Present (D/gallery) | CPU is machine capacity; disk activity is I/O, not capacity used; availability depends on provider. |
| Retain resource charts and inspect a moment | Present (N) | Present (D) | Present (D) | Gaps and initial baselines remain missing. A longer selected range does not manufacture older data. |
| Overlay, Small multiples, Heatmap, Logical CPU and Focus | Present (N for Overlay/Network; C/D for remaining layouts) | Present (D) | Present (D) | Logical CPUs use fixed 0–100%; overlay network uses its separately labelled rate scale. |
| Keep a Compact monitor | Present (N) | Present (D/F) | Present (D) | Native menu/chrome placement and shortcuts differ; full and Compact sizes are independent on Mac. |
| Find / group / pin processes | Present (N) | Present (D/F) | Present (D) | Exact executable groups are not necessarily one visible application. Lifetime pins must resist PID reuse. |
| Compare process memory | Intentionally platform specific (N/C) | Intentionally platform specific (D) | Intentionally platform specific (D) | Mac/Linux resident sums can double-count shared pages; WinMon documents private bytes for grouped memory. Equal-looking numbers are not equivalent allocation measures. |
| Interpret App only | Intentionally platform specific (N/C) | Intentionally platform specific (D) | Partial (D; exact filter behavior not established here) | Mac matches executable paths inside app bundles; Windows uses observed application windows. |
| Rank process GPU and understand GPU Usage | Partial (N/C) | Present (D) | Partial (D) | Mac optional driver GPU-time deltas may exceed 100%; group is busiest member. Usage GPU % is share of **observed process GPU time**, not the device gauge; missing counters remain dashes. Linux also depends on hardware/driver support. |
| Inspect properties and control a process | Present for inspection (N); controls Partial (C/tests) | Present (D) | Present for inspection (D); mutation breadth unverified | Mac exposes footprint/open files/nice and eligible confirmed actions. Native UI destructive process actions were not exercised. |
| Change Windows affinity / priority classes or make a memory dump | Unavailable (C/D) | Present (D) | Unavailable for Windows-specific equivalents (D) | Mac nice is read only; no debugger entitlement or Windows scheduling semantics are inferred. Linux-native alternatives were not validated. |
| Follow services and workers | Intentionally platform specific (N for Jobs; C/D workers) | Intentionally platform specific (D) | Intentionally platform specific (D) | Mac loaded launchd jobs in current bootstrap context; Windows services/shared hosts; Linux system/user systemd inventory and pending jobs. Their row counts do not share a denominator. |
| Start / Restart / Stop a job | Present (N native disposable fixture; GUI controls observed) | Present (D) | Present (D) | A request is not proof of eventual healthy service state. Historical/unknown Mac lifetimes cannot be controlled. |
| Review startup configuration | Partial (N) | Partial (D) | Partial (D) | Mac legacy login items/launchd files, modern approval delegated to System Settings. Windows Run/folders excludes packaged/scheduled tasks. Linux XDG/systemd excludes cron/login scripts. Configured/enabled is not running. |
| Inspect owned endpoints | Partial (N) | Present with coverage limits (D) | Partial (D) | Permission/scan coverage can miss endpoints; socket count is not byte throughput. Mac showed approximately 289–290 unavailable processes. |
| Attribute per-app network rates / totals | Partial (N) | Partial (D) | Partial (D) | Mac ordinary-user observed traffic; Windows service/account scope; Linux consecutive owner-matched TCP counters exclude UDP/QUIC bytes. Interface totals and attributed app totals are not interchangeable. |
| Review Session / Day / 7-day Usage | Present (N Session; C/D calendar) | Present (D) | Present (D) | Observed CPU seconds and disk I/O, with unobserved time excluded; CPU share and GPU share have different denominators. No calendar UI round trip performed here. |
| Save / reopen / export an incident | **Partial (N)** | Present (D) | Present (D) | Mac direct picker and CLI exports pass; Saved incidents Open crashes. Native codecs/extensions differ; cross-product incident interoperability was not tested. |
| Catch sustained spikes and review longer trends | Present (C/D; not triggered here) | Present (D) | Present (D) | Native target identity, hold/cooldown, source boundaries and coverage matter more than a similarly named rule. |
| Correlate native events / crashes | Intentionally platform specific (C/D) | Intentionally platform specific (D) | Intentionally platform specific (D) | Diagnostic reports/unified log, Windows event logs, Linux journal/coredump/watchdog evidence have different coverage. No induced crash was used to validate correlation. |
| Hardware thermals / fans | Partial (N smokes, GUI off) | Partial (D) | Partial (D) | Readable physical channels only. GPU memory/temperature support cannot be inferred across unified-memory, Windows and Linux providers. |
| Themes / palettes / Preferences | Present (N Dark/Light; C/D other options) | Present (D/F) | Present (D) | Shared resource colors and gauge structure; native surfaces differ. Preferences chart is an illustrative preview. |
| CLI / MCP investigations | Present (N CLI export; tests/C/D other operations) | Present (D) | Present (D) | Current capability supersedes old deferral notes; protocols are not proof of identical collectors. |
| User-facing stress / speed tests | **Unavailable (C/D)** | Present (D) | **Unavailable, excluded scope (D)** | Functional product breadth gap; this is not inherently an unavoidable macOS/Linux limitation. No stress or public speed test was run. |

## Ranked findings

Severity: **S1 critical**, **S2 major task failure**, **S3 moderate usability/accessibility**, **S4 minor polish/documentation**. No S1 issue was observed. Only the following issues were demonstrated; unsupported measurements are not automatically defects.

### 1. S2 — Saved incidents Open terminates the native app

![Saved incident selected immediately before the failing Open action](assets/native-macos-2026-12-11/light-saved-incidents-before-open.jpg)

**Reproduce:** Run 6.0.3 in an isolated profile with accessibility inspection active. Open History, save an incident, select Saved incidents, select the saved row, wait for its preview, and choose Open. Repeat after relaunch in the other theme. The original test saved a ±30-second CPU incident at 19:53:30. The second failure used the same original file after a successful direct-picker reopen.

**Expected:** Read-only detailed History opens at the saved moment and the desktop continues monitoring.

**Actual:** Both Dark and Light attempts exited **134**. Both native stderr logs contain:

```text
NSInvalidArgumentException
*** -[__NSPlaceholderDictionary initWithObjects:forKeys:count:]:
attempt to insert nil object from objects[0]
libAvaloniaNative.dylib -[AvnAccessibilityElement raiseLiveRegionChanged]
libc++abi: terminating due to uncaught exception of type NSException
```

Evidence: `artifacts/native-comparison-gui.log` and `artifacts/native-comparison-gui-retry.log`. The screenshot is the last valid pre-action state, not a fabricated post-crash window. [Direct reopening succeeds](assets/native-macos-2026-12-11/light-history-reopened.jpg), and CSV decoding succeeds. Current History code changes tabs and clears live-region preview text on this route; that is a useful investigation lead, **not a proven managed root cause**. Accessibility tooling was active in both reproductions; execution without an accessibility client was not compared. A native regression should cover this route with an active accessibility client.

### 2. S3 — Connection row accessibility names expose raw record text

![Connection table with normal visible app labels](assets/native-macos-2026-12-11/light-connections.jpg)

**Reproduce:** Enable Process traffic, open Connections with observed rows, then inspect the native accessibility tree for an app row. In this session both Dark and Light trees exposed the issue.

**Expected:** A concise row name containing app identity and useful endpoint/traffic values, comparable to the readable process-row accessibility names.

**Actual:** The visual row is clean, but the native AX row name begins with a generated record representation:

```text
ConnectionRow { Key = path:..., Owner = ProcessUsage { ProcessId = ...,
CreationTicks = ..., LifetimeDomain = UnixMicroseconds,
Identity = ProcessLifetimeIdentity { ... }, ...
```

The accessibility output truncates a long implementation object rather than describing the table row. `ConnectionRow` is a record and the row template does not provide the concise explicit row name used by Processes. This is a confirmed AX naming defect; actual VoiceOver speech was **not** tested. It impairs assistive navigation without causing the visible table to display raw data.

### 3. S3 — History displays a temperature scale without recorded temperature data

![History with missing thermal readings but an active-looking temperature legend and axis](assets/native-macos-2026-12-11/dark-history-selected.jpg)

**Reproduce:** Keep Hardware sensors off, collect CPU history, open History with CPU selected, and reopen a saved recording from that period. Review either theme.

**Expected:** No active thermal legend/axis when the recording has no thermal observations, or an explicit “Temperature unavailable / not recorded” indication at that lane. CPU percentage and thermal units should remain easy to distinguish.

**Actual:** CPU History shows a purple **Temperature** legend and **0–100 °C** right axis even though the coverage line says `CPU — · GPU — · Disk — · Disk 2 —`, and no thermal trace is recorded. It does not invent a temperature sample, but the empty scale implies a configured measurement. `HistoryWindow.RefreshTimeline()` unconditionally sets `Timeline.SensorsEnabled = true`; [Light saved History](assets/native-macos-2026-12-11/light-history-reopened.jpg) shows the same result. Severity is presentation/interpretation, not corrupted evidence.

### 4. S4 — Current-looking parity and gallery references lag product versions

![Current native version visible in macOS chrome](assets/native-macos-2026-12-11/dark-dashboard.jpg)

**Reproduce:** Compare the native 6.0.3 version label, current README capabilities and sibling source metadata with `docs/PARITY-STATUS.md` and the sibling galleries linked above.

**Expected:** A reader can identify the version and evidence type behind a parity claim without treating dated capabilities as current acceptance.

**Actual:** Mac parity notes still describe WinMon 5.8.3 and deferred CLI/MCP; both inspected sibling dashboard images show 6.0.0 despite current source versions 6.0.3/6.1.0. The WinMon gallery discloses its version, and MacMon's own gallery correctly labels illustrative headless 6.0.3 renders. The issue is stale acceptance context, not evidence that those old screenshots are forged. This report records the drift explicitly; it does not rewrite historical documents.

## Visual and interaction comparison

The inspected [WinMon dashboard fixture](https://github.com/galenblakeman/WinMon/blob/a7cc213e599c4f284569c093dfaf5919a0cb1345/docs/example/example_individual.png), LnxMon gallery dashboard, and native MacMon captures share resource order/colors, arc gauges, peak readouts, chart header/footer, activity tabs, ranked rows and a selection action area. MacMon uses native macOS window controls and application menus; WinMon's fixture places menus and caption buttons in its Windows shell; the LnxMon gallery uses its Linux-session chrome and File/View/Tools/Help. These are intentional platform differences, not pixel mismatches.

The WinMon fixture shows six gauges including a second disk; this Mac used five because its second disk was None. The inspected Linux dashboard also has five. Resource count changes should not be mistaken for missing disk support. Shared layouts do not make resident memory, private bytes, PSI, compression, commit, device GPU, process GPU and observed GPU share interchangeable.

| Check | Native result and evidence | Scope limit |
| --- | --- | --- |
| Clipping / alignment | Full and 800-point dashboards retain five gauges, tabs, search, sort controls, metric columns and action footer in both themes. Header/value columns align; visible rows scroll within the list. [Narrow Dark](assets/native-macos-2026-12-11/dark-narrow.jpg), [Narrow Light](assets/native-macos-2026-12-11/light-narrow.jpg). | Long executable paths are trimmed; no all-language/minimum-height sweep was performed. A partly visible last row at a scroll boundary is not itself a clipping defect. |
| Resize / view restoration | Native border drag reached 800 width; Compact became 1000 × 166; Escape restored full mode. | Physical display changes and Retina scaling were not tested. |
| Dark / Light contrast | Resource traces, labels, accent pins and selected tabs remain distinguishable in inspected views; disabled actions differ from enabled ones. | No instrumented contrast-ratio or color-vision audit; no claim about every palette. |
| Chart scales | Percent lanes show 0–100%; Overlay labels a separate network rate scale. Focus Network uses one decimal **MB/s** axis for solid receive and dashed send, with observed send peaks fitting the 0–5 MB/s range. | The download gauge's peak-based scale is independent of Focus Network's bidirectional plot. Thermal-axis issue is finding 3. |
| Unavailable states | Live startup baselines show gaps and “Establishing process baselines…”; optional process GPU uses dashes, while measured zero is `0.0%`. Connections reports partial coverage; Startup reports unreadable/limited sources. | Missing values were not relabelled zero or taken as proof of no activity. |
| Keyboard / focus | ⌘P opens Preferences, ⌘⇧M toggles Compact, Escape returns Full, F7 opens History, F8 holds/resumes and says collection continues. Focused chart Left selected a retained baseline gap; Tab in History showed a visible Comparison focus border. Dropdown arrow/Enter theme and chart changes worked. | No complete keyboard-only traversal, VoiceOver session, or global shortcut registration acceptance. AX naming issue is finding 2. |
| Preferences | Both themes retain left navigation, chart preview and persistent Save/Cancel at 780 × 796 outer bounds. | Preview is illustrative; native update installation, login registration and palette import/export were not exercised. |

## Unverified items and acceptance limits

- WinMon and LnxMon were not built or run on this Mac. Their native controls, dark/light behavior, focus, resizing and measurements remain documentation/gallery comparisons. Remote galleries have the version drift described above.
- This session covers one M2 Pro, one 1920 × 1080 display at 100%, English, and the selected local disk/interface. Physical Intel, macOS 15, Retina/multiple displays, sleep/wake, reboot, device removal and missing fixed-device UI states remain unverified.
- No induced production process/service action, workload stress test, public speed test, or real service failure was performed. Only the disposable launchd fixture mutated a job. Native UI confirmation and process Suspend/Resume/End were not walked through.
- Calendar Usage selection, automatic triggers/cooldown, full long-retention rollover, worker expansion, trend navigation, event correlation and palette persistence rely on code/tests/docs here; the screenshots do not establish them.
- Direct incident reopen is verified in both themes. Saved-list reopen is **failed**, not waived by the passing tests or successful CLI decoder. The crash's accessibility-client dependency and exact managed cause remain open.
- Developer ID/notarization, signed updates, installer behavior, menu-bar command selection and global shortcut permissions were outside this ad-hoc package comparison.

## Deliverable validation

The final report is nonempty. Every local screenshot link was resolved against this directory, every screenshot is nonempty JPEG data, and all 31 screenshots appear in the capture register. `git status --short -- docs/comparison` was reviewed before committing; the commit is restricted to this report and `assets/native-macos-2026-12-11/`. Source and unrelated files were not staged. The source revision tested remains the pre-report commit recorded above.

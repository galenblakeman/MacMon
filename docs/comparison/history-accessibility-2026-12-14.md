# History accessibility follow-up — December 14, 2026

History Comparison and At this moment rows now expose readable localized names. Native AX inspection confirmed generated `HistoryComparisonRow` and `HistoryMomentRow` descriptions before the fix, including executable paths. Both types now follow the Connections presentation pattern: `AccessibilityName`, a matching `ToString()` fallback for the selectable item, and an explicit template name. Paths remain in the existing tooltips and explicit details. Selection, collection, comparison calculations and recording serialization are unchanged.

This closes the remaining History naming finding in the [December 12 report](native-macos-followup-2026-12-12.md), which remains historical evidence. Performance tests and background collection retain their separate acceptance records.

## Source and build identity

Started with clean `main` and `origin/main` at `d4a15ea3d595c67444a3b4797a65807b152ac8dc`. No applicable AGENTS.md existed in the checkout or ancestor directories (the copies inside ignored sensor-source artifacts do not govern these files). Inspected current source and versions before consulting documentation; no external documentation was needed.

Locally verified product 6.0.4/build 98, net10.0, SDK 10.0.401 with latestPatch roll-forward, runtime 10.0.14, Avalonia Desktop/Themes/Headless 12.1.4, MonCore 6.0.3-macos.4 and host packages 0.1.0-preview.4-macos.8. Dependencies were unchanged. Native platform: macOS 26.6.2 (25G83), osx-arm64, Apple M2 Pro.

Acceptance bundle: `artifacts/history-accessibility-package/osx-arm64/MacMon.app`. Fresh package build and package native smokes exited 0; ad-hoc signature verified with `codesign --verify --deep --strict`. Executable SHA-256:

```text
44aca0e5aaa2afa0f42a5b8eb191112325dd03362db9afe0c7a6d1ead243c5cf
```

`ps` verified PID 98524 running that exact executable with `--diagnostic-profile /Users/blakeman/MacMon/artifacts/history-accessibility-profile --diagnostic-seconds 3600`; Light used PID 98582 and the same bundle/profile. Both sessions closed normally. The profile was marked `.macmon-diagnostic`; theme changes were confined to its settings, with probes and automatic captures disabled. The earlier baseline inspection used the preexisting follow-up bundle, then quit it.

Built source blobs (Git SHA-1, independent of the documentation commit):

| File | Blob |
| --- | --- |
| HistoryWindow.axaml | `963618747b3134afcf3f56d74a6f8f1c17de6c80` |
| HistoryWindow.axaml.cs | `66ee7e901f684e4b534c4d6a9d956b53c219828e` |
| HistoryAccessibilityTests.cs | `be1136917a9e06c1793c76ffbfb147b71c6122f7` |

## Native acceptance

Both Dark and Light: inspected retained Comparison and At this moment tables, selected rows, moved selection with Down and moved keyboard focus onward with Tab. Comparison retained the selected second row; Tab focused Expand events. Moment selection likewise moved to the second row. Executable paths remained available in the AX descendants representing explicit tooltip details, but were absent from the concise selectable row names.

Saved the Dark selected moment at December 14 17:07:36 −06:00 with ±30 seconds (19 observations, one gap). In both themes, Saved incidents → select → populated preview → Open and Open incident… → native picker reopened the same selected moment. Both tables retained readable names and measurements. Saved comparison example:

```text
iconservicesagent · PID 78966 · Before: 0.0% (2 readings) · During: 4.0% (6 readings) · After: Unavailable · Change: +4.0%
```

Saved moment example:

```text
dotnet · PID 98395 · CPU: 11.3% · Memory: 1.1 GiB · I/O: 0.0 B/s · GPU: Unavailable · Network: 0.0 B/s
```

Names retain observation counts, units, zero versus unavailable, and the sign of change. No record internals or private paths occur in these concise names. English was inspected natively; automated coverage exercises all supported languages using existing catalog labels and PID formatting. No catalog keys were added.

[Light saved comparison screenshot](assets/history-accessibility-2026-12-14/light-saved-comparison.jpg): unaltered native 1000 × 788 JPEG, visually inspected. Purple titlebar/pointer marks belong to the computer-use tooling. This screenshot supports presentation and recording state; AX inspection supplies naming evidence.

VoiceOver speech is **not verified**. Command-F5 produced no AX change and no VoiceOver process; attempting to launch the system VoiceOver app through computer-use tooling timed out with an expired continuation. The tool session was reset and the native History state recovered. No speech/audio result is claimed, and system volume/mute was not changed. Keyboard and AX checks are targeted acceptance, not exhaustive assistive-technology certification.

## Commands and results

```sh
dotnet test tests/MonCore.MacOS.Tests/MonCore.MacOS.Tests.csproj \
  -c Release --no-restore -m:1 -p:UseSharedCompilation=false \
  --filter 'FullyQualifiedName~HistoryAccessibilityTests|FullyQualifiedName~IncidentWorkspaceTests|FullyQualifiedName~HistoryEventNavigationTests'
bash tools/verify.sh --smoke
MACMON_PACKAGE_ROOT=artifacts/history-accessibility-package bash tools/package-app.sh
codesign --verify --deep --strict artifacts/history-accessibility-package/osx-arm64/MacMon.app
shasum -a 256 artifacts/history-accessibility-package/osx-arm64/MacMon.app/Contents/MacOS/MacMon
git diff --check
```

Focused final result: 14 passed, zero failed/skipped, exit 0. Regression coverage checks readable names, localized labels, unavailable values, units, counts, approximate coverage markers and exclusion of internals/private paths, plus existing frozen-history and keyboard/event navigation tests. Package and signature checks exited 0.

Earlier attempts are not passes: the first focused build hit the sandbox Swift compiler-cache restriction; an intermediate template edit applied the binding too broadly and was corrected before the passing run. The first full gate failed one unrelated native background sampler assertion (`second.TotalCpuPercent` null), with 1,142 passed / 2 skipped / 1 failed, exit 1. That run overlapped packaging; no cause is asserted and no background code/test was changed. A full sequential rerun is recorded below. Logs and private recordings remain under ignored `artifacts/history-accessibility-*`.

Final sequential `bash tools/verify.sh --smoke`: **exit 0** (`artifacts/history-accessibility-verify-final.log`). Locked restore and Release build passed (zero .NET warnings/errors); four pinned archives and 16 build outputs matched locks/provenance. Localization passed with 208 CLI keys, 1,091 GUI source keys / 1,552 catalog keys, zero errors. Mac tests: **1,143 passed / 2 skipped / 0 failed** (2 m 56 s). Host tests: **313 passed / 0 failed** (1 m 18 s). Python tool tests: **37 passed** (12.833 s). Startup/C checks and all requested native resource, probe, connection, traffic, launchd, application, process-detail, disk-sensor, sensor and hardware smokes completed. The separate Swift startup check retains its existing `sessionLoginItems` deprecation warning. Final documentation links and `git diff --check` passed. No dependency, performance-test or background-collection implementation was changed.

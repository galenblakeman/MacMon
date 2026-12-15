# Canonical shared baseline: native Mac acceptance, December 15, 2026

MacMon's consumer migration is `03f15ecec69a4c3d74f4572357c1bb959eb55c40`
on `codex/shared-moncore-baseline`. Product version remains 6.0.6. No product
release, remote publication or merge to main is part of this acceptance.

## Provenance and environment

The [Windows handoff](https://github.com/galenblakeman/WinMon/blob/2d4cfec4627552aa48e0359c510549cf720805a0/handoff/shared-moncore/6.1.1-shared.2/README.md)
pins source `37d859f77c6311060f4e56adca882ec7a80b1cb9` and artifact commit
`d529177fa9b3d9d2ba5fac3f71a890545bfadaba`. Both commits were fetched from
WinMon; source ancestry, the archived manifest, all four SHA-256 and Base64
SHA-512 hashes, and the nuspec repository commits were checked before staging.
The consumer manifest's package records match the archived manifest exactly.
All four packages resolve to **6.1.1-shared.2**. Full hashes and dependency
ranges are in [shared-packages.json](../dependencies/shared-packages.json).

These are the exact canonical Windows-built archives. No packages were rebuilt,
normalized or overwritten. Earlier macOS identities remain in the local feed.
Bootstrap now fetches or stages original archives only; source bootstrap is no
longer supported. Cross-platform byte reproduction has not been established.
Any differing rebuild must use a distinct identity and a coordinated revision
of the manifest, references and locks. NuGet mapping continues to restrict
`MonCore` and `MonCore.*` to the verified local feed.

Native host: Apple Silicon (`arm64`), macOS 26.6.2 / 25G83, Xcode 26.6 /
17F113. Actual SDK: 10.0.401, MSBuild 18.9.11; host runtime: 10.0.14.
Native tools: Python 3.9.6, Apple Git 2.50.1; NuGet
`7.9.0-rc.42413+e34a38d2ae1fc26406a317517196e55c68ff83ab.e34a38d2ae1fc26406a317517196e55c68ff83ab`.
Installed shared runtimes include .NET 10.0.12 and 10.0.14 and ASP.NET 10.0.12.
The canonical Windows build used SDK 10.0.405; consuming its archives does not
require reproducing its build environment. Locks retain Avalonia 12.1.4,
SkiaSharp 4.150.1 and Microsoft.Extensions.Hosting 10.0.15.

The checkout initially had no tracked or untracked edits. No applicable
`AGENTS.md` was present in MacMon or its parent directories. Origin was fetched;
main was already current at `45a4352`. Acceptance work uses the synchronization
branch; local main remains at its original commit. The sibling WinMon checkout
was fetched for evidence without changing its branch or working files.

## Adapter and upstream review

The shared host runtime sources match the preceding host source pin
`6fec2a16deefb0e7e72975e7cfac23d3e7035158`. Compared with MacMon's core pin
`131ffc211f2faa59b5c5e8a7e413bf3d4944efae`, runtime changes are confined to
`ServiceCatalog.MonotonicTimestamp` and `ServiceTree`'s monotonic bracketing of
service-host lifetimes during wall-clock rollback. Mac launchd ownership is
implemented in its native adapter rather than this Windows service tree.

MacMon.Runtime continues to use `HeadlessRuntime`, `HeadlessQueries`,
`HeadlessPerformanceObserver`, shared capture and archives. CLI uses the shared
terminal primitives; MCP uses `McpObservationEnvelope` and `McpResponseBudget`.
`ProcessIdentityPolicy.ExactPaths`, Unix-microsecond lifetime tokens, native
traffic coverage and missing sensor values retain their existing adapters.
Mac history format 8 and its older readers remain platform-owned, as do Darwin
ownership checks, launchd context/control and resource-only background history.
No runtime/API adaptation or competing shared implementation was needed.

Candidates for a later coordinated package revision, rather than edits to the
canonical bytes in this migration:

- `MacIncidentComparison.CompareSide` and archive trend projection contain
  portable aggregation over shared observations. A shared API should explicitly
  define gap exclusion, unavailable values, targeted identity, mixed-device
  windows, minute coverage and weighting before moving these algorithms.
  Existing `ArchiveTests`, `RecordingTests` and background tests supply consumer
  regression cases; equivalent portable tests belong in WinMon.
- `McpResponseTrimmer` has repeated halving and cursor updates for typed pages.
  A shared page-trimming helper could preserve data/count/cursor together, with
  portable tests derived from `McpRiskTests` and `McpResponseBudgetTests` for
  empty/singleton pages, nested contributors, last-page cursors and byte budgets.
  Mac response models and disclosure policies should remain in the adapter.
- `MacProcessGroups` adds complete/unknown resident sums, member filtering and
  host-local opaque group IDs around `HeadlessQueries`. Reuse would require an
  API separating portable aggregation from platform identity/privacy policy,
  with `CliGroupingExportTests` cases for case-sensitive paths, unreadable paths,
  PID reuse, missing members and non-actionable group rows.

Mac background joins are not proposed for direct extraction: their clock,
boot, codec, file ownership and desktop-overlap rules need platform review.

## Verification

All checks below passed on this Apple Silicon host. Logs use the prefix
`artifacts/canonical-migration-` and remain local evidence rather than published
release assets.

| Check | Result / evidence |
| --- | --- |
| `bash tools/bootstrap-shared.sh` and offline staging from verified Git blobs | Both passed; `bootstrap.log` |
| `dotnet restore MacMon.slnx --locked-mode` | Passed before build and after packaging; no lock changes; `final-restore.log` |
| `bash tools/verify.sh --smoke` | Exit 0; Release build, native syntax/ABI checks for arm64 and x86_64, startup inventory and localization passed; `verify.log` |
| Full Mac collector/UI tests | 1,146 passed, zero failed, two reported skips; 2m59s |
| Full CLI/MCP host tests | 313 passed, zero failed/skipped; 1m18s |
| Focused history/background and native launchd control | 26 passed, zero failed/skipped; `focused.log` |
| Python tooling tests | 41 passed, including eight bootstrap tests; five package-tool tests also passed separately |
| Optional core benchmark | Ran successfully with the exact canonical pin; `core-benchmark.json`; no before/after performance claim |
| `bash tools/publish-hosts.sh osx-arm64` | Both self-contained development hosts published with locked restore and local signing; `publish-hosts.log` |
| `MACMON_PACKAGE_ROOT=artifacts/canonical-migration-package bash tools/package-app.sh osx-arm64` | Locked desktop/collector publish, signature verification, collector final flush, runtime and all bundle smokes passed; `package.log` |
| `tools/smoke-hosts.py --cli CLI --mcp MCP` | Passed live native queries, 26-tool MCP discovery, lifetime mismatch, disclosure/budget rules, populated background queries (`ok` in both hosts), native capture/watch, EOF shutdown and enabled sensor/traffic queries |
| `tools/smoke-recording.py --cli CLI` | Passed real native duration/threshold capture, saved readers, diagnosis/export, private files, cancellation and destination preservation |
| `tools/smoke-watch.py --cli CLI` | Passed real PTY navigation, grouping/pins, resizing, pause, restart/checkpoint recording, saved preferences and Ctrl+C |
| `tools/smoke-cli-parity.py --cli CLI` | Passed capture retention, comparison, six saved export kinds and native signature acceptance/rejection |
| Packaged-host smoke log | All four preceding scripts passed from disposable directories outside the checkout; `host-smokes.log` records the actual executable paths |
| Package bytes | Feed and NuGet-cache nupkgs match both hashes; nuspec source commits and dependency ranges match; all four earlier macOS identities are unchanged; `final-hashes.log` |
| Build/publish provenance | Four archives / 16 copied build DLLs match. Desktop/collector/MCP single-file executables contain seven exact canonical DLL payloads. CLI's three pre-ReadyToRun DLL inputs match; its normal ReadyToRun publish compiles those assemblies. No nupkg is changed; `packaged-bytes.log` |

The focused command was:

```sh
MACMON_LAUNCHD_CONTROL_SMOKE=1 dotnet test \
  tests/MonCore.MacOS.Tests/MonCore.MacOS.Tests.csproj \
  -c Release --no-build --no-restore -m:1 -p:UseSharedCompilation=false \
  --filter 'FullyQualifiedName~LaunchdControlNativeTests|FullyQualifiedName~BackgroundCollectionTests|FullyQualifiedName~MacHistoryTests'
```

The opt-in native test created one disposable job in the caller's GUI context,
verified start/restart/stop with process lifetime changes, and removed the job.
The full run's existing Swift `sessionLoginItems` deprecation warnings remain;
there were no build errors. The tooling suite's signature-mismatch diagnostic
is expected rejection-test output. Explicit rendering/performance galleries
were not selected by the ordinary full test command.

Native collector smokes verified controlled IPv4 and IPv6 traffic attribution,
loopback probes, connection lifetime identity, launchd inventory, application
identity mismatch rejection, process inspection, disk selection/invalidation,
CPU/GPU temperatures and fans. Traffic retained its `Provisional, Incomplete`
coverage; unreadable system processes were not presented as a full census.

### Desktop and saved-history acceptance

The locally signed bundle was launched with a marked diagnostic profile at
`artifacts/canonical-migration-ui`, separate from ordinary app preferences.
Live gauges showed CPU/GPU, disk temperature and memory; Jobs showed the current
UID/Aqua bootstrap context and verified host readings. Connections showed native
traffic and the partial-coverage notice. Individual and grouped process views
updated after restart. No native UI layout or runtime code needed a fix.

A fresh CLI native recording reopened through the desktop's actual file picker
as **Saved incident · read only**, with four observations and retained process
rows. Longer trends displayed **Background history**, **This account · resources
for this Mac**, populated minute observations, and the gap/source-change legend.
The app quit cleanly and reopened the same diagnostic profile, reporting
**Restored 87 history samples; session Usage starts fresh**. Restart diagnostics
began with 88 retained samples and ended with 98; 21 new samples had zero gaps.

The packaged CLI and MCP subsequently paged through all 98 observations in the
actual desktop `history.mmh.gz`. Both preserved Unix-microsecond identity tokens
and resource-only rows without inventing processes. MCP pages respected the
256 KiB response budget and cursor progression, and the read-only check left
every profile file byte-for-byte unchanged. Evidence: `ui-fixture.log`,
`ui.log`, `ui-reopen.log`, the profile's `diagnostic-first-run.json` and
`diagnostic-samples.json`, `saved-history-readers.log`, `saved-history-cli.log`, and
`saved-history-mcp.log`. The first ad hoc MCP harness hit Python's default
64 KiB stream-line limit; rerunning with a 1 MiB transport buffer passed the
product's own response-budget checks. That harness failure required no product
change. Both diagnostic desktop processes were closed after testing.

### Remaining acceptance

This establishes native **Apple Silicon / macOS 26.6.2** acceptance for local
development packages. Physical Intel Mac execution and the minimum supported
macOS 15 environment are unavailable here. Dual-architecture C syntax/ABI checks
do not substitute for those runs. Developer ID/notarized distribution and a
product release were outside this task; no release was published. The upstream
candidates above require another coordinated package revision, not replacement
of the canonical archives used here.

Acceptance follow-up changes keep the artifact and handoff commits explicit in
the manifest, document the removal of source bootstrap, and restore the earlier
dated handoff paragraph alongside the current guidance. The optional core
microbenchmark now defaults to an exact canonical pin instead of the obsolete
5.8.3 macOS package. Desktop/collector publishing now requires locked restore,
matching the existing CLI/MCP publishing policy. Bootstrap regressions cover
SHA-512 rejection, a conflicting final identity without partial staging, and
repeat staging without replacing matching files. Packaged-host smoke now checks
CLI/MCP background provenance and rejection of source/file conflicts.

# Current handoff (December 6, 2026)

MacMon now pins MonCore 6.0.2-macos.1 from current WinMon. The portable patch below is retained only as the prior 5.8.3 build record until the new package passes native macOS verification. Windows locked restore and Release build passed; full macOS tests and native helper/Swift checks remain pending.

## Legacy patched package

# MonCore development package

MacMon consumes **MonCore 5.8.3-macos.12**, built from WinMon commit
`ba9e9a3e6558bada2e53f581d100d552a52113b3` (WinMon 5.8.3), plus
`portable-network-identity.patch`. The package now uses the upstream `MonCore.Monitoring` namespace.
Shared source and its portable tests remain in
WinMon; MacMon compiles against the resulting NuGet package only.

The earlier portable-process-identity changes are present in this upstream base.
The new patch adds explicit lifetime domains and identities to endpoint and
process-network records, preserving Windows defaults and positional constructors.
Sampling ownership association, duplicate snapshots, traffic totals and retained
rates use those identities, keeping Windows FILETIME and Unix-microsecond tokens
separate even when PID and numeric start tokens coincide. Three portable regression
tests cover traffic accounting, endpoint-owner association and disabling unused
connection history. Stage 5 adds a thin connection-history option: MacMon now
retains endpoint history with `retainConnectionProcessSamples: false`, so its
separate 100,000-reference budget cannot indirectly keep full process frames alive.
Owner metadata preserves portable start times. Completion timestamps use the
unrebased host Stopwatch clock for live-navigation freshness even when resource
history clocks are rebased after restart.

Portable connection frames carry explicit lifetime domains, incomplete coverage,
unavailable-process/socket counts and scan-limit state. Connection CSV appends
those fields for portable captures and joins owners by full lifetime identity;
existing Windows columns stay unchanged. Two additional portable regressions cover
thin retention and mixed-domain/partial/empty CSV records. The current portable suite
passes 1,610 tests on this Mac. The additional source-owned traffic regression
verifies that a sampling adapter's pre-baselined `ObservedNetwork` frame reaches
live and retained observations without a second counter baseline, clock rebase or
replacement of executable attribution. `ProcessNetworkReading` optionally records
an attribution path and image UUID; `ProcessNetworkFrame` carries a source session
ID and coverage reasons. Existing service-snapshot behavior and Windows defaults
remain unchanged. MacMon uses these fields to keep exec observations separate
while preserving their common native process lifetime.

The upstream project still declares the older `3.4.1-macos.1` version, so bootstrap
explicitly overrides Version when packing. Never reuse the old package identity
for these different bytes. Future shared changes also need a new package version.

Run `bash tools/bootstrap-moncore.sh [WINMON_CHECKOUT]`. The default source is
`../WinMon`; if its object database lacks the pinned commit, bootstrap fetches that
commit without changing branches or working files. Build and patch application
happen in an ignored temporary clone. It tests the shared library, packs the new
version, and normalizes unsigned ZIP metadata and compiler paths. SDK 10.0.401 is
selected from MacMon's root. Package mapping restricts MonCore to the local feed.

After bootstrap, use `dotnet restore MacMon.slnx --force-evaluate` only when
intentionally updating dependencies; ordinary verification uses locked restore.
Both direct package references and the three consuming lock files must agree.
When a published portable package includes the network identity changes, replace
this patch bootstrap with that version and regenerate the dependency locks.

## Current-core portability adjustments (December 4, 2026)

The patch is rebased onto 5.8.3 rather than replacing upstream sampling recovery,
bounded queue/drains, performance instrumentation or endpoint-flow support.
Source-owned native network frames bypass the Windows service counter session.
Windows service owner-cache behavior remains unchanged. Portable CSV joins by
full lifetime identity and keeps the legacy Windows-only schema unchanged.
A characterization that formerly accepted cross-domain metadata borrowing now
asserts that it is rejected; duplicate exact owners still fail atomically.

Daily Usage archives explicitly record their identity policy, preserve exact
case-sensitive executable keys, and require a matching policy at restore.
Existing schema-1 Windows archives default to the Windows policy. Capture targets
accept an adapter identity policy; Windows path matching works on Unix test hosts
and exact-path matching does not strip extensions or fold case. Targeted network
rules and incident comparisons join traffic by full lifetime domain.

Verification: 1,610 portable tests passed, including the new case-sensitive
archive round trip, empty-archive policy persistence and cross-domain targeted
traffic regressions. Windows runtime acceptance has not been repeated for this
revision; a portable test pass is not Windows UI/Store acceptance.

Version 5.8.3-macos.3 additionally preserves native exec segments in saved
incidents and before/during/after comparisons. Duplicate traffic validation uses
lifetime domain, attribution path and executable UUID; inactive old executable
segments cannot supply the current executable's rates. A saved/reopened native
exec fixture covers these contracts. Windows-only process comparison keys retain
their previous lifetime grouping.

Version 5.8.3-macos.4 adds an optional scoped-reading delegate to CaptureRules.
MacMon supplies native exact-path/resident-memory/traffic/launchd evaluation;
Windows callers retain the existing behavior. Shared consecutive-sample, gap,
hysteresis and cooldown logic remains authoritative. The additional portable
regression verifies native delegated readings restart their held run after a gap.

Version 5.8.3-macos.6 adds boot-epoch lifetime-cache isolation to the exact-path
Usage archive while retaining accumulated totals, and a bounded correlated gzip
archive for portable investigation observations. Resource keys rebase through an
explicit one-to-one mapping; native process-network timestamps retain their own
clock. Ambiguous wall-clock matches cannot supply identities. A stale correlation
returns no observations. Malformed saves preserve the destination; load enforces
compressed/decoded/reference budgets. Windows host-wide traffic is omitted from
this archive, and existing Windows defaults remain unchanged. Five additional
portable tests cover these contracts (1,610 total).

Version 5.8.3-macos.8 writes investigation archive format 2. Usage and process
owner metadata is stored in validated index tables instead of repeated per frame.
It reads format 1, retains the 64 MiB compressed/256 MiB decoded/2,000,000-reference
bounds, rejects invalid indices and preserves exact-path/lifetime/clock semantics.
A dense 1,800-frame/500,000-Usage-observation regression reproduces the old decoded
limit and passes with the compact codec. The full portable suite passes 1,613 tests.

## Sensor acquisition identity (December 5, 2026)

Version 5.8.3-macos.10 preserves the existing portable patches and adds optional
GPU sensor generation, sensor ID and source metadata. Legacy Windows driver
readings retain their adapter-only identity. When supplied, the acquisition identity
participates in thermal continuity and trend buckets, preventing a restarted Mac
helper from being joined to the previous sensor generation. Thermal history and
incident JSON retain and validate the optional metadata. The additional portable
regression passes with the existing suite: 1,614 tests.

## Physical disk temperature identity (December 5, 2026)

Version 5.8.3-macos.12 adds optional primary/secondary DiskTemperatureReading records
with acquisition generation, physical device ID, sensor ID, source and Celsius.
Existing scalar temperature fields remain available to older readers. Thermal
history/incident JSON preserve and validate metadata against the scalar; thermal
chart/trend identities include the physical sensor generation. Older scalar-only
observations retain disk-name identity. Trend labels remain friendly device names.
The legacy restart-fixture property enumeration excludes these optional records,
consistent with existing sensor fields; a separate disk metadata/continuity/trend
regression covers the new contract. The complete portable suite passes 1,615 tests.

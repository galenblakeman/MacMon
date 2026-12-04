# MonCore development package

MacMon consumes **MonCore 4.0.6-macos.8**, built from WinMon commit
`53474689c5bc5edfaa4e6dba858cfc0864dad3e8` (WinMon 4.0.6), plus
`portable-network-identity.patch`. Shared source and its portable tests remain in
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
thin retention and mixed-domain/partial/empty CSV records. The portable suite
passes 200 tests on this Mac. The additional source-owned traffic regression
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

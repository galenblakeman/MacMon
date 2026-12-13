# Background collection for MacMon

Design and implementation note, December 12, 2026. Implemented in the `codex/background-collection` worktree; signed installed-service acceptance remains a release gate.

Reviewed WinMon `main` at `131ffc21` after a clean fast-forward pull from `8d28221d`, and MacMon at `829ce6d` with the existing local changes present.

## Recommendation and scope

Ship an opt-in, per-user resource collector managed by `SMAppService.agent(plistName:)`. It runs after MacMon quits and starts at subsequent logins. It records while the user is logged in, including while the screen is locked; it does not collect during sleep, after logout, or before login. Name the history source **Background history**, with scope **This account · resources for this Mac**.

This is a deliberate product scope choice. Full WinMon parity across logout and before sign-in requires a system LaunchDaemon. If that behavior is required for the first release, use the daemon variant below rather than claiming an agent provides it. MacMon currently uses account permissions, per-user archives, and independently sampling desktop/CLI/MCP hosts; an agent fits those boundaries.

Apple documents that registered agents bootstrap at login and registration is per user; approved daemons bootstrap at boot and require administrator approval. See [SMAppService registration](https://developer.apple.com/documentation/servicemanagement/smappservice/register()) and [helper bundle layout](https://developer.apple.com/documentation/servicemanagement/updating-helper-executables-from-earlier-versions-of-macos).

## What WinMon implements

| Responsibility | Reviewed implementation | MacMon consequence |
| --- | --- | --- |
| Sampling | `WindowsResourceTrendSampler`, two-second cadence, no process/service/connection enumeration | Add a resource-only Darwin sampling path |
| Longer trends | Seven elapsed days of weighted minute aggregates in `ResourceTrendArchive` | Reuse portable aggregation and gap/device rules |
| Recent charts | One hour of resource-only readings, checkpointed every eight seconds | Preserve explicit lack of process attribution |
| Persistence | Independent recent and minute writers; minute checkpoints about every minute | Keep writes off the sampling loop and bound concurrency |
| Ownership | Exclusive writer lease held through final flush | One background writer per account, distinct from GUI files |
| Status | Service state plus last successful sample and checkpoint failure | Combine service authorization with actual collector health |
| Reopening | Prefer desktop observations on overlap; one delayed read fills the startup handoff | Merge once at startup, then perform one bounded catch-up |
| Control | Signed elevated setup, protected machine storage | Replace Windows setup with native Service Management |

The separation of sampling, recording, persistence and UI is worth retaining. `CollectionRecorder` accepts injected time and writers, and a slow minute write no longer suppresses health updates. Recent history and minute history fail independently. Clear and shutdown respect writer ownership. Resource-only provenance prevents an empty process list from implying that no processes existed.

The latest [sustained measurement](https://github.com/galenblakeman/WinMon/blob/131ffc21/docs/comparison/performance/collection-service-2026-12-12/sustained/README.md) is stronger evidence than older design sections that still say service-account measurement is pending: two candidate runs under the actual service identity took 4.69–4.86 CPU seconds per roughly 900-second window and ended around 98–100 MB working set. Both runs reported CPU/memory/network readings, but **no disk or GPU readings**. Therefore this is evidence for the architecture and measured scope, not universal counter coverage. The harness excluded SCM activation and authorization startup; full unfiltered solution verification was not run. These Windows results are not MacMon performance estimates.

Review limitations: source and checked-in test/measurement evidence were inspected on macOS. Windows tests and live installed-service lifecycle were not rerun. This is an architectural review, not a complete setup security audit.

## Components and boundaries

```mermaid
flowchart LR
    SM[SMAppService / launchd] --> C[MacMon.Collector]
    C --> S[MacResourceTrendSampler]
    S --> R[Resource-only recorder]
    R --> H[Recent history: one hour]
    R --> T[Minute trends: seven days]
    R --> Health[Health snapshot]
    H --> UI[Desktop startup merge]
    T --> Readers[Desktop / CLI / MCP archive readers]
    Health --> Settings[Preferences status]
```

Suggested implementation units:

| Location | Change |
| --- | --- |
| New `src/MacMon.Collector` | Small self-contained .NET executable; lifecycle, writer lease, recorder and bounded stop |
| `src/MonCore.MacOS` | `MacResourceTrendSampler` and shared resource projection/interval validation |
| `src/MacMon.Runtime` | Background paths, bounded readers, status models and Mac recent-history codec |
| `src/MacMon.Native/DesktopIntegration.swift` | Separate agent register/unregister/status exports; reuse the existing Service Management bridge pattern |
| `src/MacMon/MacDesktopIntegration.cs` | Testable background-service abstraction distinct from `ILoginItemService` |
| Desktop Preferences and History | Controls, source selection, provenance presentation and startup merge |
| Packaging/signing tools | Bundle agent plist, collector executable and native dependencies before signing |

The collector must not depend on Avalonia, instantiate `MacMonitor`, or reuse the GUI's `LongTermHistory` owner. `MacMonitor` creates the complete `MacFrameSource` behind an idle/lease-driven runtime; a persistent resource recorder needs a simpler lifetime. Keep normal live desktop/CLI/MCP sampling independent in this release. Centralizing all live sampling would require a separate streaming protocol and is unnecessary for retained background history.

## Resource sampling

Start at two seconds, matching WinMon. Extract shared calculations from `MacFrameSource` around `DarwinSystemReader`, `MacDiskSelection`, CPU deltas and network rates. Do not simply call the public `new MacFrameSource()`: it creates process and connection readers. A dedicated sampler should also avoid starting optional sensor helpers, traffic collection, network probes, GPU power or CPU frequency work that is not needed for the selected archive metrics.

Record machine CPU, memory, the automatically selected system disk, active network interface and supported GPU utilization. Record the actual stable device IDs and labels. Initial targets are fixed defaults independent of whichever device the desktop user is viewing. A change of interface, disk or GPU breaks that metric's continuity. Retain unavailable values as null; never fill them with zero or carry an old reading forward.

The current Mac interval guard accepts at most 2.5 seconds. A two-second collector needs an explicit tolerance policy: use a collector-specific five-second maximum consistent with the portable archive, leaving desktop behavior unchanged. Validate both monotonic elapsed time and wall-clock discontinuities; rates use monotonic time only. Reset on start, wake, counter failure/reset and excessive delay. Do not create a wake assertion or wake a sleeping Mac to collect. Optional power notifications improve prompt reset, but discontinuity detection remains mandatory.

Prove native coverage in a packaged agent on Apple Silicon and Intel. Unsupported GPU/disk readings should not prevent CPU, memory and network collection. Process count is unavailable when inventory is not collected.

## Storage, health and control

Use a separate private directory:

```text
~/Library/Application Support/MacMon/Background/
    writer.lock
    recent-history.bin
    resource-trends.json.gz
    health.json
```

Directory mode 0700, files 0600. The collector is the only normal writer. Enforce a real cross-process Unix writer lock for the entire lifetime, including final flush; verify the chosen .NET/native locking primitive with another process. Reject symlinks and unexpected ownership when opening managed paths, and use same-directory exclusive temporary files followed by atomic replacement. Bound compressed and expanded input independently.

Keep up to one hour of recent readings, bounded by elapsed age and sample count, and seven days of weighted minute buckets. Checkpoint recent history approximately every eight seconds and dirty trends every minute. Each writer has at most one in-flight snapshot; sampling continues without a queue of old snapshots. Retry recoverable disk errors with bounded cadence and preserve the last committed file. On termination, stop sampling, await pending writes, then flush remaining data within a shutdown deadline while retaining the writer lease. A crash can lose the tail since the last successful checkpoint.

Versioned health should include collector version, run ID, boot ID, history generation, heartbeat time, last valid resource reading, separate recent/trend commit times and failures, and per-metric availability. Registration alone never means collecting. Show **Awaiting approval**, **Starting**, **Collecting**, **Stale**, **Unavailable** or **Off** from observed state. A fresh heartbeat with no useful resource readings must not report successful collection. Keep persistence failure distinct from live collection health.

Avoid an IPC server in the first version. Enable/disable uses Service Management. Clear performs: unregister agent, await exit and writer-lock acquisition, remove only recognized history/health/temp files, increment a private generation marker, then re-register if previously enabled. Readers discard results from an earlier generation. If stopping fails, do not clear. If deletion or restart fails, report the observed partial outcome. Preserve corrupt/unknown-version snapshots until explicit clear rather than silently replacing them; background readers never rename or repair files.

## Formats, provenance and startup merge

MacMon's pinned MonCore is `6.0.2-macos.3` from WinMon `8d28221d`. It predates the reviewed `ResourceOnly` field, portable merge helper and checkpoint optimizations. Publish a new immutable shared package identity from a reviewed source revision, rebuild dependent host packages where needed, update `dependencies/shared-packages.json`, exact references and lockfiles, and run existing boundary/compatibility checks. Never replace bytes under the current versions.

MacMon also has its own **version 7** `MacHistoryStore`, which is distinct from WinMon's version 7 restart format. Its serialized fields currently do not include resource-only provenance. Add a new Mac history version, retaining readers for versions 1–7, and persist provenance through desktop checkpoints and incident exports. Use the Mac codec and boot metadata rather than assuming WinMon restart files are interchangeable.

Startup sequence:

1. Load update-restart or ordinary desktop history through the existing `StartAsync` path. Read the committed background snapshot asynchronously without acquiring writer ownership or repairing files.
2. Validate source frequency, timestamps, boot provenance and continuity. Trim to the selected recent retention. Prefer richer desktop intervals on overlap; never fabricate partial intervals to fill a boundary.
3. Rebase background readings into the same positive virtual history clock used by Mac history restoration. Preserve existing desktop sample/investigation keys and boot IDs. Adapt the portable merge algorithm to Mac metadata rather than calling it blindly on already independently rebased inputs.
4. Restore history as a batch, then start live sampling. Do not feed restored background readings into Usage totals, incident triggers, process lifecycle inference or the GUI minute archive.
5. After the first valid desktop reading, schedule one read about ten seconds later. Fill only the missing startup handoff interval with actual background observations. Cancel on shutdown or history generation change. Never replace valid desktop readings or continuously stream collector history.

An ambiguous clock correction leaves a gap. A selected resource-only moment shows **Process details were not collected**; comparison, process pins, incident reports and MCP projections must preserve that distinction. No process births, exits or absence may be inferred from these samples.

## User experience and readers

Add a dedicated **Background collection** tab in the Preferences sidebar beside **Hardware sensors** and **Process traffic**, following WinMon's optional collector page. Use MacMon's existing sidebar/page layout rather than nesting this control under General or History. The sidebar shows **On**, **Off** or **Unavailable** from the observed collector state; the page explains approval, startup, stale readings and persistence errors in detail.

The page contains:

- **Collect resource history when MacMon is closed**, default off. Apply enable/disable through the existing Preferences **Save** action. Pending edits leave the observed sidebar status unchanged.
- Scope text: **Runs while you are logged in; pauses during sleep**. Explain that the collector continues after Quit and stops at logout.
- A status block with actual service state, last successful reading, last saved checkpoint, per-metric availability and any collection or disk error.
- A retention summary: **1 hour of recent resource history · 7 days of longer trends**. These are fixed limits for the first release.
- **Open System Settings…** when macOS approval or re-enabling is needed; **Retry** or **Repair** when the observed failure supports that action.
- **Clear background history…**, with confirmation. Clearing affects only the background archive and resumes collection if it was enabled.
- **Remove background collection…**, which unregisters the agent and offers to retain or clear saved background history.

Keep Open at login, Keep recent history and Keep resource trends independent. Opening the page or polling status never registers a service or requests approval. A failed or canceled enable/disable leaves Preferences open with the actual observed state and an actionable explanation. Disable retains history. Localize labels, help, errors and accessibility names through existing product catalogs, and verify the page at the minimum Preferences window size.

History gets **Background history** and **MacMon session history** as explicit longer-trend sources. Default to background while it is enabled; retain readable history after disable and allow an explicit user choice. Never combine overlapping minute archives. Show scope, observed coverage and last commit time. Detailed resource charts can use recent background observations; process drill-down requires a matching desktop observation.

Extend `MacArchives` and CLI/MCP historical queries with an explicit source enum, keeping the existing session default for compatibility. Return source, scope, freshness and coverage metadata. Queries read committed files and never register a service, enable collection or repair history. Live tools continue using their own collectors. Initial provisioning belongs to the signed desktop bundle; portable hosts can read existing background history.

## Packaging, updates and removal

Bundle the agent plist under `Contents/Library/LaunchAgents`, with `BundleProgram` pointing to the collector inside the app. Extend the current Swift bridge rather than adding shell-based registration. Package and sign all managed/native collector dependencies with the correct architecture and .NET entitlements, then notarize the whole bundle. Use a stable service label, launchd restart throttling and logs with bounded retention. Agent authorization and main-app Open at login remain independent.

Treat signed two-version Sparkle update behavior as a release gate: stop the old collector before replacement, preserve enabled state/history, re-register from the new bundle and verify a fresh run/version. Test failure rollback and an update interrupted while the collector is writing. Also test moving the app, duplicate app copies, external revocation in System Settings and deleted executables; offer repair without silently enabling a revoked service. Provide **Remove background collection** before app deletion and explain retained data cleanup.

## Delivery and acceptance

1. **Native feasibility:** package/register a minimal agent, prove collection after Quit and login restart, measure each metric and idle power impact. Verify sleep produces gaps and no intentional wakes.
2. **Recorder and dependencies:** update shared packages, add the resource sampler, independent bounded writers, health and Mac provenance format. Deterministic tests cover delays, errors, counter resets, final flush, corrupt files and retention.
3. **Readers and UI:** add source selection, startup merge/catch-up, resource-only presentation and historical CLI/MCP reads. Cover overlaps, early boot, boot changes, clock correction, stale asynchronous reads and preserved investigation keys.
4. **Signed lifecycle:** validate enable/approval/revocation/disable/clear, two simultaneous app instances, writer exclusion, full disk, crash recovery, logout/login, signed update/rollback and removal. Run appropriate existing managed/native/package checks and inspect localized Preferences/History renders.

Acceptance scenario: enable, quit MacMon for ten minutes while logged in, reopen and see measured resource intervals through the closed period with unavailable process attribution. Sleep and logout remain visible gaps. Disabled collection stays off after login, retained history remains readable, and clear cannot resurrect an older in-flight snapshot.

Benchmark both empty and fully retained archives for at least paired 15-minute runs, plus a longer power/thermal observation. Compare desktop alone, collector alone and both together. Record CPU time, peak/retained memory, allocations, logical/physical writes, wakeups, metric coverage, checkpoint duration and startup latency. Report before/after in the existing performance documentation; set release budgets from native baselines rather than copying Windows numbers.

## System daemon variant for full machine coverage

For collection across logout and before sign-in, retain the sampler/recorder/read-only source architecture but use `SMAppService.daemon(plistName:)`, explicit administrator approval, machine storage under `/Library/Application Support/MacMon`, and a dedicated non-login service identity where supported. A narrow privileged management component owns setup, grants, clear and removal; ordinary clients do not write machine history. Prefer a non-root collector and establish actual native counter access under that identity before committing to coverage.

This variant additionally requires authenticated management requests, explicit per-account archive read grants, administrator-controlled targets, machine-wide clear consent, protected binary/data paths, boot-before-login tests, cross-user access tests, and an update/removal transaction. Do not make a large .NET collector run as root merely to obtain persistence. If machine scope becomes the requirement, this variant replaces the agent scope rather than silently sharing per-user history across accounts.

## Implemented result and acceptance record

The implementation starts from MacMon `5148af7`, independently of the unrelated
performance edits in the original checkout. It adds the per-user agent, private
background archives, separate recent/minute writers and health, the dedicated
Preferences sidebar page, explicit longer-trend sources, startup merge and one
handoff read, resource-only history format 8 and incident/query projections,
read-only CLI/MCP source selection, packaging and Sparkle stop/resume handling.
The system daemon variant remains outside this chosen per-user scope.

The collector reuses `MacFrameSource` through its internal system-only construction
path and shared rate calculations, with a five-second interval tolerance only for
the background sampler. Frequency and GPU energy reads are skipped. Unsupported
metrics remain null. No additional native sensor or traffic collection is enabled.

Resource-only observations also suppress pinned process rows and selection actions;
they never turn a saved pin into an apparent exit. Clearing history preserves a
pending enable-checkbox edit, and oversized generation records are rejected without
allocating their payload or modifying the file.

The Mac merge normalizes validated continuous segments for the portable join,
preserves explicit sleep gaps, restores desktop keys and boot IDs, and skips imports
that cannot fit safely between older desktop clock keys. Ambiguous backward clocks
or an unmarked discontinuity leave background imports unavailable for that join.
Background clear uses unregister/await-lock/delete/re-register rather than a new IPC
protocol. Removing collection offers to retain or clear history. New package assets
are reproducible from source while their release download location is unset.

Local evidence (Apple Silicon, macOS 26.6.2, SDK 10.0.401):

- Two independent package exports/builds produced identical hashes for all four
  new package identities; 1,649 portable MonCore and 39 headless tests passed.
- Focused collector, native coverage, Preferences, read-only archive query, incident
  provenance, known sleep-gap and old-history-version regressions passed. Minimum
  width dark/light Preferences renders were inspected.
- All 313 CLI/MCP host tests passed. Product localization covers all ten catalogs;
  the audit reported zero errors. Tooling tests passed with their explicit skips.
- The ad hoc signed Apple Silicon app passed package verification and native smokes.
  Its isolated 12-second collector smoke retained five resource-only observations,
  CPU/memory/disk/network/GPU coverage, both archives and no checkpoint failures.
  It used 0.598 CPU seconds including startup/final flush and ended at 72.5 MB
  working set. This short check is not a steady-state energy or retention benchmark.

Evidence lives in ignored `artifacts/background-renders`, package output under
`artifacts/osx-arm64`, and verification logs named `macmon-background-*` in the
local temporary directory. `artifacts/background-validation` collects the final passing verification evidence.
`tools/verify.sh --smoke` completed successfully: 1,050 Mac tests passed with one
explicit skip, all 313 host tests passed, 34 tooling tests completed with two
explicit skips, and the native smoke sequence passed. After final process-pin,
pending-Preferences and bounded-control-record fixes, all 221 affected process,
history, background and navigation tests passed. Both architectures publish and
pass ad hoc signing verification; native Intel execution was correctly skipped on
the Apple Silicon host. A separate packaged-process check proved cross-process
writer exclusion and SIGTERM exit 0 with both final checkpoints healthy.

No valid Developer ID identity was available in the session. Real System Settings
approval/revocation, login/logout and sleep/wake under launchd, signed two-version
Sparkle update/rollback, physical Intel execution, macOS 15 execution and paired
15-minute/full-retention power measurements remain release acceptance gates. The
isolated collector smoke never registers or enables the account's login agent.

# Shared CLI and MCP refactoring design for WinMon and MacMon

Status: WinMon shared extraction reviewed; initial MacMon hosts implemented.
See [the implementation and review record](docs/CLI-MCP.md) for current scope and remaining work.

Date: December 5, 2026.

## Objective and delivery order

Refactor the existing WinMon CLI and MCP implementations into shared libraries before building MacMon CLI and MCP hosts. Preserve WinMon's existing public behavior and performance while establishing portable, tested extension points for macOS.

The first implementation milestone belongs entirely in the WinMon repository. It ends with WinMon running against the shared libraries, portable verification, versioned package artifacts, and an implementation record. MacMon hosts and Mac application extraction are a subsequent milestone.

The design is based on static inspection of WinMon commit `ba9e9a3e6558bada2e53f581d100d552a52113b3` and MacMon commit `ce0db39`. No Windows runtime acceptance was performed for this design. Implementers must read the target repository's current `AGENTS.md`, inspect the current code, and reconcile changes since those revisions before editing.

## Review findings

WinMon already has useful foundations:

- `IFrameSource` separates native collection from portable monitoring.
- `MonitorSession` owns sampling, accounting, retention, and ordered publication.
- MCP's `SamplingOwner` shares serialized collection across requests, handles warm-up and freshness, and stops sampling after idle periods.
- CLI and MCP tests characterize cancellation, identities, output, terminal interaction, response budgets, and lifecycle behavior.
- MCP returns structured availability and freshness metadata and limits disclosure and response size.

The current boundaries still obstruct reuse:

| Current implementation | Required change |
| --- | --- |
| CLI and MCP target Windows and compile linked desktop source files | Move reusable implementations to owned libraries; leave native and product integration in platform hosts/providers |
| `CliCommand`, report sampling, and interactive monitoring construct Windows collectors and network clients | Centralize construction and lifecycle in platform composition |
| MCP's partial `DiagnosticTools` combines protocol, queries, native readers, and presentation | Extract transport-independent use cases and results |
| MCP connection projection explicitly assumes `WindowsFileTime` | Join by complete portable lifetime identity |
| Ranking and usage APIs default to Windows identity policy | Require a policy in headless composition and pass it consistently |
| `SnapshotReport` combines report models, projection, and Spectre rendering | Separate query results from terminal presentation |
| Mac runtime logic partly lives in the Avalonia project | Later extract only nonvisual Mac behavior into `MacMon.Runtime` |

This is an architectural review, not a claim that these Windows assumptions are defects for current Windows callers.

## Target architecture

Proposed projects:

```text
MonCore                     Portable monitoring models and algorithms
MonCore.Headless             Runtime ownership, queries, result models, provider contracts
MonCore.Terminal             Command construction, terminal rendering and interactive frontend
MonCore.Mcp                  MCP declarations, serialization, schemas and response budgets

WinMon.Cli                  Thin Windows CLI composition root
WinMon.Mcp                  Thin Windows MCP composition root
MonCore.Windows             Windows collection and native integrations

MacMon.Runtime              Later: Mac providers, persistence policy and launchd coordination
MacMon.Cli                  Later: thin Mac CLI composition root
MacMon.Mcp                  Later: thin Mac MCP composition root
MonCore.MacOS               Existing Mac collection and native integrations
```

Dependency direction:

```text
MonCore.Headless -> MonCore
MonCore.Terminal -> MonCore.Headless
MonCore.Mcp      -> MonCore.Headless

WinMon.Cli -> MonCore.Terminal + Windows provider composition
WinMon.Mcp -> MonCore.Mcp      + Windows provider composition
Windows provider composition -> MonCore.Headless + MonCore.Windows

MacMon.Cli -> MonCore.Terminal + MacMon.Runtime
MacMon.Mcp -> MonCore.Mcp      + MacMon.Runtime
MacMon.Runtime -> MonCore.Headless + MonCore.MacOS
```

Keep shared source in WinMon initially. MacMon consumes pinned packages rather than copied source or compilation links into another application. Package versions must identify their actual contents; update dependency locks deliberately.

`MonCore` remains a portable leaf. `MonCore.Headless` references neither UI frameworks, Spectre.Console, the MCP SDK, nor native adapters. Spectre and command parsing belong in `MonCore.Terminal`; MCP SDK references belong in `MonCore.Mcp`.

Place Windows provider implementations in the existing Windows adapter where that preserves its role, or in one small Windows composition assembly if they would otherwise introduce inappropriate dependencies. Choose after inspecting the current graph. Do not put Windows implementations in portable libraries or create a large service hierarchy.

## Runtime ownership

Extract the behavior of MCP's `SamplingOwner` first, using its existing tests as the behavioral baseline. Do not replace the already-established `MonitorSession` sampling engine.

The headless runtime owns:

- One session and serialized native collector lifecycle per host process.
- Warm-up, current-reading freshness, immutable publications, and bounded retained windows.
- Request leases, cancellation, idle shutdown, and feature activation.
- Consistent configuration, identity policy, usage accounting, and retention budgets.
- Current queries and bounded-duration observations.

Three caller lifetimes use the same runtime:

| Caller | Ownership |
| --- | --- |
| Snapshot or bounded report | Hold a lease until the requested observation completes |
| Interactive watch | Hold a lease for the terminal session |
| MCP | Share leases across requests; shut down after the idle deadline |

Preserve current MCP timing and limits during extraction, including its 30-second idle timeout, two-second freshness boundary, warm-up behavior, and retained publication bound. Change policy only in a separately justified step.

Cancellation of one request must not stop another request's sampling. A long observation holds its lease until completion. Shutdown and disposal must be idempotent. A restarted collector requires a new baseline, and unobserved periods remain gaps.

Keep session mutations on one serial owner and publish immutable data to readers. Avoid introducing unbounded publication queues. Preserve ordered drains and accounting; do not drop arbitrary session callbacks to enforce a queue limit.

Sampling is shared within one process. Attaching CLI or MCP to the GUI, sharing collectors across processes, and a monitoring daemon require a separate IPC design and are outside this milestone.

## Platform providers

Introduce small contracts for existing differences, with asynchronous entry points for potentially slow operations:

| Provider seam | Responsibility |
| --- | --- |
| Collector composition | Source factory, configuration, identity policy, capabilities, optional feature lifecycle |
| Hardware inventory | On-demand inventory and section availability |
| Historical evidence | Events, failures, source coverage, bounded reads |
| Saved data | Incident/report discovery and reads, usage archives, trends, paths and ownership |
| Platform activity | Separate Windows services and Mac launchd queries |

Use typed requests and results; avoid a general string-keyed service locator. Keep native defaults out of shared constructors. Test doubles should implement the same deliberate contracts as production providers.

Windows process traffic currently feeds service snapshots through sampling options. Mac collection supplies source-owned `CapturedFrame.ObservedNetwork`. Preserve these two collection paths behind platform composition. The shared layer must not apply a second baseline, clock conversion, or executable-attribution replacement to source-owned traffic.

Feature activation must follow request ownership. The Windows service client and future Mac native traffic reader retain their own status and coverage semantics. Do not make Windows network service states the universal traffic contract.

## Shared use cases and transport boundaries

Extract query behavior from CLI commands and MCP handlers into headless operations such as:

```text
GetSystemSnapshot
ListProcesses
GetProcessDetails
GetConnections
GetUsage
ObservePerformance
ReadPerformanceHistory
ReadResourceTrends
ReadIncident
```

Each operation returns typed results and observation metadata. Terminal rendering, localization, JSON formatting, MCP attributes, and MCP error construction stay in their frontend layers.

Preserve existing WinMon CLI syntax, defaults, exit codes, JSON field meanings, MCP tool names, schemas, and status behavior during extraction. Shared internal models may differ from existing wire DTOs; use compatibility projections where necessary. Version semantic changes explicitly.

Retain terminal escaping, redirected-output behavior, `NO_COLOR`, terminal capability checks, cancellation, resize handling, input state, and terminal restoration. Product branding and localized strings must be supplied through an explicit frontend boundary rather than linked generated desktop resources. Windows update, installation, registration, and network setup commands remain product integrations registered by Windows hosts.

CLI and MCP may apply different disclosure policies to the same underlying query. Preserve MCP's omission of paths, command lines, identifiers, and endpoints unless its contract explicitly permits their inclusion. Do not filter on hidden fields in ways that reveal their contents. Preserve text sanitization and the existing 256 KiB MCP result budget, including both text and structured content.

## Identity, capabilities, and measurement contracts

Require `ProcessIdentityPolicy` at platform registration. Supply it consistently to ranking, grouping, accounting, persistence, and targeted capture operations. Keep existing public MonCore defaults compatible with Windows callers; new headless entry points must not silently use those defaults.

- Process lifetime identity is PID + opaque start token + domain.
- Serialize start tokens as strings.
- Join connection and traffic ownership by full identity, including domain.
- Preserve executable attribution segments across `exec`; a lifetime can contain multiple executable observations.
- Preserve MacMon's exact-path grouping policy, rather than normalizing paths as Windows executables.
- Platform support and availability in one observation are different concepts.

| Measurement | Required Mac behavior |
| --- | --- |
| Process CPU | Percentage of total machine capacity; explicitly distinguish any one-core capture threshold units |
| Process memory | Resident bytes; physical footprint remains a separate measurement |
| Private committed memory | Unavailable when unsupported, without substitution |
| Disk utilization | Estimated I/O activity, with its definition carried into presentation |
| Process I/O | All-device process I/O; no invented selected-disk attribution |
| GPU | Device-wide utilization; unsupported process GPU readings remain unavailable |
| Missing readings | Null and explicit availability/coverage, never fabricated zero |

Results carry observation time, source/session, interval, freshness, gaps, partial coverage, and truncation as applicable. Use monotonic time for elapsed intervals and UTC wall time for interchange. Session usage covers periods observed by that host; idle time is not implicitly observed and host-local totals are not GUI totals.

Capabilities should make unsupported choices discoverable. Preserve existing Windows choices while allowing future Mac commands and tools to expose the supported sorts and features honestly.

## Later Mac extraction and hosts

This section constrains shared extension points; it does not authorize Mac implementation during the WinMon milestone.

Extract nonvisual behavior from MacMon into `MacMon.Runtime`:

- Mac history loading, checkpointing, boot/clock validation, and correlated investigation sidecars.
- Usage/trend archive coordination, leases, and consistent snapshot reads.
- Incident storage, automatic-capture ownership, and native scoped capture evaluation.
- Launchd freshness, bounded history, verified lifetime matching, and attribution.

Split UI text, formatted rows, and property-change presentation from domain logic. For example, `LaunchdPresentation` currently mixes matching and inventory state with display behavior. Existing UI consumers can adopt extracted components incrementally; a full GUI runtime rewrite is unnecessary.

Preserve `MacHistoryStore` and its format/compatibility behavior. Windows restart history is not a substitute. Preserve existing capture ownership markers and pruning rules so one product or host cannot prune another's files.

Each host gets explicit writable settings and recording locations. Reading GUI archives must use consistent committed snapshots without taking writer ownership or modifying files. Keep current locking, atomic replacement, sidecar correlation, expanded-size limits, and invalid-file preservation behavior.

Keep services and jobs separate:

- WinMon retains `services` and MCP `list_services`.
- MacMon exposes `jobs`, `watch --tab jobs`, and MCP `list_jobs`.
- Mac job discovery states its caller bootstrap-context scope and freshness; it does not imply a machine-wide inventory.
- Share terminal navigation and table infrastructure without forcing launchd into Windows service records.

Initial Mac delivery should cover snapshots, hardware, processes, connections, usage, jobs, and bounded performance observation. Add interactive watch, traffic, sensors, saved investigations, and platform diagnosis in subsequent slices. Diagnosis needs Mac-specific evidence interpretation and advice; copying Windows thresholds and tracing recommendations is insufficient.

Mac packaging must include and resolve the native collector library and sensor helpers from terminal/MCP launch contexts, including launch from an arbitrary working directory. Validate both architecture packages and distinguish package inspection from execution on real hardware.

## WinMon implementation sequence

1. **Baseline and inventory.** Read current instructions; record verification and performance baselines. Inventory command syntax, JSON, MCP tools/schemas, linked source, native construction, and lifecycle ownership. Reconcile current code with this proposal and record decisions.
2. **Headless runtime extraction.** Move portable ownership and publication behavior out of `SamplingOwner`, introduce provider seams, and migrate WinMon MCP without changing its public behavior. Keep mechanical extraction separate from semantic portability fixes.
3. **Use-case extraction.** Move query/projection behavior into headless services, preserve transport DTOs, and remove Windows-only identity assumptions from portable paths. Add exact-path and mixed-domain fixtures while preserving Windows output.
4. **Terminal extraction.** Move reusable parser construction, reporting, interactive state, input, tables, and charts into `MonCore.Terminal`. Migrate CLI sampling to the shared runtime. Keep product/native commands in the Windows host.
5. **Boundary and package completion.** Remove shared-library links to desktop source. Establish architecture checks, portable test projects, reproducible pinned package consumption, and documentation. Follow the repository's packaging/versioning conventions rather than inventing a package version here.
6. **Windows acceptance and handoff.** Run required verification, affected CLI/MCP protocol and package smokes, and before/after performance measurements. Record actual results and remaining platform checks. Deliver the package/version/API information needed for a separate Mac implementation task.

Do not combine structural extraction with command redesign, wire-schema cleanup, changed sampling defaults, daemon/IPC work, process-control additions, or Mac host creation.

## Verification and acceptance

Use existing characterization suites as the starting point. Move portable tests with their source ownership and keep native, terminal integration, installer, and protocol tests at the appropriate boundaries.

Required evidence:

- Portable libraries build without native adapters or desktop dependencies; architecture checks enforce this.
- WinMon command syntax, exit behavior, JSON, MCP tools, schemas, and error/status contracts retain characterized behavior.
- Concurrent MCP requests share one serialized source; request cancellation does not cancel other readers.
- Warm-up timeout, idle shutdown, collector restart, shutdown races, and long observation leases remain correct.
- Missing readings, baseline intervals, sleep gaps, stale data, PID reuse, mixed lifetime domains, case-sensitive executable grouping, and exec-segment attribution have meaningful fixtures.
- Equivalent CLI and MCP queries over the same fake observations agree on measurements, subject to documented transport/disclosure differences.
- Retention/publication budgets, MCP response limits, slow readers, and long-running watch remain bounded.
- MCP stdout contains protocol traffic only; diagnostics go to stderr.
- Terminal interaction, escaping, redirect behavior, cancellation, and restoration retain coverage.
- Archive readers preserve invalid files and respect atomic commits, ownership, and concurrent writers.
- Required Windows normal/Store checks and affected CLI/MCP installer, package, and stdio smokes pass as directed by current `AGENTS.md` and verification documentation.
- Structural/hot-path changes have before/after collection, allocation, throughput, idle, and retained-memory measurements. Investigate unexplained regressions and record results in WinMon's performance history.

Run portable suites on Windows and macOS before claiming cross-platform acceptance. If an environment is unavailable, explicitly record the missing evidence; a source review or cross-build is not a native execution pass.

The WinMon milestone is complete when the existing Windows hosts consume the shared libraries, required checks pass, package artifacts and dependency information are available, and implementation notes explain any departure from this design. Mac hosts remain unimplemented at that milestone.

## Source map

WinMon paths, relative to its repository:

- `AGENTS.md`
- `src/WinMon.Cli/WinMon.Cli.csproj`
- `src/WinMon.Cli/CliCommand.cs`
- `src/WinMon.Cli/ReportSampling.cs`
- `src/WinMon.Cli/InteractiveMonitor.cs`
- `src/WinMon.Cli/InteractiveState.cs`
- `src/WinMon.Cli/SnapshotReport.cs`
- `src/WinMon.Cli/WatchRecording.cs`
- `src/WinMon.Mcp/WinMon.Mcp.csproj`
- `src/WinMon.Mcp/Program.cs`
- `src/WinMon.Mcp/SamplingOwner.cs`
- `src/WinMon.Mcp/DiagnosticTools.cs` and its partial implementations
- `src/WinMon.Mcp/Responses.cs`
- `src/MonCore/Monitoring/ProcessRanking.cs`
- `src/MonCore/Monitoring/UsageLedger.cs`
- `tests/WinMon.Cli.Tests/`
- `tests/WinMon.Mcp.Tests/`

MacMon paths, relative to this repository:

- `dependencies/moncore/README.md`
- `src/MonCore.MacOS/MacFrameSource.cs`
- `src/MonCore.MacOS/MacHardwareInventory.cs`
- `src/MonCore.MacOS/MacLaunchdReader.cs`
- `src/MonCore.MacOS/MacHistoryEventReader.cs`
- `src/MacMon/LaunchdMonitor.cs`
- `src/MacMon/LaunchdHistory.cs`
- `src/MacMon/LaunchdPresentation.cs`
- `src/MacMon/NativeCaptureValues.cs`
- `src/MacMon/MacHistoryStore.cs`
- `src/MacMon/MacHistoryFiles.cs`
- `src/MacMon/LongTermHistory.cs`
- `src/MacMon/IncidentWorkspace.cs`
- `src/MacMon/MacCaptureReports.cs`

## Handoff prompt: implement in WinMon first

Use this prompt in a WinMon checkout, attaching this design if the sibling MacMon repository is unavailable:

> Implement the WinMon-first shared CLI and MCP refactor described in `../MacMon/SHARED-CLI-MCP-DESIGN.md` (or the attached copy). Read WinMon's current `AGENTS.md` first, inspect the current CLI/MCP/MonCore code and tests, and reconcile this proposal with the current repository. Save the reconciled design to `docs/design/SHARED-CLI-MCP.md`, add it to the design index, and keep an implementation record of decisions, verification, and departures from the proposal.
>
> Complete the shared refactor in WinMon before any MacMon hosts are built. Establish portable `MonCore.Headless`, `MonCore.Terminal`, and `MonCore.Mcp` libraries, or justify a smaller equivalent boundary in the design. Keep MonCore a portable leaf. Extract MCP sampling ownership first, preserve its lifecycle behavior, move transport-independent queries into headless services, then extract the reusable terminal frontend and migrate both existing Windows hosts. Keep Windows native integrations, installation, update, registration, and setup behavior in Windows providers/composition. Eliminate linked desktop source from reusable libraries.
>
> Preserve existing WinMon command syntax, defaults, exit codes, JSON meanings, MCP tools/schemas/statuses, localization, disclosure rules, response limits, and terminal behavior. Separate mechanical extraction from semantic changes. Require platform identity policy in headless composition; support complete lifetime-domain identity, exact-path grouping, and source-owned network frames without changing established Windows behavior. Keep Windows services distinct from future Mac jobs. Do not introduce a daemon, GUI IPC, new process-control features, or a wire-contract redesign.
>
> Use the existing characterization tests and add meaningful portable coverage for lifecycle/concurrency, cancellation, warm-up/idle restart, identities, unavailable readings, gaps, query equivalence, retention, and transport boundaries. Run all checks required by current repository instructions, affected CLI/MCP protocol/package/installer smokes, and appropriate before/after performance measurements. Record actual evidence and investigate unexplained regressions. Verify portable builds/tests on macOS if available; otherwise identify that check as outstanding rather than claiming it passed.
>
> Package the shared libraries with deliberate versions and reproducible dependency information, following repository conventions. Finish with a concise report of changed boundaries, preserved contracts, tests and measurements, package locations/versions, and any remaining Mac acceptance work. Do not implement `MacMon.Runtime`, `MacMon.Cli`, or `MacMon.Mcp`, and do not modify the MacMon checkout as part of this task. Stop at the completed WinMon shared-library milestone with a concrete API/package handoff for the later Mac implementation.

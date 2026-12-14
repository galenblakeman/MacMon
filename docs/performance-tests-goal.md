# Performance tests implementation goal

Status: complete, December 13, 2026. The four-page feature in [the design](PERFORMANCE-TESTS-DESIGN.md) is implemented and verified against the frozen source candidate. Hardware/manual acceptance limits remain explicit below; this does not certify a notarized release.

## December 14 follow-up: Debug worker native dependency failure

A user CPU report (90 °C limit) exposed an acceptance gap: an update-enabled
unbundled Debug bridge linked Sparkle but only searched `../Frameworks`, the app
bundle layout. The worker failed loading the shared bridge before its workload.
The December 13 packaged acceptance did not cover this development configuration.

`tools/build-native.sh` now stages Sparkle in the build output's `Frameworks/`
folder whenever updates are enabled and embeds both development and bundle loader
paths. Dependency staging also runs on incremental builds. The new
`test_native_build.py` regression builds an update-enabled bridge and loads it in
fresh subprocesses from both layouts without `DYLD_*` overrides; it also verifies
restaging after the framework folder is removed.

Rebuilt the affected Debug output with `MACMON_ENABLE_UPDATES=1`. Native worker
acceptance passed CPU, readable temperature stop, Memory, Disk, lease/EOF,
exclusion, denied-unlink reporting and forced disk cleanup. A short CPU run with
the reported 90 °C limit completed in 1.23 seconds. Evidence is in ignored
`artifacts/performance-tests/debug-sparkle-fix/`. All 37 tooling tests passed
(`debug-sparkle-tooling.log`), and `git diff --check` passed. The historical frozen
manifest below belongs to the December 13 candidate; this follow-up changes the
native build script and adds the regression, without changing workload engines.

## Implemented in the first iteration

- Modeless Performance tests window, Tools and Compact More entry points, responsive page selector, per-page settings/results, persistent active-test footer and stop-before-quit integration.
- Separate workload process using the existing executable's `--performance-test-worker` mode. This intentionally replaces the proposed separate worker project, preserving process isolation without adding another packaged host.
- Versioned bounded pipe protocol, run IDs, explicit network consent validation, lease/EOF/deadline cancellation, per-user cross-process lock, bounded stop/kill/reap and idle-sleep activity.
- Managed memory engine extracted from WinMon, portable NDT7 and Cloudflare clients, native Metal shader workload and CPU workload, sequential POSIX disk test with cache avoidance, timed flush and immediate unlink.
- Reports retain immutable configuration and partial updates. Network tests use mocks; no live provider consent or Internet speed test has been initiated.

## Verification so far

- Debug build passes. A native rebuild reports the existing StartupInventory deprecated API warning; the new Swift bridge compiles.
- 21 focused tests pass: dialog consent, narrow layout, configuration validation, bounded protocol, median/report behavior and mocked network clients.
- `tools/check-performance-tests.py` completed bounded native CPU, Metal GPU, memory and 256 MiB disk smokes on the local Apple M2 Pro. Disk scratch folder was empty after exit.
- Invalid duration and missing network consent are rejected. Parent stdin EOF stopped the worker in 0.38 seconds in the initial acceptance run.
- Evidence: ignored `artifacts/performance-tests/*.json`.
- Native bridge also cross-compiles for x86_64; this does not establish physical Intel execution acceptance.

## Second iteration

- The first full regression run passed: 1,101 passed, zero failed, one reported skip, total 1,102 (3m05s). Later changes have focused checks; the full suite must run again for the final candidate.
- Added a read-only `MacWorkloadTelemetry` reader with CPU tick deltas and exact Metal/IOAccelerator registry-ID matching. Native acceptance observed both CPU utilization and selected-device GPU utilization.
- Added optional temperature sampling, limits stored in Celsius and displayed in the selected unit, four-second required-sensor freshness, GPU-temperature attribution checks, thermal stop reasons and awaited sensor-helper teardown.
- Throughput excludes batches crossing warmup/measurement boundaries, uses the configured measured interval and excludes worker retirement time.
- Added an injectable coordinator contract and a UI regression proving that switching to an unconfigured Disk page preserves the active CPU Stop action, completion restores Disk validation and stale updates do not overwrite the result.
- Added unit selection, per-pass disk filtering, stable series colors/labels, point tooltips, memory pass axis, temperature-unit projection, missing-result dashes and clearer provider/active Stop labels. Fast disk phases now publish a final trace sample even when shorter than the update interval.
- Rendered all four pages at 1040 × 720 and 680 × 520 in Light/Dark; inspected the default CPU and minimum-size Network renders. These are headless renders, not native window/VoiceOver acceptance.
- Native lifecycle checks now prove concurrent-worker rejection, parent EOF, lease expiry (5.13 seconds), clean normal disk exit and clean forced disk termination. They exposed and fixed a lock-open exception outside the worker's error envelope and non-cancellable console-pipe reads; independent bounded waits now supervise the read.
- Network clients now publish explicit completed-phase markers, allowing a cancelled upload to retain a completed download while the overall run remains stopped/partial.

## Final acceptance

The final source candidate is recorded by SHA-256 for 555 source/build inputs in ignored `artifacts/performance-tests/frozen-source.json`. The package and full verification use that candidate. Documentation changes do not change these inputs.

| Design requirement | Implementation and evidence |
| --- | --- |
| Four pages, MacMon styling, responsive layout, one active test | Shared `PerformanceTestsWindow`, theme resources and `PerformanceChart`; UI regression covers navigation/active Stop/copy ownership/stale updates; native Tools and Compact More entry points, minimum-size layout and result charts reviewed |
| Isolated cancellable work; no indefinite orphan | Same executable in worker mode, bounded protocol, lease/deadline, per-user lock, bounded cooperative stop/kill/reap; packaged EOF, lease expiry and duplicate-worker checks pass |
| Actual parent crash | Task-owned GUI killed while GPU worker ran; child retired in 0.183 seconds; `parent-crash.json`; broken output pipe cancels ownership without a second write exception |
| Native CPU/GPU, sensors and timing | Native Metal Shader/Geometry/Texture and Automatic phase partition; CPU load and read-only selected GPU telemetry; completed-batch timing, thermal/freshness guards; native individual phases, 30-second Automatic and configured temperature-stop checks pass |
| Memory method and partial results | WinMon-derived managed buffers/vector operations/pointer chase; headroom/pressure checks, completed-pass medians; native completion plus deterministic statistics/report tests |
| Disk method and cleanup | Local folder validation, reserve per pass, exclusive scratch file, F_NOCACHE, timed fsync; immediate unlink; native ordinary/forced-exit cleanup and real ACL-denied unlink failure with retained path pass |
| Explicit network consent and accurate labels | Consent required in UI and worker before requests, reset on provider change, not persisted; mocked protocol/cancellation/completed-phase tests; provider disclosures and HTTP latency versus transport RTT |
| Close, Quit, settings, localization and accessibility | Native one-Quit worker retirement and restart with consent off; ten-language layout tests plus enlarged translated text; native AX roles/names and polite status updates inspected |

### Fifth iteration

- Native Light/colorblind/Fahrenheit review observed the Metal shader at 96% GPU utilization, separate CPU/GPU series and Fahrenheit temperatures. CPU-only/GPU-only modes now show only their relevant temperature limit; three regression cases pass.
- Fixed output-pipe handling after the real parent-crash review. The child now cancels ownership when its parent cannot receive output. The native crash check above proves retirement; the corresponding broken-pipe unit test passes.
- Final self-contained arm64 packaging passed, including packaged native collector/sensor/startup smokes. This is an ad-hoc development bundle, not a notarized release.
- Final packaged acceptance (`frozen-worker/`) passed consent/duration rejection, parent EOF (0.08 s), lock exclusion, lease expiry (5.08 s), CPU, all three GPU phases plus short Automatic, configured temperature stop, Memory, Disk, denied unlink and forced-disk cleanup. No live Internet speed test was run.
- Full frozen verification passed (`frozen-verification.log`): Release build zero warnings/errors; 1,135 Mac tests passed, zero failed, one reported skip (2m58s); 313 host tests passed, zero failed (1m18s); 36 Python tooling tests passed. Localization has 1,527 catalog keys and zero errors. Shared-package provenance/locks and native syntax/startup checks passed. Native Swift startup inventory compilation retains its existing deprecated-API warning. The signature-mismatch line in tooling output is expected rejection-test evidence; the suite ends OK.
- Rechecked all 555 frozen source/build hashes after packaging and acceptance: unchanged. `git diff --check` passes. No commit, publication, ordinary-profile preference change or live Internet test was performed.

### Implementation decisions and acceptance limits

The worker uses the existing packaged executable instead of a separate worker project. Presentation uses one shared shell and dynamically built page controls rather than four separate view classes. Both retain the design's process isolation and four-page interaction. Disk creates one unique file directly in the selected folder and immediately unlinks it; reading rewinds the open descriptor rather than reopening the name. This provides crash cleanup while retaining the cache/flush policy. Window Close offers Cancel (keep running) or Stop and close; application Quit stops the run and completes shutdown.

Local native acceptance is Apple M2 Pro on macOS 26.6. The native bridge cross-compiles for x86_64, but physical Intel and macOS 15 execution remain unverified. Actual removable-media disconnection, eGPU removal, real sleep/wake and VoiceOver spoken announcements have not been exercised. Clock/sensor/thermal failure policies have deterministic tests, which do not replace those hardware checks. Live external-provider acceptance remains unperformed; clients were tested with mocked transports and consent was left off. Dashboard responsiveness was measured during a run; a matched before/after collector-overhead comparison was not performed. These are limits of acceptance, not claims of passed hardware or release validation.

## Third iteration

- Implemented native Metal Shader, Geometry and Texture workloads and deterministic Automatic phase cycling every ten measured seconds. Phase-specific work units and intervals remain separate; batches crossing phase/warmup/deadline boundaries are excluded.
- Native acceptance completed each workload separately and a 30-second Automatic run traversed all three phases with nonzero completed work. The shader/geometry batches were subsequently enlarged to reduce submission overhead; `final-phase-acceptance/` records the updated candidate's acceptance run.
- A native CPU temperature limit stopped before workload execution, proving readable local temperature acquisition and the preflight guard. The sensor reader's awaited disposal retires its helper before the worker returns.
- Added normalized, non-sensitive saved test choices to MacPreferences. Consent, disk paths and execution are excluded. Disk defaults to an app-owned scratch folder created only on Start.
- Added native model/power/Low Power Mode and volume/filesystem/free-space metadata, planned disk read/write volume, current server display and generic sleep/clock interruption supervision for every test kind. Sleep supervision compares continuous versus awake Mach time and wall/monotonic elapsed time.
- Reports now show readable immutable configuration. Active-run copies are explicitly partial and remain owned by the active run when another page is selected. UI tests cover copy ownership, Keep running versus Stop and close, persisted-choice normalization and phase interval arithmetic.
- Appearance/resource changes invalidate chart/legend rendering; saved preference/language/unit changes refresh the modeless window. Status announcements are coalesced to phase/whole-second changes.
- Expanded localization discovery into nested source/XAML files and feature field labels. New-key inventory is in ignored `artifacts/performance-tests/new-localization-keys.json`; translations are not complete yet.
- Focused tests have passed after the changes (57 combined feature/settings/network tests, with later focused checks). Re-run the full suite against the final frozen candidate after localization and package/UI acceptance.

## Fourth iteration

- Added 144 English product keys and translations across all nine other catalogs, reusing matching WinMon translations where applicable. The localization audit passes with 1,527 catalog keys and zero errors. Protocol IDs, vendor names and measurement units remain invariant. Copied reports localize labels/outcomes while retaining canonical technical method contexts.
- Added translated minimum-size layout checks for all ten languages and enlarged-text cases for German, French, Russian and Japanese. Fourteen layout cases pass; inspected native/headless German and Japanese renders. Combined feature/network checks passed (48), followed by focused close/desktop checks (39).
- Built and ad-hoc signed an isolated self-contained arm64 bundle under `artifacts/performance-tests/package`. Normal package smokes passed. Its performance workers passed CPU, every Metal phase, memory, disk, lease/EOF, cross-process exclusion, configured temperature stop, forced disk termination and a real ACL-denied unlink failure. The latter retains an explicit failed result/path and Reveal in Finder action. Native scratch folders were empty after ordinary/forced exit.
- Verified current M-Lab privacy/AUP and Cloudflare privacy/about/terms pages on December 13, 2026. The UI discloses M-Lab's publication of public IP/test data and Cloudflare test requests. No live Internet speed test or provider consent acceptance was performed.
- Native CUA review used the marked isolated `native-ui` profile, not ordinary MacMon preferences. Tools → Performance tests and Compact More → Performance tests both open the window. Observed CPU utilization/temperatures, navigation to Memory while CPU continued, named active Stop, completed Memory medians/latency and a completed Disk pass/median/chart. Network Start remained disabled without consent; changing provider displayed its matching disclosure. A native resize verified the 680 × 520 client layout and persistent footer.
- Native restart verified the changed M-Lab provider and 680 × 520 size were restored. Consent remained unchecked, prior results were not restored and saved PerformanceTests contains no consent or disk path.
- The native review caught Quit first closing the test window but leaving MacMon running. An application-level first-chance shutdown handler now retires the worker before retrying shutdown; the rebuilt bundle completed one Command-Q with an active CPU run, without a second Quit or orphaned worker. Window-only Close retains its Cancel / Stop and close workflow.
- The isolated shutdown run recorded 42 diagnostic rows, zero sampling gaps, maximum sample interval 1.004012 seconds, maximum sample age 0.941552 seconds and maximum UI heartbeat interval 1.060330 seconds. This is responsiveness evidence, not a matched whole-app CPU improvement claim.
- README, App guide, developer guide and parity status now describe the feature and distinguish its methods from physical-media/DRAM maxima or Windows benchmark scores. Physical Intel, macOS 15, real removable-media removal and VoiceOver speech remain hardware/manual acceptance limits.

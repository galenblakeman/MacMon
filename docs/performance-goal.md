# Whole-app performance goal

Reduce steady-state MacMon CPU, including collector children, by at least 25%
in matched 30-minute measurements with one-second collection, visible charts and
Connections traffic enabled. Preserve readings and responsiveness, add no sampling
gaps, and keep peak resident memory within 5% of baseline.

Status: achieved. Independent raw-data audit of the fully warmed baseline and
candidate 7 confirms 27.2% lower whole-app CPU and 24.5% lower peak sampled RSS.

| Measured result | Original baseline | Optimized candidate |
| --- | ---: | ---: |
| CPU, percent of one core including collector children | 6.029210% | 4.390596% |
| Peak sampled RSS | 675,086,336 bytes | 509,509,632 bytes |
| Sampling gaps | 0 | 0 |
| Minimum retained resource samples | 1,800 | 1,800 |
| Fresh samples across the measured observations | 1,799 | 1,799 |

Both runs used a 30-minute history warmup followed by a 30-minute measured slice,
one-second collection, visible live charts and Connections traffic. The candidate
passed all 1,061 regression tests with zero failures and one reported skip. Its
maximum one-second UI heartbeat interval was 1.012148 seconds; maximum sample age
was 0.855797 seconds, both within the 2.5-second responsiveness limit.

The final Release build has zero warnings/errors. All 45 rebuilt application
files match the measured frozen candidate, and all 432 recorded source inputs
are unchanged. Profilers ran only in the excluded tail. The app, profiler watcher
and temporary sleep assertion have exited.

Final local evidence is in `artifacts/performance-goal/candidate-7-steady/`:
`acceptance-audit.json`, `completion-requirements-audit.json`,
`completion-source-and-workload-audit.json`, `post-build-binary-parity.json`,
`final-build.log`, full regression logs, raw readings and stack traces.
`baseline-steady/independent-baseline-audit.json` records the accepted baseline.

The exploration history below includes earlier runs with five-minute startup
warmup. Those began with only 301 retained resource samples and were superseded
by the fully warmed comparison; they are not the final acceptance evidence.

## Measurement loop

`tools/profile-app.py` freezes the application binaries into a new artifact
directory and creates a marked isolated profile. Acceptance runs now use
`--seconds 3600 --warmup 1800 --measure-seconds 1800`: 30 minutes to fill history,
then 30 measured minutes. The independent audit requires at least 1,799 retained
resource samples throughout measurement, allowing one sample at the boundary.
It never opens the ordinary application profile.
Both profiles use Connections Top 20, a visible 30-minute chart, 1,800-second
retention, traffic on, hardware sensors off and resource-trend persistence on.

Diagnostic readings include parent CPU, waited-child CPU via Darwin `getrusage`,
resident/managed memory, cumulative sample/gap counts and latest-sample age.
External process-tree observations account for live descendants and their RSS.
A temporary `caffeinate` assertion prevents idle/display sleep until each owned
application exits. The comparison checks matching settings, duration, CPU, peak
memory, traffic availability, visible panels, sampling gaps and UI timer delays.
The candidate's frozen full regression suite must pass during warmup, before its
measured window starts. A regression run extending beyond warmup aborts the GUI
measurement rather than contaminating it.

These are sequential runs on a working Mac, not a controlled hardware lab.
Process-census ranges and complete raw observations are retained to assess drift.
Native and managed stack sampling is confined to warmup or an explicitly excluded
diagnostic tail; no measured window includes an attached profiler. The native-interface benchmark is supporting
evidence and does not establish the whole-app target.

## Candidate 1

The managed trace showed repeated network-interface discovery inside native
collection. The new reader takes one fresh Darwin routing snapshot with 64-bit
byte counters, using one socket for media queries. It preserves link status,
Wi-Fi/tunnel classification, exact interface selection, failover and unavailable
values, and falls back to the original managed reader on failure. Native parity
checks caught and corrected GIF/STF and bridge link-type differences. The bridge
compiles cleanly for arm64 and x86_64 with warnings treated as errors.

The implementation follows the existing [.NET BSD interface semantics](https://raw.githubusercontent.com/dotnet/runtime/v10.0.0/src/libraries/System.Net.NetworkInformation/src/System/Net/NetworkInformation/BsdNetworkInterface.cs)
and uses the same counter and link-state sources as [.NET's native statistics reader](https://raw.githubusercontent.com/dotnet/runtime/v10.0.0/src/native/libs/System.Native/pal_networkstatistics.c).

The paired burst collector benchmark observed 422/424 readable processes:

| Per capture | Baseline | First native candidate |
| --- | ---: | ---: |
| Median elapsed | 11.72 ms | 7.97 ms |
| CPU time | 12.13 ms | 8.93 ms |
| Allocated bytes | 1,742,163 | 1,263,322 |

Connections now reconciles displayed rows by their executable key and updates
bindings without resetting the item source or recreating unchanged row controls.
Presentation copies discard binding subscriptions; open context menus retain a
copy of the observation at which they opened. Tests verify updated text, retained
controls/selection and recovery after an unavailable observation.

All 50 focused network, traffic, row-reuse and action checks passed. Full-suite
discovery from the frozen test directory also succeeded. Full regression results
and sustained CPU/memory acceptance are still pending.

Local ignored evidence and running state:

- `artifacts/performance-goal/baseline/`: frozen baseline, profile, manifest and process-tree progress.
- `artifacts/performance-goal/candidate-1/`: frozen candidate and tests; waits for baseline summary before launch.
- `artifacts/performance-goal/baseline-run.log` and `candidate-1-run.log`.
- `artifacts/performance-goal/candidate-tests.log`: 50 passing focused checks.
- `artifacts/performance-goal/baseline-managed.nettrace` and corresponding Speedscope/native stack files.
- Each run writes `summary.json`; the candidate also writes `comparison.json` and `test-exit.json`.

Continue by checking those files and the owned process IDs in the respective
`pid` / `controller-pid` files. Do not mark the goal complete on microbenchmarks or
on a pending run. If any criterion fails, use the measured difference to choose
the next change and repeat the matched profile.

After both runs finish, independently audit the raw observations rather than
relying only on the queued runner's initial comparison:

```sh
python3 tools/verify-app-performance.py artifacts/performance-goal/baseline artifacts/performance-goal/candidate-2
```

This writes `candidate-2/acceptance-audit.json` and additionally checks actual
one-second sampling cadence (sample-count delta against elapsed time), complete
helper accounting and broad full-suite evidence. Six verifier tests pass,
including rejection of CPU savings from fewer samples, missing helper CPU,
excess memory, introduced gaps and focused tests substituted for the full suite.

## Refined queued candidate

Candidate 2 supersedes candidate 1 before its GUI launch. The earlier waiting
controller was stopped only after its replacement had been frozen; the baseline
was left running. Candidate 2 adds a chart change that constructs only the fill
or trace geometry requested by each drawing pass. Previously both paths were
built even when one was unused. All 31 focused chart/I/O checks pass, and all
12 deterministic Light/Dark chart images are byte-for-byte identical.

An opt-in 1,800-sample, five-resource drawing benchmark measured Small multiples
at 0.433 to 0.299 ms and Focus at 0.576 to 0.448 ms per drawing. Overlay remained
effectively unchanged (0.691 to 0.674 ms). These measure drawing construction,
not whole-app CPU or GPU rasterization. Enable the benchmark by setting
`MACMON_CHART_BENCHMARK_OUTPUT` and selecting `ChartPerformanceTests`.

An additional paired collector run with traffic enabled, outside the execution
sandbox, observed 425/424 processes: CPU time changed from 14.58 to 11.00 ms per
capture, elapsed medians from 13.91 to 10.30 ms, and allocation from 1,830,078 to
1,319,306 bytes. All 50 native traffic polls were available in both runs. The
earlier sandboxed traffic burst had 50 unavailable polls and is not accepted as
traffic-performance evidence.

The current queued controller and frozen full-suite binaries are under
`artifacts/performance-goal/candidate-2/`; its run log is `candidate-2-run.log`.
After completion, use `candidate-2` in the independent audit command above.
The sustained target remains unproven until that run and its full suite finish.

## Initial baseline with five-minute warmup

The baseline exited normally after its five-minute warmup and 1,800.097 measured
seconds. Independent recomputation from raw readings confirms 1,800 fresh samples,
zero gaps, traffic available throughout and the required panels visible throughout.
Parent CPU was 97,670.697 ms; waited-child and live-child CPU deltas were zero.
Average whole-app CPU was 5.425858% of one core and peak resident memory was
612,958,208 bytes. The maximum UI timer interval was 1.001325 seconds; maximum
observed sample age was 0.149096 seconds.

Candidate 2 therefore needs CPU at or below 4.069394% of one core and peak RSS at
or below 643,606,118 bytes, together with the original cadence, continuity, traffic,
visibility, responsiveness and regression requirements. Candidate 2's frozen full
suite passed 1,035 tests with zero failures and one reported skip in 2m48s, before
its measured window began. The measured window is now running. Current run IDs and thresholds are in
`artifacts/performance-goal/active-run.json`; baseline raw audit is
`baseline/independent-baseline-audit.json`.

## Prepared metadata-retention follow-up

Candidate 3 is frozen under `artifacts/performance-goal/candidate-3/` and waits
for candidate 2 to finish. It additionally shares unchanged process name/path
strings across observations of the same verified lifetime. Every observation
still performs fresh task, executable-path and final identity reads; changed
names/paths are published immediately. The metadata map is replaced on every
census and cleared on enumeration failure/disposal, so exited, denied, reused and
unverified lifetimes cannot accumulate in the cache. Historical observations
remain immutable.

All 43 focused process, GPU, frame-source, usage and new metadata-retention checks
pass. The new checks verify both reference sharing and continued fresh counters,
case-sensitive path/name changes, PID reuse, failed verification and eviction.
This is a prepared follow-up, not a sustained result. Candidate 2's running
binary is untouched. Candidate 3 uses the same accepted baseline and settings;
its controller only starts the next GUI after candidate 2 publishes its summary.

## Candidate 2 sustained result and next run

Independent audit of candidate 2 found 4.796318% of one core, compared with the
baseline's 5.425858%: an 11.6026% reduction. Peak RSS was 619,708,416 bytes, up
1.1013% and inside the memory limit. Both runs had 1,800 samples, no gaps,
available traffic and the required visible panels across their complete measured
windows. Candidate 2's full suite passed 1,035 tests with zero failures. All audit
checks except the 25% CPU reduction passed. The goal therefore remains active.

The current follow-up is `artifacts/performance-goal/candidate-3-tail/`, with run
log `candidate-3-tail-run.log`. It contains the verified metadata-sharing change
and measures exactly the same 30-minute window after five-minute warmup. It then
stays open for a one-minute diagnostic tail. A marker written by the app after
the measurement ends gates a 15-second managed stack capture, so profiling starts
only outside the acceptance window. The raw audit excludes later profiler CPU,
memory and gaps; all seven audit tests pass, including explicit tail-contamination
rejection. Nineteen diagnostic/metadata/desktop checks also pass.

Candidate 3-tail's frozen full suite passed 1,041 tests, zero failures and one
reported skip in 2m50s, during warmup. A separate 90-second smoke, completed before
the candidate's measured window, verified the app marker at 30.447 seconds and
profiler launch at observer second 45.045. The smoke exited normally and produced
a complete Speedscope trace. The acceptance window excludes all profiler activity.
Audit it against the original accepted baseline after completion, and inspect
`tail-trace-start.json` / `tail-managed.speedscope.json` if another iteration is
needed. Do not use the post-window diagnostic tail as acceptance data.

## Candidate 3 sustained result

Independent audit of candidate 3-tail found 4.750418% of one core, a 12.4485%
reduction from baseline. Peak RSS fell 16.9063% to 509,329,408 bytes. Across
1,799.400 measured seconds there were 1,799 samples, no gaps, available traffic,
visible panels, and normal exit. Maximum UI interval was 1.015962 seconds and
sample age was 0.567793 seconds. Its frozen full suite passed 1,041 tests with
zero failures and one reported skip. Only the CPU reduction criterion failed;
the goal remains active.

The app marked the end of measurement at 2,100.696 seconds. The controller
started tracing at observer second 2,105.295; the independent audit excludes
that tail. The aged-history trace shows significant native geometry drawing
work. The original native sample confirms Metal is already active. The next
candidate reduces only drawing vertices with a vertical error bound of 0.05
logical pixels, separately within each continuous series segment. Full samples,
tooltips, capture selection, interval gaps and the first/last vertices remain.
Randomized tests independently check every omitted point against the resulting
line; separate checks retain spikes and equal/reversed timestamp edges.

Candidate 4 is frozen in `artifacts/performance-goal/candidate-4-geometry/` and
is running the original workload/settings with full regressions during warmup.
All 21 focused chart/readability/error-bound checks pass. An optional offscreen
Skia rasterization benchmark (six synthetic 1,800-point traces, 2x scale) reduced
10,800 vertices to 2,029 and median draw time from 2.42513 to 1.78249 ms (26.5%).
This includes native rasterization, but is synthetic CPU/offscreen evidence, not
a claim about the sustained Metal workload. The separate DrawingGroup benchmark
showed mixed results, including increased Overlay construction cost; only the
matched whole-app audit can establish the net benefit. All seven independent
audit tests pass. The post-window trace remains excluded from acceptance data.
Candidate 4's frozen full suite passed 1,044 tests with zero failures and one
reported skip in 2m48s, within the five-minute warmup. The full-suite test process
has exited; the measured window will therefore run without test contention.
A separate native-stack watcher is also gated by the same app-written marker.
It records a ten-second `sample` trace and `tail-native-start.json` after the
window ends. This complements managed stacks with native Skia/Metal costs if
another iteration is needed. Neither profiler runs during measurement.

## Candidate 4 sustained result

The independent audit reports 4.467135% of one core (17.6695% below baseline)
and peak RSS 539,525,120 bytes (11.9801% below baseline). All criteria except
the 25% CPU reduction passed: 1,799.399 measured seconds, 1,799 fresh samples,
no gaps, available traffic, visible panels, normal exit, maximum UI interval
1.015908 seconds and maximum sample age 0.699467 seconds. The frozen full suite
passed 1,044 tests with zero failures. CPU remains above the 4.069394% threshold.

The tail marker was written at 2,100.825 seconds. Both managed and native traces
completed successfully after the window. Native stacks confirm substantial
active CPU in Skia path processing on the render thread, rather than attributing
all unmanaged wall time to rendering. Managed geometry drawing still accumulated
218 ms of stack time in the 15-second tail. The geometry change therefore helped,
but has not yet established the full goal. The goal remains active.

## Candidate 5 preparation and measurement

Candidate 5, frozen in `artifacts/performance-goal/candidate-5-quarter-pixel/`,
uses a 0.25 logical-pixel vertical drawing bound. Every raw observation remains
available for readings, selection, captures and export; continuous segments and
their endpoints remain separate. Both the 0.05 and 0.25 bounds pass independent
randomized checks against every original vertex, alongside chart interaction
and readability tests. A synthetic rasterization check reduced 10,800 vertices
to 1,514 at the quarter-pixel bound and median draw time from 2.47524 to 1.557075
ms. This is supporting evidence, not the whole-app acceptance measurement.

The candidate also removes the preliminary descriptor-sizing syscall for each
ordinary process census. A short reply is complete; full buffers are doubled
and retried up to the existing cap, without publishing any prefix. Fresh reads,
ownership verification and socket parsing remain in place. All 28 focused
connection checks passed, including storage reuse, growing censuses, malformed
replies, denied/empty replies and maximum-cap truncation. Apple's
[proc_pidfdlist implementation](https://raw.githubusercontent.com/apple-oss-distributions/xnu/main/bsd/kern/proc_info.c)
copies at most the supplied capacity and reports bytes actually copied, which
supports this retry rule. Six alternating paired collector bursts observed
423–424 processes with 0/50 unavailable native traffic polls in every burst;
median CPU was 12.055 ms before and 11.840 ms after. The small burst gain alone
does not demonstrate the sustained goal.

The diagnostic tail now exports original chart path coordinates after the
measurement marker. A separate 30-second smoke exited normally and exported five
real traces with 150 original vertices. An offscreen replay successfully compared
both drawing bounds against the original paths. This makes later tuning of aged
history reproducible without collecting another workload just to obtain input.
The export and profilers remain outside the acceptance window. Candidate 5's
full suite is running during warmup; audit its completed raw observations against
the original baseline when the matched window ends.
The frozen suite finished within warmup: 1,052 passed, zero failed, one reported
skip, total 1,053 in 2m51s. A native trace watcher is also waiting behind the
measurement marker, alongside the managed tail capture.

## Corrected steady-state acceptance protocol

Inspection of raw states found that all earlier measured windows started with
301 resource samples and reached the configured 1,800 only later. Startup was
warmed, but retained chart work was still growing. Their reported CPU/memory
comparisons are tuning evidence, not final steady-state acceptance. This corrects
the earlier baseline acceptance claim; the original goal and 25% relative target
remain unchanged.

The independent verifier now rejects partly filled charts or missing history
counts. All eight audit checks/tests pass. `baseline-steady/` freezes the exact
original baseline binaries and waits for candidate 5 to exit. It then warms for
1,800 seconds and measures for 1,800 seconds, with the same settings and history
limits. A candidate must use that same fully warmed protocol and pass the full
regression suite before measurement. Compare those two steady-state runs rather
than comparing an aged candidate to the earlier partly empty baseline. Ordinary
Connections memory limits remain enabled in both runs; the audit also reports
connection-history counts and memory-limit observations for context.

Candidate 5's completed tuning window reported 4.002829% of one core, 26.2268%
below the initial baseline, and peak RSS 575,275,008 bytes, 6.1478% lower. It had
1,798 samples across 1,798.561 seconds, no gaps, available traffic, visible panels,
normal exit and 1,052 passing regression tests. UI interval peaked at 2.286347
seconds and sample age at 0.994094 seconds, within the original responsiveness
limits. The updated audit deliberately fails both retained-chart warmup checks,
so this does not complete the steady-state goal.

The real tail export contains 9,000 original vertices. Replaying those paths
showed that the quarter-pixel bound reduced them to 5,941 and offscreen draw time
from 14.29234 to 12.813925 ms. Drawing dense solid traces in clipped 256-pixel
regions reduced it further to 8.58609 ms in the prototype. Neighboring vertices
are retained beyond the full pen miter reach; each region contains every figure
of the series. Dashed, rounded, nonmonotonic and short paths retain the original
single-path drawing. Fill passes and non-Overlay layouts retain their drawing
strategy. The line coordinates are unchanged by region clipping.

Decoded real-image comparison at 2x scale found 6,477 differing pixels out of
1,202,400, with mean channel difference 0.00451/255 and maximum 69/255. These are
small rasterization/antialiasing differences, not byte-identical output. Visual
inspection found the same traces. Production-renderer checks cover bidirectional
stroke coverage, sharp peaks, no bridged gaps, continuous lines across boundaries,
fractional offsets, 1x/2x scales, and exact patterned/rounded/nonmonotonic fallback
pixels. All 39 focused rendering, chart, readability and diagnostic checks pass.

The final production helper replay measured 12.69259 ms for the quarter-pixel
single path and 8.72390 ms for 256-pixel regions, a 31.3% reduction in this
offscreen operation. All twelve existing chart-mode/theme PNGs match candidate
5 byte for byte; dense sliced-path coverage is covered by the additional tests.
Candidate 6 is frozen under `candidate-6-steady/` and waits for `baseline-steady/`
to finish. Every frozen application binary matches the built output, and source
input hashes are saved for the completion audit. Its full suite will run during
its 30-minute warmup. It measures the next 30 minutes, then adds a one-minute
excluded diagnostic tail for path export and managed profiling. Explicit
diagnostic duration now permits 3,660 seconds for this protocol; ordinary app
startup and profiles are unaffected.

Before either candidate launched, the 128-pixel size was selected for more CPU
headroom: production replay measured 7.884085 ms versus 12.69259 ms for the single
path, a 37.9% improvement in this offscreen operation. All 39 focused checks pass
at that size as well. `candidate-7-steady/` is frozen and queued behind the same
running baseline. The candidate 6 controller was stopped only after verifying
that no GUI had started; its `superseded.json` records this. The original baseline
is unchanged, and candidate 7 includes source/binary provenance for the final
completion audit. Its full suite remains scheduled during its own warmup.

## Accepted fully warmed baseline

`baseline-steady/independent-baseline-audit.json` recomputes the result from raw
observations: 1,798.449 measured seconds, 1,799 samples, 1,800 resource samples
retained throughout, no gaps, available traffic, visible panels and normal exit.
Whole-app CPU was 6.029210% of one core, with no live/waited collector children;
peak sampled RSS was 675,086,336 bytes. Maximum UI interval was 1.017631 seconds
and sample age 1.030599 seconds. Traffic owner counts ranged from 41 to 45.
Existing connection-history memory limits remained enabled, with at least 876
connection captures retained. The measured host census ranged from 699 to 709.

The candidate therefore needed at most 4.521908% of one core and peak sampled
RSS at most 708,840,653 bytes, alongside all original quality and regression
requirements and the filled-chart check. Candidate 7 launched only after the
baseline exited and published its result. Its full suite ran during the
30-minute warmup, before its measured window.

Candidate 7's frozen suite completed in 2m46s: 1,061 passed, zero failed, one
reported skip, total 1,062. The test process exited during warmup. The binary and
workload stayed fixed through measurement. The completed candidate passed the
independent audit and every completion requirement.

The working-machine runs had host process ranges of 699–709 and 696–705.
Network traffic lifetime-entry counts were 41–45 and 16–18. These are cumulative
observed executable/lifetime totals, including exited owners, not active flow
counts (`MacTrafficReader.Snapshot` emits `_totals`). Live activity naturally
varied; this is an observed improvement under matched feature settings rather
than a claim of identical traffic bytes or a universal result for every workload.
The same connection-history memory limits remained enabled, and the candidate
retained at least 1,654 connection captures versus the baseline's 876.

The source changes keep fresh native readings and lifetime verification, share
only equal immutable metadata, retry full descriptor buffers without publishing
prefixes, and reduce only chart drawing coordinates with a 0.25 logical-pixel
error bound. Dense solid Overlay traces use 128-pixel clipped regions with full
neighboring miter reach. Patterned/rounded/nonmonotonic paths and other layouts
keep their drawing strategy. Coverage, gap, peak, selection and native-counter
regressions all passed. Existing unrelated workspace edits were preserved.

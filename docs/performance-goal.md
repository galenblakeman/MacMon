# Whole-app performance goal

Reduce steady-state MacMon CPU, including collector children, by at least 25%
in matched 30-minute measurements with one-second collection, visible charts and
Connections traffic enabled. Preserve readings and responsiveness, add no sampling
gaps, and keep peak resident memory within 5% of baseline.

Status: active; the sustained comparison has not completed.

## Measurement loop

`tools/profile-app.py` freezes the application binaries into a new artifact
directory, creates a marked isolated profile and runs five minutes of warmup
followed by 30 measured minutes. It never opens the ordinary application profile.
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
Native and managed stack sampling is confined to baseline warmup; neither measured
window includes an attached profiler. The native-interface benchmark is supporting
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
python3 tools/verify-app-performance.py artifacts/performance-goal/baseline artifacts/performance-goal/candidate-1
```

This writes `candidate-1/acceptance-audit.json` and additionally checks actual
one-second sampling cadence (sample-count delta against elapsed time), complete
helper accounting and broad full-suite evidence. Six verifier tests pass,
including rejection of CPU savings from fewer samples, missing helper CPU,
excess memory, introduced gaps and focused tests substituted for the full suite.

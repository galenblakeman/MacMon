# App performance — December 12, 2026

Release profiling on macOS arm64 with .NET SDK 10.0.401 / runtime 10.0.14
identified repeated work in Jobs row selection and resource gauge peaks.

Jobs now builds and sorts its rows once, then partitions pins and the requested
number of unpinned rows. It still scans the complete ranking to retain pins below
the cutoff. Gauge peaks now scan the retained observations once for all resources,
preserving the newest equal peak, source resets, missing values and window changes.

The presentation benchmark now warms each operation for at least one second and
20 calls before measuring seven batches of 20 refreshes. Its old 20-call warmup
could measure different JIT tiers: the initial Top 20 Jobs comparison appeared
slower despite removing work. Both the longer warmup and a separate comparison
with tiered compilation disabled showed an improvement. Production JIT settings
are unchanged.

## Matched warmup results

Both columns use the updated harness and normal runtime settings. The baseline
temporarily builds the original Jobs and gauge implementations; other working
tree changes are preserved. These are medians per synthetic refresh.

| Operation | Before ms | After ms | Before bytes | After bytes |
| --- | ---: | ---: | ---: | ---: |
| 600 Jobs with process trails | 0.644 | 0.464 | 795,688 | 645,472 |
| Top 20 Jobs with process trails | 0.539 | 0.344 | 404,000 | 233,096 |
| Jobs with unmatched search | 0.155 | 0.096 | 351,240 | 192,560 |
| Gauge peaks, 120 seconds | 0.027 | 0.006 | 2,944 | 2,032 |
| Gauge peaks, 600 seconds | 0.036 | 0.013 | 2,944 | 2,032 |

Top 20 Jobs uses about 36% less time and 42% fewer allocated bytes. Ten-minute
gauge peak calculation uses about 64% less time and 31% fewer allocated bytes.
Unchanged process/Connections paths remain useful controls, rather than claimed
improvements. Background desktop activity and concurrent regression testing can
affect timings. These measurements do not establish whole-app CPU savings.

The native collector baseline observed 406 processes at 11.04 ms median,
11.56 CPU ms and 1,694,188 allocated bytes per capture. Collection was not changed.

## Validation

The Mac regression suite passed 1,030 tests with one skipped in 2m55s. The final
Jobs array materialization refinement also passed all 21 focused Jobs/gauge tests.
A new regression checks independent resource peaks, newest equal-peak timestamps,
and shrinking/re-expanding the selected window. Release builds have zero warnings
and errors; `git diff --check` passes.

An isolated 60-second visible GUI run completed, followed by a 30-second run of
the final production implementation. Both exited normally. The final run recorded
30 visible readings and 30 retained samples, peaking at 390.6 MiB RSS; measured
CPU averaged 12.48% of one core between the first and last readings. This short
run includes startup and other desktop activity, and is a functional profile,
not a comparative CPU/memory or long-duration retention/leak result. Ordinary
application settings were not used by either diagnostic profile.

Local raw evidence (ignored by Git):

- `artifacts/performance-warm-before.txt` and `performance-warm-after.txt`
- `artifacts/performance-jobs-before-no-tier.txt` and `performance-after-no-tier.txt`
- `artifacts/collector-performance-before.txt`
- `artifacts/performance-all-tests.txt` and `performance-final-focused-tests.txt`
- `artifacts/performance/gui-before/` (first optimized GUI smoke, despite its name)
- `artifacts/performance/gui-final/diagnostic-samples.json` and `summary.json`

Reproduce the optimized presentation profile with:

```sh
dotnet build src/MacMon -c Release --no-restore -m:1
dotnet src/MacMon/bin/Release/net10.0/MacMon.dll --presentation-benchmark
```

## Second pass: Connections endpoint grouping

Connections now builds one exact lifetime index and assigns each owner to its
executable group on its first endpoint. Later sockets reuse that group. This
removes the owner `GroupBy`, the intermediate endpoint/owner tuples, repeated
executable-key calculations, and per-group member deduplication. Unavailable
endpoint frames return immediately; traffic-only rows still use the existing
traffic merge. All state is local to one refresh, with no retained cache.

Matched Release runs use the same one-second warmup harness as above:

| Operation (600 owners, 4,800 endpoints) | Before ms | After ms | Before bytes | After bytes |
| --- | ---: | ---: | ---: | ---: |
| All Connections | 0.521 | 0.183 | 862,800 | 349,960 |
| Top 20 | 0.480 | 0.159 | 858,096 | 345,256 |
| Unmatched search | 0.576 | 0.264 | 1,221,000 | 708,160 |
| Traffic rates and Top 20 trails | 1.100 | 0.754 | 1,384,640 | 871,800 |
| 60-second bytes and Top 20 trails | 1.280 | 0.927 | 1,718,128 | 1,205,288 |

The all-row path is about 65% faster with 59% fewer allocated bytes; Top 20 is
about 67% faster with 60% fewer allocated bytes. These are presentation refresh
measurements, not whole-app CPU savings.

All 32 Connections, native connection, traffic integration and table-interaction
checks pass against the final implementation. The new regression verifies that
duplicate owner records preserve the first owner, member/endpoint order is stable,
repeated socket observations remain counted, reused PIDs are excluded, and pins
and partial-coverage flags survive grouping. Existing checks cover exact-path
case sensitivity, missing paths, traffic-only rows and rendered interactions.
`git diff --check` passes. The complete suite result above belongs to the first
pass; this pass reruns the relevant 32 checks.

Raw evidence: `artifacts/performance-pass2-before.txt`,
`artifacts/performance-pass2-final.txt`, and
`artifacts/performance-pass2-final-tests.txt`.

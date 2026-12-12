# CLI performance — December 12, 2026

The tuning loop measures fresh CLI processes, changes the largest avoidable
startup costs, then repeats measurement and behavior checks. The target is at
least a 30% reduction in the median of the seven command medians below. Live
sampling durations and measurement semantics remain unchanged.

## Results

The full-suite median fell from **71.86 ms to 46.85 ms (34.8%)**, meeting the
30% goal. The five startup-only cases improved by 34.0% on the same aggregate.

| Command | Baseline median (ms) | Candidate median (ms) | Reduction |
| --- | ---: | ---: | ---: |
| `--help` | 71.86 | 45.84 | 36.2% |
| `--version` | 58.75 | 36.49 | 37.9% |
| `processes --help` | 73.56 | 46.62 | 36.6% |
| `--language fr --help` | 70.68 | 46.85 | 33.7% |
| `settings show --format json` (disposable missing file) | 69.22 | 56.07 | 19.0% |
| `processes --top 20 --format json` | 1144.63 | 1126.36 | 1.6% |
| `devices --format json` | 1136.94 | 1118.85 | 1.6% |

Live queries remain dominated by sampling, so their smaller gains should not be
described as a 30% improvement. Publish contents grow from 87.4 MiB to 91.9 MiB
(5.1%) because precompiled code accompanies managed IL. Results describe this
local warm-cache benchmark, rather than guaranteeing the same gain on every Mac
or measuring interactive watch throughput.

## Changes

- Load localization catalogs on the first label lookup instead of language
  selection. English help/version and JSON-only commands avoid catalog loading.
- Read the embedded string dictionaries with `JsonDocument`, avoiding serializer
  reflection and metadata initialization on the first localized label lookup.
- Enable ReadyToRun for CLI publishes, reducing startup JIT compilation. Ordinary
  development builds still use their normal managed output.
- Add `tools/profile-cli.py` to compare publishes with bounded subprocesses,
  randomized baseline/candidate ordering, and exact static-output checks.

## Measurement method

Measurements use Apple Silicon, macOS 26.6, and self-contained ARM64 publishes
with .NET 10.0.14. Each case has one discarded warm-up followed by 31 measured
runs per binary. Every run launches a new process; filesystem caches are warm.
Baseline/candidate order is randomized with a fixed seed. Timing includes process
launch, command execution, and shutdown, with stdout/stderr captured.

The baseline uses the original CLI assembly with ReadyToRun disabled. Both
publishes use the same shared managed source inputs and byte-identical native
helpers. The candidate precompiles managed assemblies with ReadyToRun. Baseline
settings queries use a nonexistent file in a disposable directory. No settings
or collection intervals are changed by profiling.

Live processes and devices are checked for successful, current JSON evidence;
their values naturally differ between observations. Other benchmark outputs
must match byte for byte, including exit success. The aggregate is the median
of the seven per-command medians, giving each command equal weight. It is a
representative suite result, not a claim that every command improves by 30%.

Reproduce with two self-contained publish directories:

```sh
python3 tools/profile-cli.py \
  --baseline artifacts/cli-performance/published-baseline-final \
  --candidate artifacts/cli-performance/candidate-document \
  --output artifacts/cli-performance/repeated-results.json \
  --runs 31 --live
```

## Verification

- Zero-warning Release build and 313 passing host tests after the final changes.
- Exact output/exit parity for 18 help and invalid-input cases, covering all ten
  languages, nested commands, invalid languages, and invalid numeric options.
- Successful self-contained ReadyToRun publishes for ARM64 and Intel. Intel
  execution was not measured on physical Intel hardware.
- ARM64 apphost ad-hoc signature verification passes.
- Four pinned shared package archives and all 14 consuming build outputs match
  provenance and lock files.

Raw samples, input hashes, and validation logs are retained under
`artifacts/cli-performance/`: `final-results.json`, `final-publish-inputs.json`,
`final-host-tests.log`, `final-output-parity.log`, and `final-x64-publish.log`.

# Performance tests layout parity goal

Status: complete, December 14, 2026. All three requested passes are implemented, reviewed and tested. Reference: local WinMon performance-test XAML and resources, not a live Windows run. Hardware/manual acceptance limits remain explicit below.

1. Shell: exact navigation/action vectors, full test labels, separate state subtitles, heading/footer hierarchy and responsive sizing.
2. Pages: CPU/GPU configuration/preview/telemetry table, Memory median table, Disk controls/result band/pass chart, Network provider/server/consent/result band/chart.
3. Previews: actual logical-CPU activity and sampled completed Metal workload output, bounded transport and rendering; no fabricated animation or inference from aggregate utilization.

Preserve one active isolated worker, Stop ownership, immutable partial/completed reports, measurement units/timing, network consent, disk cleanup and unrelated work. Review idle/running/stopped/completed states in Light/Dark and minimum-size/translated layouts. Record native/platform limits honestly. No live Internet test is needed for layout acceptance.

## Progress

- Goal created December 14, 2026. Shell implementation started. Tests and native acceptance remain pending.

## First implementation and review

- Added WinMon's exact four navigation vectors to the semantic icon catalog, full test labels and separate state subtitles; action icons use the existing Copy/Start/Stop catalog. Default shell is 1120 × 704 with 210px sidebar, fixed heading and footer; the 680 × 520 responsive route remains.
- CPU/GPU now has configuration next to preview, segmented modes, advanced GPU/temperature expanders and a telemetry table. Memory uses a Measurement/Median table. Disk/Network use result bands and named chart frames. Network provider/server share a row and policy links sit below unchecked consent. Method/environment/report details are expandable.
- Added actual per-logical-processor tick deltas and CPU activity tiles. Metal preview samples completed output: geometry reads back the rendered target; Shader/Texture show scalar results in false color. Shader convergence can produce a uniform field; no synthetic animation is substituted. Preview sampling occurs outside counted batches and GPU execution counters, while overall wall-time throughput includes preview overhead.
- Preview transport is 96 × 64 RGBA at no more than 4 Hz, in existing bounded JSON updates. Only the latest frame reaches UI state; image/core preview data is stripped from retained/copied report history. Reader buffering preserves packet bounds without per-character asynchronous I/O. Pipe serialization avoids base64 escape expansion.
- Initial focused checks passed (42 including explicit idle renders) and localization audit passed with 1550 catalog keys. Subsequent state/transport checks and final verification are still pending.
- Native acceptance caught geometry sample-edge aliasing that made real output look black. Sampling centers fixed it; CPU core counters, all GPU preview phases and a 30-second Automatic run subsequently passed. Sensor threshold and disk forced-exit/denied-unlink cleanup checks also passed. Evidence: ignored `artifacts/performance-tests/parity-native/`. A later wire-serialization improvement still needs final-candidate native verification.
- Reviewed initial headless default Dark CPU/Memory and Light Network renders, then moved metadata into Details, aligned provider/server and removed empty section gaps. These are headless layout evidence, not physical GUI or VoiceOver acceptance.

## Native review and final-candidate delta

- Native Dark review of the packaged candidate confirmed exact sidebar/action vectors, full labels and separate run states; segmented modes and expanders; real Shader/Texture pixels and geometry readback during Automatic; actual ten-processor activity tiles; CPU/GPU telemetry table; Memory running Latest pass versus completed Median/latency; Disk completed result band/pass chart; Network provider/server/disclosure/unchecked consent/inline policy links.
- Navigation to Memory during a CPU/GPU run kept the named CPU/GPU Stop control. Native resize to a 680 × 520 client showed the page selector and actions below status. One Command-Q with an active CPU preview retired both the GUI and worker; `parity-ui-retirement.json` records zero remaining performance workers. No live Internet test or consent acceptance occurred.
- The isolated native profile recorded 137 rows, zero sample gaps, maximum collector interval 1.001429917 s, maximum UI heartbeat interval 1.0044041 s and maximum sample age 0.8582484 s. This demonstrates responsiveness during the review, not a matched CPU-overhead improvement.
- Gallery review caught Start/Stop icon lag; setting the semantic icon before updating the caption fixed it. A regression inspects the rendered path after both transitions. Memory pass labels now start at Pass 1. The enlarged German/French/Russian/Japanese active-footer cases fit at minimum size.
- Frozen full verification uses `parity-frozen-source.json` (561 inputs). Native review then identified a folder caption that bypassed its icon template. The first delta was the folder button's string caption and a rendered-folder-icon assertion in the existing UI regression. Final presentation review below also aligned Disk free space and localized its label. `parity-final-delta.json` inventories the complete presentation/catalog delta; no workload/transport/native source changed after the freeze. All 48 focused checks, including explicit idle/outcome-state galleries, pass after these corrections (`layout-final-focused.log`).

## Final presentation review

- Light/colorblind/Fahrenheit native review confirmed full Geometry render output, GPU-only telemetry and optional GPU temperature field in °F, the corrected folder icon and named Stop while viewing Disk. Changing file size and passes refreshed planned transfer totals (2 GiB × 5 → 10 GiB read and written). The review app then quit normally.
- The last source comparison moved free space into Disk's folder/free-space/file-size/passes control row, as proposed for parity; volume/filesystem and transfer totals remain beneath it. This changes presentation and catalogs only. All 48 focused checks pass again; the localization audit now reports 1,552 catalog keys and zero errors. Workload/transport/native source remains the frozen candidate.
- Full verification of the frozen core passed: 1,142 Mac tests, zero failures, two reported skips; 313 host tests, zero failures; 37 tooling tests, all passed. The two explicit rendering methods were separately executed successfully in the 48-check gallery run. Shared-package provenance, native syntax/startup checks and localization gates passed. The existing StartupInventory deprecated-API warning remains. The signature-mismatch text in tooling output is expected rejection-test evidence; the suite ends OK.
- Final packaged workload acceptance passed CPU core previews, all three GPU pixel previews plus Automatic, sensor threshold, Memory, Disk, EOF/lease/duplicate-worker rejection, denied unlink and forced cleanup. `parity-final-worker/` records those checks before the last presentation-only alignment. The aligned package subsequently passed normal packaging smokes and native wide/minimum-size Disk review, including actual free space and the folder icon. The native 30-second phase run and Intel native cross-compilation are in `parity-native/` and `parity-x64-native.log`.

## Completion audit

| Pass | Delivered and reviewed |
| --- | --- |
| 1 — shell | Exact four vector navigation icons and action vectors, full matching labels, independent state subtitles, fixed heading/footer, active Stop ownership, 1120 × 704 default / 680 × 520 responsive route; native Dark/Light and translated enlarged-text checks |
| 2 — page sections | CPU/GPU configuration/preview/telemetry table and expanders; Memory median table and pass chart; Disk aligned four-field row, result band and pass chart; Network provider/server/disclosure/consent/policies/result band; idle/running/stopped/completed gallery and native local workload results |
| 3 — previews | Real per-processor counters and completed Metal output, bounded four-Hz pixels / one-Hz cores, unavailable handling, no preview image history, correct phase work units, native all-phase/Automatic acceptance and live CPU/GPU preview review |

The final development bundle and archive are under ignored
`artifacts/performance-tests/parity-package/osx-arm64/`. Full regression evidence
is `parity-verification.log`; the final presentation delta is covered by all 48
focused tests and `layout-final-localization.log` (1,552 keys, zero errors). Final
source hashes are recorded in `parity-final-source.json`. `git diff --check` passes.
No commit, release publication or ordinary-profile preference change was performed.

## Acceptance limits

WinMon parity was reviewed against local XAML/resources, without executing a Windows dialog for pixel comparison. MacMon keeps system fonts/native controls and its palettes, and retains its smaller responsive layout. Metal compute previews are actual scalar results shown in false color, rather than WinMon's Direct3D scene; shader convergence can yield a uniform field. Geometry shows actual completed render-target pixels. These differences are intentional method/platform adaptations, not synthetic placeholder previews.

Native execution and GUI review used Apple M2 Pro on macOS 26.6.2. The bridge cross-compiles for x86_64, but physical Intel/macOS 15, removable/eGPU disconnect, forced real sleep/wake and VoiceOver speech are not certified by this run. Native accessibility labels/roles/help and polite status announcements were inspected; deterministic failure guards and translated layouts were tested. No Internet provider terms were accepted and no live network test was run; network result-state layouts use clearly synthetic UI fixtures and protocol mocks. The package is an ad-hoc development build, not a notarized release.

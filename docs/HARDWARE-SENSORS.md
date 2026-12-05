# Hardware temperature and fan monitoring

December 5, 2026. Implements the WinMon-style opt-in sensor workflow in MacMon.
WinMon reference: 5.8.3, commit `ba9e9a3e6558bada2e53f581d100d552a52113b3`,
especially `SENSORS-SETTINGS.md`, `TEMPERATURE-HISTORY.md` and the shared sensor models.

## User behavior

Preferences → Hardware sensors contains Enable hardware sensor monitoring, actual
provider status, Retry detection, and Celsius/Fahrenheit. Save applies the draft;
Cancel does not start or stop acquisition. A failed detection leaves the enabled
preference intact. Retry is available while monitoring is enabled. Startup with
monitoring off does not create a helper process or open AppleSMC.

The existing full and Compact CPU/GPU gauge subtitles gain supported temperatures.
Other subtitle measurements remain visible when temperature is unavailable. CPU
resource details list named system fans, valid zero RPM, confirmed fanless inventory
or unavailable fan coverage. Temperature details preserve sensor meaning, source,
observation time and the last ten minutes' peak for a continuous sensor identity.
Fan labels do not imply that a chassis fan belongs exclusively to the CPU or GPU.

The Temperatures chart appears while monitoring is enabled. It uses one Celsius
geometry axis, optional Fahrenheit display labels, resource-colored series, and the
existing timeline/navigation/selection controls. Memory and Network controls are
hidden in this mode. Focus CPU/GPU gains a solid temperature trace and a labeled
right axis automatically. Enabling preserves the current chart and time range;
disabling returns from Temperatures to the last standard chart and preserves the
temperature chart configuration. Missing observations, interval gaps and acquisition
identity changes break traces. An empty visible range has an explicit message.

The temperature axis pads observed bounds by 3 °C and rounds outward to 10 °C.
It expands immediately and contracts by at most 10 °C per edge every five seconds
of sample time. Range or sensor selection changes refit immediately. Display unit
changes preserve Celsius geometry.

## Acquisition boundary

`MacFrameSource` owns an injectable `IMacSensorReader`. `MacSensorReader` owns one
asynchronous worker and launches the bundled `MacMonSensorHelper` with the current
user's permissions. There is no installer, launch daemon, driver, privilege prompt,
hardware configuration operation or fan control. Signing covers the helper as
nested Mach-O code in the application bundle.

The native helper opens AppleSMC and accepts only the fixed `read` command over
its inherited standard-input pipe. Every response is one bounded JSON line. It
reads supported SMC scalar encodings and validates acquisition before publishing.
Fan names come from readable SMC descriptors, with numbered fallback labels.
No untrusted key, path, command or write operation crosses this interface.

Reads run serially every two seconds. The sampler consumes the latest immutable
snapshot without waiting on sensor I/O. A response has an 8 KiB limit and a
five-second deadline. Exceptions/timeouts clear readings and retry after thirty
seconds. Disable, retry and dispose invalidate the previous generation immediately;
replacement workers await the previous helper's teardown. EOF releases native
connections, and a timed-out helper is terminated independently of the monitor.

Freshness checks both Stopwatch age and wall-clock age; future or five-second-old
observations are unavailable. A wall-clock discontinuity between passes restarts
the helper with a new generation, including sleep where the monotonic clock pauses.
A response crossing a five-second acquisition gap is rejected. Unchanged but
successfully reacquired values remain current. A failed individual acquisition is
null and does not refresh an old cached temperature.

## Sensor meanings and coverage

The initial provider reads a characterized CPU package key when available, an Intel
CPU diode fallback, or a fixed group of CPU core temperature sensors on Apple M1–M4.
The latter is explicitly labeled **CPU core sensors average**. Integrated Apple GPU
groups are labeled **GPU sensors average**. Known group mappings were checked against
the primary [Stats sensor catalog](https://github.com/exelban/stats/blob/master/Modules/Sensors/values.swift)
and [reader implementation](https://github.com/exelban/stats/blob/master/Modules/Sensors/readers.swift).
These are factual sensor mappings, not an added runtime dependency. No arbitrary
temperature key is relabeled as a package, hotspot, disk or GPU sensor.

Each group's readable membership is fixed at discovery. A subsequent failed member
invalidates that pass's group average instead of silently changing its meaning.
Unknown chip generations can still expose supported fan readings. GPU temperatures
are published only with the sampled integrated adapter identity; generic Intel or
discrete GPU SMC temperatures are not assigned to an unrelated adapter.

Supported temperature values are finite 1–150 °C; fan values are finite 0–100,000 RPM.
These are input-validation bounds, not safe operating limits. Fan inventory is
bounded to sixteen channels. Unsupported encodings and inaccessible sensors remain
unavailable. Selected physical NVMe disk temperatures use the independent native SMART provider
described below; aggregate and unsupported disk readings remain empty. No temperature-based
health warning or process attribution is inferred.

## Data and compatibility

Reuse MonCore's CPU temperature, GPU thermal and hardware-fan records. The portable
5.8.3-macos.10 patch adds optional GPU acquisition generation, sensor ID and source,
including validation and identity-aware thermal continuity. Windows driver readings
without this metadata retain their existing adapter identity. CPU already includes
generation and sensor identity.

Mac restart history format 6 adds a bounded thermal payload (maximum 64 KiB/sample)
and reads formats 1–5 with sensors unavailable. Empty thermal payloads use a zero
length. Fan readings remain session-only in restart history. Existing incident
JSON retains historical sensor observations and metadata; it never reconnects a
live helper or restores acquisition clocks. Thermal trends use existing minute
maximum/minimum/coverage semantics and invalidate mixed-source buckets. Historical
inspection remains available while live sensor monitoring is off.

Resource CSV preserves all existing columns and appends four absolute Celsius
fields and CPU/GPU sensor/source/generation metadata. Gaps and unavailable readings
remain empty. Appending operates on CSV record boundaries, preserving quoted commas,
quotes and multiline fields. Destination replacement remains atomic.

## Verification and limits

- Portable MonCore suite: 1,614 passed, including the new GPU identity regression.
- MacMon regression suite: 763 passed, one gallery skip, including helper timeout,
  retry and teardown, validation/freshness/zero RPM, Preferences staging and chart
  fallback, history/incident/trend/CSV round trips and Celsius/Fahrenheit rendering.
- Localization: all ten catalogs, no missing source keys or placeholder mismatches.
- Release tools: fifteen tests passed.
- Native M2 Pro: live CPU/GPU sensor averages and one fan verified through the
  bundled helper, repeated fresh snapshots and disable invalidation. Access denied
  is correctly reported under the restricted sandbox.
- arm64 and x86_64 helper compilation/ABI checks pass. The x86_64 helper also reads
  these sensors under Rosetta. This is not physical Intel acceptance.
- An isolated arm64 ad-hoc-signed app package includes the helper and passes its
  packaged sensor smoke and existing packaging smokes.

One paired native collector run, while regression work was active: sensors off
9.78 ms median / 10.22 ms CPU per capture; sensors on 9.81 ms / 10.25 ms.
Process inventories differed slightly (325 vs 321), so this is a sanity check,
not a controlled whole-app performance claim. Fifty direct helper passes measured
6.05 ms median response time, approximately 0.66 ms CPU/pass including startup,
and 5.87 MB peak RSS. Normal acquisition cadence is one pass every two seconds.

Logs, render captures and the isolated package live under ignored `artifacts/`:
`sensors-core-build.log`, `sensors-verification.log`, `sensors-native-smoke.log`,
`sensor-renders/` and `sensors-package/`.

Physical fanless, Intel and additional Apple-chip acceptance remains outstanding.
Sensor accuracy and meaning should be compared with an independent trusted monitor
on each new model. This implementation does not assert support based solely on
an architecture build or translate a permission failure into a zero reading.

## Departures from WinMon

MacMon uses an ordinary-user bundled helper instead of Windows service/driver
installation. It expires readings after five seconds and clears failed individual
passes immediately; it does not copy WinMon's longer CPU display-hold policy.
Fans live in resource details and session samples; there is no separate fan gauge
or RPM chart. Temperature thresholds and thermal capture rules were not added.


## Selected physical NVMe disk temperatures

Disk temperature acquisition now uses the Apple SDK interface in
`IOKit/storage/nvme/NVMeSMARTLibExternal.h`, independently of AppleSMC. The initial
native acceptance target is the M2 Pro Mac mini's APPLE SSD AP0512Z. Supported
native NVMe devices are discovered by capability and selected whole-media identity;
SATA, USB bridges without native NVMe SMART support, images and ambiguous mappings
remain unavailable. Apple supplies the interface header but documentation and
hardware/OS coverage remain limited. No generic SMC proximity temperature is
substituted for a drive's composite temperature.

When no disk selection has been saved, MacMon defaults to the single recognized
Apple SSD once disk discovery completes, falling back to the aggregate when no
unambiguous Apple SSD is found. Saved selections, including the aggregate, remain
unchanged.

Enable Hardware sensors and choose a physical primary or secondary disk under
Monitored devices. Aggregate All block-storage drivers has no single temperature
and never borrows the internal SSD reading. Disk gauge subtitles, solid 1 DIP
Disk Focus overlays, the dedicated Temperatures chart, details, incidents, minute
trends and CSV use the same validated sampled Celsius. Details identify SSD
composite temperature, NVMe SMART source and actual acquisition time. Preference
status distinguishes a missing selection, unsupported provider, denied access and
unavailable/starting/available readings. Units remain a display preference.

`DarwinStorageReader` adds the current storage-driver and whole-media registry IDs
to its persistent physical-disk descriptor. `MacDiskSensorTarget.Resolve` accepts
exactly one current disk for a nonaggregate selection. The native helper then
revalidates the exact driver, its single whole IOMedia child and a unique ancestor
path to the NVMe SMART-capable storage device. It accepts only two numeric registry
IDs and performs SMARTReadData; no raw disk path, arbitrary command, self-test,
unmount, configuration write or privileged service is involved.

`MacDiskSensorReader` starts no helper when disabled or when neither selected disk
resolves. One worker runs at most two disposable helper processes in parallel,
every ten seconds, with five-second request deadlines and 4 KiB response limits.
Disk I/O cannot block the sampler, SMC worker or the other disk's completed result.
A failed pass clears that disk's value. Successful values expire after thirty
seconds against both Stopwatch and wall time; acquisition timestamps are not
advanced by display refresh. Selection changes/disable/retry invalidate immediately,
and cancelled generations cannot publish late responses. Sampling gaps, resets and
sleep start fresh acquisition. Replacements wait for previous helper teardown.

MonCore 5.8.3-macos.12 adds optional primary/secondary physical disk temperature
records with generation, device ID, sensor ID, source and Celsius. The existing
scalars continue to drive display and exports; validation requires metadata/scalar
agreement. Thermal history JSON and incidents preserve identity, charts break at
identity changes, and trends invalidate mixed-source minutes while showing friendly
disk names. Scalar-only older observations retain their legacy disk-name identity.
The existing bounded Mac history format 6 remains compatible through optional JSON
fields. CSV preserves its earlier columns and appends per-disk identity/source
metadata. Live helper clocks are never restored from historical files.

Native acceptance observed the internal SSD around 34–36 °C, verified both primary
and secondary selection, and confirmed aggregate, missing-selection and disable
invalidation through the actual sampler. The new focused suite covers identity,
30-second freshness, independent timeout/teardown, staged reconfiguration, history,
incident/trend/CSV round trips and chart rendering. Logs and preview images are
under `artifacts/disk-temperature-research/`. Physical Intel and additional NVMe
models/enclosures still require acceptance; successful Rosetta execution is an ABI
check rather than evidence of physical Intel sensor coverage.

Disk-temperature delivery verification: 1,615 portable tests and 878 MacMon tests
passed (one gallery skip), together with all fifteen release-tool tests, locked
restore, Release build with zero warnings/errors, ten-catalog localization audit,
dual-architecture helper checks and the native smoke suite. The signed arm64
development package under `artifacts/disk-temperature-package/osx-arm64/` includes
the helper and passes selected primary/secondary SSD acquisition and the existing
SMC sensor checks. The x86_64 helper under Rosetta also reads the SSD and rejects
an incorrect media registry ID. Disk Focus screenshots were inspected in both
units; temperature and read/write legends occupy separate rows.

A paired collector sanity run during regression work measured 13.16 ms median
with disk monitoring off and 12.84 ms on (360/361 observed processes). This is
within environmental noise, not evidence of an improvement or a controlled
whole-app comparison. Twenty-five separate SMART helper invocations measured
6.06 ms median including process startup, about 4.49 ms CPU per invocation and
6.90 MB peak helper RSS. Normal polling is once per ten seconds. Measurements
and final test/build/package logs are under `artifacts/disk-temperature-research/`.

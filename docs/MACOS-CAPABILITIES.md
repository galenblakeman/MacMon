# Native macOS capability decisions

Re-reviewed December 4, 2026 against WinMon 5.8.3 commit
`ba9e9a3e6558bada2e53f581d100d552a52113b3`, macOS 26.6.2 arm64 and the
installed macOS 26.5 SDK. The original review used WinMon 4.0.6. These decisions describe this release's capabilities;
"unavailable" is not a claim that no future privileged or cooperative collector
could implement the feature. No debugger entitlement, privileged helper, process
injection or additional privacy authorization is introduced.

| WinMon feature | MacMon behavior and decision | Evidence / remaining boundary |
| --- | --- | --- |
| Per-process private committed bytes | Resident bytes remain the table/history metric. Properties additionally report **current physical footprint**, where libproc permits it. Footprint is macOS accounting and is never copied into `PrivateBytes`. | SDK `sys/resource.h`: `rusage_info_v2.ri_phys_footprint`; libproc `proc_pid_rusage(RUSAGE_INFO_V2)`. Native smoke checks positive self footprint and lifetime rejection. Windows commit and macOS footprint have different accounting rules. |
| Handles | Properties report **current open files** from bounded libproc descriptor enumeration. No Windows handle column or sum is invented. | SDK `sys/proc_info.h`: `PROC_PIDLISTFDS` / `proc_fdinfo`. Count is returned records across all descriptor types, capped at 32,768 and four retries; unavailable or capped lists remain unknown. `pbi_nfiles` is deliberately excluded: [XNU fill_proc_bsdinfo](https://github.com/apple-oss-distributions/xnu/blob/main/bsd/kern/proc_info.c) copies allocated `fd_nfiles` capacity, not the open descriptor count. Mach ports and task rights are not included. |
| Priority classes | Properties report **current Unix nice value**, read only. Changing priority is unavailable in this release. | SDK `proc_bsdinfo.pbi_nice`; [Apple getpriority/setpriority manual](https://developer.apple.com/library/archive/documentation/System/Conceptual/ManPages_iPhoneOS/man2/getpriority.2.html). Nice changes and thread QoS need distinct semantics; increasing scheduling favor can require privilege, and changes to another UID are restricted. Windows class labels would be misleading. A future native control must revalidate lifetime, explain direction/permissions and confirm the exact action. |
| Per-process GPU utilization / sorting | GPU % follows CPU in the Processes table and sort menu. Readable driver GPU-time deltas are averaged over the ranking window; groups show the busiest member, matching WinMon. | Read-only IOAccelerator client registry properties identify the PID and direct or AppUsage accumulated GPU time. Identities bracket collection; client IDs, counter layouts, resets and gaps govern baselines. Missing counters stay unavailable. Values cover all reporting devices and may exceed 100% with overlapping work. Driver properties are optional; physical Intel/AMD acceptance remains outstanding. |
| GPU Usage accounting | Usage GPU % shows each executable’s share of summed observed process GPU time for the selected session, captured range, day or seven-day period. Missing counters stay unavailable; filters do not change the denominator. | Process GPU-time deltas are accumulated across the executable’s observed lifetimes. Partial observed driver clients do not establish complete device attribution; this is not a share of the device gauge, and no GPU attributed/unattributed device partition is inferred. Older periods without GPU readings show —. |
| Process dumps | Explicitly unavailable in this release. CSV/capture exports remain observations, not memory dumps. | [Apple debugging entitlement](https://developer.apple.com/documentation/bundleresources/entitlements/com.apple.security.cs.debugger): task ports for debugging are subject to debugger and target entitlements. MacMon is not shipped as an authorized debugger. A dump implementation would additionally require an explicitly confirmed destination, private file creation, bounded space and clear disclosure of memory contents. It must not invoke a debugger or change target entitlements silently. |

## Inspection contract

Native resource inspection runs on demand for Properties/Copy in a bounded
background operation, alongside current application registration and bundle
metadata. It reads the selected PID's native info/path, then rechecks BSD start
time and exact case-sensitive executable path. Exit, reuse, malformed lifetime,
foreign lifetime domains and mismatches return unavailable. Independent metric
failures stay null; a readable zero is retained. There is no PID-only cache.

The UI labels the readings **current**, timestamps them, and labels grouped
inspection as the **representative PID**, never a group total. Old selected
observations are not rewritten. No physical-footprint, nice or open-file fields
are inserted into retained MonCore frames or CSV schemas without their own
history contract. Missing native inspection is shown with unavailable values.

`tools/check-endpoint-layout.c` also guards the resource ABI for both arm64 and
x86_64: rusage v2 size 160 / footprint offset 72; BSD open-file/nice offsets
96/116. `--process-details-smoke` runs against the actual executable, checks the
self readings and rejects a changed creation token. Fake-API tests cover exit,
reuse, path mismatch, missing metrics, zero counts and invalid nice values.

## Acceptance still external

Native execution here establishes the arm64/macOS 26 behavior only. x64 ABI checks
and packaging do not prove Intel execution. Intel, macOS 15, physical display
hot-plug, sleep/wake and signed/notarized upgrade acceptance remain the release
gates in DEVELOPMENT.md and RELEASING.md. German, French, Japanese, Korean, Polish, Brazilian Portuguese, Russian and Simplified Chinese have complete
catalogs and headless checks. Targeted native settings/switching and localized
process-property checks are recorded in DEVELOPMENT.md; the 0.28 run completes
the previously pending French/Japanese/Korean property walkthroughs. Direct
native-menu selection remains unverified because the UI tool returns stale
menu targets. All original catalogs now pass enabled-language layout and format
checks, with targeted native settings/properties/switching acceptance. The historical build-61 sustained Jobs-worker run is recorded in PARITY-STATUS.md;
it does not establish acceptance for the migrated 5.8.3 core. Current-package
rollover and remaining manual gates are tracked separately there.


## 5.8.3 capability recheck

Primary-source review on December 4, 2026 reconfirmed the existing boundaries:
Apple’s [Metal counter documentation](https://developer.apple.com/documentation/metal/gpu-counters-and-counter-sample-buffers)
describes buffers sampled during encoded GPU work. It does not establish a general
arbitrary-process utilization collector; that conclusion is this review’s inference.
Apple’s [debugging entitlement documentation](https://developer.apple.com/documentation/bundleresources/entitlements/com.apple.security.cs.debugger)
still conditions task-port access on debugger/target authorization. The application
entitlement file and packaged arm64 entitlement inspection contain only `allow-jit`,
with no debugger entitlement. The [priority manual](https://developer.apple.com/library/archive/documentation/System/Conceptual/ManPages_iPhoneOS/man2/getpriority.2.html)
continues to distinguish native scheduling values and permission constraints.
The [XNU source](https://github.com/apple-oss-distributions/xnu/blob/main/bsd/kern/proc_info.c)
still assigns `pbi_nfiles` from the descriptor-table capacity; bounded descriptor
enumeration remains the implemented open-file reading.

| New target capability | Current macOS contract |
| --- | --- |
| Historical/daily/seven-day Usage | Observed CPU/disk intervals; exact paths; persisted calendar zone; no invented downtime or live running counts in archived periods. Boot epochs isolate lifetime caches. |
| Minute resource trends | Seven days of supported native CPU, resident/system memory, disk activity estimates/throughput, interface throughput and device GPU readings. Independent source/gap coverage is retained. |
| System commit utilization, Windows paging-read rate and per-disk latency | Unavailable in this release. Native pressure/page-ins are not relabeled as Windows commit/paging metrics; throughput/activity estimates do not establish disk latency. These unsupported metrics are excluded from the trend selector. |
| Temperature and fan monitoring | Opt-in bundled user-permission AppleSMC helper. Characterized CPU package/diode or core-sensor average; integrated Apple GPU sensor average; named fan RPM, including valid zero. Missing sensors, denied access and stale readings remain unavailable. Temperatures have dedicated/Focus charts, restart history, incidents, CSV and minute maximum trends. Selected physical NVMe disks expose composite temperature through a separate, read-only SMART helper; the internal Apple SSD is validated. Aggregate, unsupported and stale readings remain unavailable. |
| Latency observations | Explicitly opt-in ICMP through the system route, independent of selected interface. Reply, timeout and unavailable outcomes stay distinct; no probe failure alone establishes a network outage. IPv4/IPv6 loopback validated. |
| Targeted automatic incidents | Exact executable paths or fresh launchd labels; native resident-memory and full-lifetime traffic accounting. Missing/unreadable/shared Job hosts are unavailable. No per-process GPU rule is invented. |
| Custom palettes | Six native resource channels are editable. The interoperable file’s seventh temperature color supplies the solid Focus temperature trace. |

Dual-architecture SDK/collector syntax checks and the native exact-lifetime,
footprint/open-file/nice smokes pass for the current arm64 package and under
Rosetta for x64. Translation is not physical Intel acceptance. Current manual
palette acceptance on the unlocked desktop covers create/edit/rename,
Settings cancellation/save, native import/export, collision naming and malformed-file
recovery. The selected custom ID and colors persisted on shutdown. Relaunch/contrast
and actual status-item selection remain manual acceptance gates. Build 70 adds
native File/View/Tools/Help menus; top-level visibility and the native Export
shortcut were observed, while stale desktop-control targets prevented the full
menu-item click walkthrough.
CLI, MCP and user-facing performance tools remain follow-on work after initial
release as recorded in PARITY-STATUS.md.


### Device selection and process suspension

GPU choices use stable IORegistry paths; manual missing adapters remain unavailable.
Automatic mode picks the busiest readable adapter. Sensor temperature and power are
associated only when the adapter mapping is unambiguous. CPU and per-device GPU fan
preferences select named RPM channels without changing hardware fan settings.

Eligible live individual processes can be suspended with SIGSTOP and resumed with
SIGCONT using their original audit token. MacMon verifies owner and lifetime,
excludes itself, ancestors and protected system paths, and resumes its owned stops
on quit. Cleanup failure keeps the app open. A crash can leave a process stopped;
SIGCONT can also release a stop made by another tool because POSIX stops have no
reference count. Nice remains read-only; affinity and Windows efficiency controls
are not synthesized.

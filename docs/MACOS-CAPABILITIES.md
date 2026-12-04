# Native macOS capability decisions

Reviewed November 10, 2026 against WinMon 4.0.6 commit
`53474689c5bc5edfaa4e6dba858cfc0864dad3e8`, macOS 26.6.2 arm64 and the
installed macOS SDK. These decisions describe this release's capabilities;
"unavailable" is not a claim that no future privileged or cooperative collector
could implement the feature. No debugger entitlement, privileged helper, process
injection or additional privacy authorization is introduced.

| WinMon feature | MacMon behavior and decision | Evidence / remaining boundary |
| --- | --- | --- |
| Per-process private committed bytes | Resident bytes remain the table/history metric. Properties additionally report **current physical footprint**, where libproc permits it. Footprint is macOS accounting and is never copied into `PrivateBytes`. | SDK `sys/resource.h`: `rusage_info_v2.ri_phys_footprint`; libproc `proc_pid_rusage(RUSAGE_INFO_V2)`. Native smoke checks positive self footprint and lifetime rejection. Windows commit and macOS footprint have different accounting rules. |
| Handles | Properties report **current open files** from bounded libproc descriptor enumeration. No Windows handle column or sum is invented. | SDK `sys/proc_info.h`: `PROC_PIDLISTFDS` / `proc_fdinfo`. Count is returned records across all descriptor types, capped at 32,768 and four retries; unavailable or capped lists remain unknown. `pbi_nfiles` is deliberately excluded: [XNU fill_proc_bsdinfo](https://github.com/apple-oss-distributions/xnu/blob/main/bsd/kern/proc_info.c) copies allocated `fd_nfiles` capacity, not the open descriptor count. Mach ports and task rights are not included. |
| Priority classes | Properties report **current Unix nice value**, read only. Changing priority is unavailable in this release. | SDK `proc_bsdinfo.pbi_nice`; [Apple getpriority/setpriority manual](https://developer.apple.com/library/archive/documentation/System/Conceptual/ManPages_iPhoneOS/man2/getpriority.2.html). Nice changes and thread QoS need distinct semantics; increasing scheduling favor can require privilege, and changes to another UID are restricted. Windows class labels would be misleading. A future native control must revalidate lifetime, explain direction/permissions and confirm the exact action. |
| Per-process GPU utilization / sorting | Explicitly unavailable; no zero-filled column or device percentage copied to processes. Device-wide gauge/history remain available where driver counters exist. | [Apple Metal counters](https://developer.apple.com/documentation/metal/gpu-counters-and-counter-sample-buffers) operate on command encoders and counter buffers supplied by the measured Metal application. This is not an arbitrary-PID sampler. IOAccelerator device counters do not establish per-process attribution. No documented general PID utilization source was validated in this audit. |
| GPU Usage accounting | Explicitly unavailable. GPU device history cannot establish executable GPU-seconds or an attributed/unattributed partition. | Depends on trustworthy per-process utilization, a source clock and complete attribution boundaries; the current device-wide source supplies none of those PID relationships. CPU/disk Usage accounting remains independent. |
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
checks, with targeted native settings/properties/switching acceptance. The final
current-build sustained Jobs-worker measurement remains pending in PARITY-STATUS.md.

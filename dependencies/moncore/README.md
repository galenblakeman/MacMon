# MonCore source packages

MacMon consumes **MonCore 6.0.2-macos.2** from WinMon commit
`dea6c2d32eabcd284420380e5224bbfe498e36fb`, based on the pushed reconciliation
commit `8bd7d23833dcf5e4e57a1a745c830c020c0df1e9` plus the Windows executable-name
matching fix discovered on macOS. Shared source and portable tests remain owned
by WinMon. MacMon compiles against the NuGet package, without copied shared source.

The handoff's `6.0.2-macos.1` and host `0.1.0-preview.4-macos.4` package files were
not pushed and were absent from both local feeds and the NuGet cache. These new
versions identify the source builds performed on this Mac; the old versions were
not recreated or overwritten.

```sh
bash tools/bootstrap-shared.sh [WINMON_CHECKOUT]
dotnet restore MacMon.slnx --locked-mode
bash tools/verify.sh --smoke
```

The default checkout is `../WinMon`. Both pinned commits must be present in its
object database. The new core commit must be transferred/pushed before a different
checkout can rebuild it. Bootstrap exports only shared projects, portable tests
and package metadata into ignored temporary directories. It does not modify the
WinMon checkout. It runs 1,624 portable core tests and 39 host tests, then packs
MonCore and all three [host libraries](../headless/README.md) using MacMon's
.NET SDK 10.0.401. Compiler paths and unsigned ZIP metadata are normalized.

Two clean temporary builds produced identical packages. The checked-in
[manifest](../shared-packages.json) records source commits, SHA-256 checksums and
NuGet SHA-512 content hashes. Bootstrap rejects bytes that differ from either the
manifest or an existing package identity. Changed source/build output needs new
package versions, updated manifest entries, direct references and regenerated
locks. Use `dotnet restore MacMon.slnx --force-evaluate` only for that intentional
change; ordinary verification uses locked restore. NuGet source mapping confines
MonCore and MonCore.* to the ignored local feed. Package files are not committed
or published to a remote feed.

## macOS verification (December 6, 2026)

Locked restore and the Release solution build pass with zero warnings or errors.
Full `bash tools/verify.sh --smoke` passes: 987 Mac tests, 192 host tests, 17 Python
checks, 958 source/1,318 catalog keys plus 208 CLI keys with zero localization
errors, dual-architecture native C checks and all ten native smoke commands.
The documentation gallery is explicit; the optional disposable launchd-control
test is skipped without its opt-in. Neither was counted as a passing test.
Swift integration also compiles freshly for arm64 and x64.

Normalized package DLL timestamps initially let MSBuild retain older shared host
assemblies in ordinary build/test outputs. That first full test run was not
accepted as package validation. `Directory.Build.targets` now forces copy-local
for MonCore and MonCore.*. `tools/verify-shared-packages.py` checks the four
archives against this manifest, all consuming lock hashes and all 14 executable/
test DLL copies before tests run. A deliberately staged old host DLL is rejected.
The accepted full rerun is recorded in `artifacts/handoff/verify-final.log`.

The isolated arm64 development app passes strict ad-hoc signatures, ZIP integrity,
archive checksum, bundled .NET 10.0.14 and collector smokes, including exact
139,264-byte send/receive transfers for IPv4 and IPv6, lifetime checks, SSD
temperature and helper lifecycle. Native UI inspection confirms live process/
resource/endpoint data, capture selection, retained history comparison, return to
Live and clean exit. Connections, capture, thermal and network-history renders
were inspected. Ordinary preferences were preserved by isolated profiles.
Source-free published CLI/MCP, real PTY watch and recording smokes also pass.
Published host DLLs and DLL bytes embedded in the single-file app match the
staged packages exactly. Local logs and renders are under `artifacts/handoff/`.

The obsolete portable patch and both legacy bootstrap scripts were removed only
after the corrected full verification passed. Prior build records remain in Git
history; current dependencies require only pinned upstream source plus the
committed executable-name fix.

Windows desktop/Store/UI acceptance and Windows matcher performance were not run
on this Mac; the shared fix documents those remaining checks in WinMon. Intel
Swift/C compilation is not Intel runtime acceptance. The new commits and package
files have not been pushed or published to a remote feed.

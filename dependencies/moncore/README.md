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

Locked restore and the Release solution build pass on macOS with zero warnings
or errors. Full native verification is in progress. The legacy
`portable-network-identity.patch`, `bootstrap-moncore.sh` and
`bootstrap-headless.sh` remain until that verification passes. They describe the
prior 5.8.3 packages and must not be used to generate the current package versions.

Verification also compares each shared DLL in application/test outputs with the
corresponding staged package. Normalized equal timestamps must not let MSBuild
retain a previous package's assembly. `Directory.Build.targets` forces all
MonCore.* references to copy, and `tools/verify-shared-packages.py` rejects stale
copies before tests run.

# MonCore source packages

MacMon consumes **MonCore 6.0.3-macos.4**, built from the background-collection source at
WinMon commit
`131ffc211f2faa59b5c5e8a7e413bf3d4944efae`. The sibling `../WinMon`
checkout used by bootstrap must contain this commit.
Bootstrap exports that exact commit without changing the WinMon checkout.

The three shared host packages use version **0.1.0-preview.4-macos.8**. Their
source remains pinned to WinMon commit `6fec2a16deefb0e7e72975e7cfac23d3e7035158`;
the temporary build replaces the project reference with an exact dependency on
MonCore 6.0.3-macos.4. The new host identities keep the earlier package bytes intact.

```sh
bash tools/bootstrap-shared.sh [WINMON_CHECKOUT]
dotnet restore MacMon.slnx --locked-mode
bash tools/verify.sh --smoke
```

Bootstrap runs the portable MonCore and host tests, packs all four libraries,
normalizes their archives, and checks both existing feed identities and the
[provenance manifest](../shared-packages.json) before staging. `NuGet.Config`
maps MonCore packages only to the ignored `artifacts/local-feed`. Changed bytes
need new package versions and refreshed source commits, hashes, references, and
locks; use `dotnet restore MacMon.slnx --force-evaluate` for that intentional
change. Ordinary restore uses `--locked-mode`.

The December 6 macOS bootstrap could not reproduce the Windows-recorded package
hashes for MonCore 6.0.2 and hosts 0.1.0-preview.4-macos.6 with SDK 10.0.401.
All four archives differed. The original MonCore SHA-256 was
`0ef88eb948aa2cd83e9373f6899cbb07f2e4aee115ee486c815e6f0e54475d01`;
the Mac rebuild produced
`5777bda11f126abc9011e22938476ee86f1b97ea844a4980e7e7029c79ddb4ba`.
The original Windows archives were unavailable for an entry-by-entry comparison;
changing XML line endings alone did not reproduce their hashes. No source change
was needed. New package identities preserve the earlier bytes and hashes rather
than replacing them. Two independent macOS builds of the new identities matched
all four hashes in the manifest. These are macOS-built local artifacts; identical
cross-platform package output has not been established.

Windows verification can cover portable libraries and MacMon's managed tests.
Native Darwin collectors, Swift and Clang compilation, application UI, and Mac
smokes require a macOS host. See
[December 6 native acceptance](../../docs/CLI-MCP.md#native-package-acceptance--december-6-2026)
for the current results.

The background collection update adds resource-only provenance, recent history joins,
and bounded minute checkpoint optimizations. Package hashes were reproduced by two
independent exports/builds on macOS with SDK 10.0.401. `archiveRelease` is null until
these new assets are published; `tools/fetch-shared-packages.py` then clones source
and invokes the same pinned, hash-verified bootstrap for CI. Existing published
identities and their bytes are unchanged.

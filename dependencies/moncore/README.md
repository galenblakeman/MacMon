# MonCore source packages

MacMon consumes stable **MonCore 6.0.2** from WinMon commit
`8d28221dba2604bb7e19e0d5dafcc454ada63736`. The sibling `../WinMon`
checkout used by bootstrap must contain this commit.
Bootstrap exports that exact commit without changing the WinMon checkout.

The three shared host packages use version **0.1.0-preview.4-macos.6**. Their
source remains pinned to WinMon commit `6fec2a16deefb0e7e72975e7cfac23d3e7035158`;
the temporary build replaces the project reference with an exact dependency on
MonCore 6.0.2. The new host identities keep the earlier package bytes intact.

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

Windows verification can cover portable libraries and MacMon's managed tests.
Native Darwin collectors, Swift and Clang compilation, application UI, and Mac
smokes require a macOS host. Previous native results for the old package versions
do not establish acceptance for these packages.

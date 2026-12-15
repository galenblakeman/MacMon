# Canonical MonCore packages

MacMon consumes the four WinMon packages at **6.1.1-shared.2**. The [manifest](../shared-packages.json) records the source commit, SDK, dependency ranges and hashes. Consumers use the original Windows-built archives from artifact commit
`d529177fa9b3d9d2ba5fac3f71a890545bfadaba`, built from source commit
`37d859f77c6311060f4e56adca882ec7a80b1cb9`. The
[Windows handoff](https://github.com/galenblakeman/WinMon/blob/2d4cfec4627552aa48e0359c510549cf720805a0/handoff/shared-moncore/6.1.1-shared.2/README.md)
and [native migration acceptance](../../docs/shared-baseline-2026-12-15.md) record the baseline and consumer checks.

```sh
bash tools/bootstrap-shared.sh
dotnet restore MacMon.slnx --locked-mode
bash tools/verify.sh --smoke
```

Pass a local canonical archive directory to `bootstrap-shared.sh` for offline staging. Bootstrap verifies SHA-256 and NuGet content hashes for the complete set before staging in `artifacts/local-feed`. For an intentional baseline change, update the exact references and manifest, regenerate locks using `dotnet restore MacMon.slnx --force-evaluate`, and recheck locked restore.

Source bootstrap is no longer supported: `bootstrap-shared.sh` only stages canonical
archives, online or from the supplied directory. No local build or archive
normalization runs. Cross-platform reproduction of these Windows artifacts has
not been established. A future source rebuild with differing bytes must receive
a distinct package version; it must never replace a canonical identity.

## Earlier package provenance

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
all four hashes in the manifest at that time. These are macOS-built local artifacts; identical
cross-platform package output has not been established.

Windows verification can cover portable libraries and MacMon's managed tests.
Native Darwin collectors, Swift and Clang compilation, application UI, and Mac
smokes require a macOS host. See
[December 6 native acceptance](../../docs/CLI-MCP.md#native-package-acceptance--december-6-2026)
for the historical results.

The previous pins and hashes remain recorded at MacMon commit `45a4352`.

# Current handoff (December 6, 2026)

MacMon now pins shared host packages 0.1.0-preview.4-macos.4, rebuilt from the pinned WinMon host source against MonCore 6.0.2-macos.1. The bootstrap description below records the prior package and remains for rollback until native macOS tests pass.

## Legacy host packages

# Shared headless, terminal and MCP libraries

MacMon consumes `MonCore.Headless`, `MonCore.Terminal` and `MonCore.Mcp`
`0.1.0-preview.4-macos.2`, source-built from WinMon commit
`6fec2a16deefb0e7e72975e7cfac23d3e7035158` (the completed shared extraction).
Source and portable tests remain owned by WinMon. MacMon references pinned
NuGet packages; it does not compile copied shared source into its hosts.

Run `bash tools/bootstrap-moncore.sh` first, then
`bash tools/bootstrap-headless.sh [WINMON_CHECKOUT]`. The default checkout is
`../WinMon`. The second bootstrap exports only the pinned shared projects,
their portable tests and upstream package metadata into a temporary directory
under ignored artifacts. It builds against MacMon's existing
`MonCore 5.8.3-macos.12`, runs all 39 shared tests on this Mac, packs the three
libraries into `artifacts/local-feed`, and normalizes package metadata.
It never switches or modifies the WinMon checkout. The pinned commit must be
present locally; pull WinMon first if it is missing.

The upstream handoff's `MonCore 3.4.1-macos.4` is not installed into MacMon.
MacMon retains its native identity, traffic, archive, capture and thermal
extensions. Recompiling shared consumers against the current core makes API
compatibility explicit. The distinct package suffix identifies those different
contents; do not overwrite upstream package identities. The `.2` revision also
preserves upstream authorship, repository and MIT license metadata during pack.
The earlier `.1` was a local development build before that metadata was retained.

`NuGet.Config` maps `MonCore` and `MonCore.*` exclusively to the local feed.
The runtime and host project lock files pin the resolved graphs and package
content hashes. Regenerate locks only when intentionally changing dependencies.
Shared package implementation changes require a new package version. The core
and GUI dependency locks are unchanged by this integration.

See [CLI and MCP development](../../docs/CLI-MCP.md) for the readiness review,
host boundaries, supported commands, native verification and remaining work.

# Shared headless, terminal and MCP packages

MacMon consumes `MonCore.Headless`, `MonCore.Terminal` and `MonCore.Mcp`
**0.1.0-preview.4-macos.5**, source-built from WinMon commit
`6fec2a16deefb0e7e72975e7cfac23d3e7035158` against **MonCore 6.0.2-macos.2**.
These retain upstream authorship, repository and MIT license metadata. Host
implementation changes remain owned by WinMon; MacMon references pinned packages.

Run `bash tools/bootstrap-shared.sh [WINMON_CHECKOUT]` once to build the core and
all three hosts. The script tests the 39 shared host cases against the new core,
then normalizes and verifies package bytes before staging them in
`artifacts/local-feed`. The host source is unchanged; its core dependency and
package versions are changed during the temporary export. No upstream package
version is overwritten.

The handoff's `.4` packages were not available locally and were not pushed. The
new `.5` version distinguishes these rebuilt bytes. Both clean rebuilds match
the [provenance manifest](../shared-packages.json), and all consuming project
lock hashes agree with the staged files. See [core bootstrap and provenance](../moncore/README.md)
for SDK, source availability and immutable-version requirements, and
[CLI and MCP development](../../docs/CLI-MCP.md) for native host validation.
Full macOS verification and published arm64 CLI/MCP, real PTY watch and recording
smokes pass against these packages. The legacy bootstrap scripts and patched-core
dependency have been removed. Shared DLL bytes are checked against the staged
archives in all consuming application/test outputs before tests run.

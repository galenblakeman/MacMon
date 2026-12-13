# Shared headless, terminal and MCP packages

MacMon consumes `MonCore.Headless`, `MonCore.Terminal`, and `MonCore.Mcp`
**0.1.0-preview.4-macos.8**, rebuilt from WinMon source commit
`6fec2a16deefb0e7e72975e7cfac23d3e7035158` against **MonCore 6.0.3-macos.4**
from commit `131ffc211f2faa59b5c5e8a7e413bf3d4944efae`.

Run `bash tools/bootstrap-shared.sh [WINMON_CHECKOUT]` to build and test the
packages from pinned source. The [provenance manifest](../shared-packages.json)
records each package's source commit and byte hashes; the bootstrap refuses to
reuse an existing package identity with different bytes. Packages remain in the
ignored local feed and are not published remotely.

The host source is unchanged. Version `.8` identifies the macOS-built bytes and
the dependency on core `6.0.3-macos.4`; earlier `.6` and `.7` identities are preserved. See
[core bootstrap and verification](../moncore/README.md) for lock and platform
requirements.

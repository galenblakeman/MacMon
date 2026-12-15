# Shared headless, terminal and MCP packages

MacMon consumes the three WinMon host packages at **6.1.1-shared.2**. Terminal and MCP require the exact Headless version, which requires the exact MonCore version. Stage the set through the [canonical package bootstrap](../moncore/README.md) using the [verified manifest](../shared-packages.json).

The preceding split-source provenance remains in this file at MacMon commit `45a4352`.

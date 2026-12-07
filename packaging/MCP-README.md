# MacMon MCP server

This self-contained macOS package needs no .NET installation. Choose osx-arm64
for Apple Silicon or osx-x64 for Intel. Extract the entire ZIP into a permanent
folder; keep the executable, libraries and native helpers together.

Configure your MCP client to launch the absolute path to `MacMon.Mcp` with an
empty argument list. For clients supporting the common JSON configuration:

```json
{
  "mcpServers": {
    "macmon": {
      "command": "/absolute/path/to/MacMon.Mcp",
      "args": []
    }
  }
}
```

The client starts and stops the server over stdio. `MacMon.Mcp --help` prints
options and exits. Diagnostics go to stderr; stdout carries MCP protocol data.
Sensors and per-process traffic are opt-in (`--sensors`, `--traffic`).
No GUI application, service, or privileged helper installation is required.

To update, stop the MCP client session, extract the new package into a fresh
folder, and change the command path before reconnecting. MCP has no background
updater. Do not mix files from different versions or architectures.

Documentation: https://github.com/galenblakeman/MacMon/blob/main/docs/CLI-MCP.md

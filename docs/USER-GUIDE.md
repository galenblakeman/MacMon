# MacMon user guides

These guides cover MacMon **6.0.3**. Choose the guide for the way you use MacMon. MacMon requires macOS 15 or later; choose `osx-arm64` for Apple Silicon or `osx-x64` for Intel. All three hosts have separate self-contained packages that include the .NET runtime.

| Product | Start here |
| --- | --- |
| **MacMon App** | [Desktop guide](APP.md): installation, charts, processes, launchd jobs, history, captures, preferences and updates. |
| **MacMon CLI** | [Terminal guide](CLI.md): interactive monitoring, commands, saved settings, recording and CSV exports. |
| **MacMon MCP** | [Agent guide](MCP.md): local server setup, diagnostic questions, available tools and recording privacy. |

All hosts use macOS measurements. CPU is a percentage of machine capacity, process memory is resident memory, and disk activity estimates I/O activity rather than storage capacity used. Missing observations remain unavailable. Each running host collects independently; CLI and MCP can also read saved desktop evidence.

## Choose a workflow

| Task | Desktop | CLI | MCP |
| --- | --- | --- | --- |
| Check a slowdown now | [Processes and resources](APP.md#start-with-a-task) | [`snapshot` and `diagnose`](CLI.md#snapshots-and-scripting) | [`diagnose_system`](MCP.md#start-with-a-symptom) |
| Review startup items | [Startup configuration](APP.md#startup) | Use the desktop Startup tab | Use the desktop Startup tab |
| Keep the next spike | [Automatic captures](APP.md#automatic-captures) | [Record or watch incidents](CLI.md#record-a-spike) | [Record or watch incidents](MCP.md#record-and-watch-incidents) |
| Inspect saved evidence | [History and incidents](APP.md#investigate-and-save-an-incident) | [Investigate and export](CLI.md#investigate-and-export-saved-evidence) | [Choose the evidence](MCP.md#choose-the-evidence) |
| Configure sensors or traffic | [Hardware sensors](APP.md#temperature-and-fan-monitoring) and [Connections](APP.md#inspect-app-connections) | [Devices and opt-in flags](CLI.md#devices-temperatures-and-traffic) | [Server startup flags](MCP.md#set-up-the-server) |

CLI watch offers Processes, Jobs, Connections, Usage and Hardware. Connections combines socket counts with per-app rates and totals; fresh watch settings enable traffic, while saved opt-outs are honored. Use `--traffic false` to disable collection for one launch. MCP traffic requires `--traffic` at startup.

CLI and MCP diagnostics do not control processes or jobs. The desktop offers confirmed actions for eligible live targets. Recording is explicit; saved evidence can include private names and paths, so review it before sharing.

Official packages are Developer ID signed and notarized. Desktop updates use Sparkle, CLI updates download a verified ZIP for extraction, and MCP upgrades replace the complete package after closing its client session. See each guide for installation, verification and troubleshooting.

[Releases](https://github.com/galenblakeman/MacMon/releases) · [Examples](example/README.md) · [Build from source](DEVELOPMENT.md) · [CLI/MCP technical reference](CLI-MCP.md)

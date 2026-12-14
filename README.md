# MacMon

**See what your Mac is doing. Find what's slowing it down.**

MacMon brings CPU, memory, disk, network and GPU activity into one macOS dashboard. Spot a spike, find the busiest processes and launchd jobs, and preserve the evidence for later. Use the desktop app, a keyboard-driven terminal monitor or a local MCP server for agent investigations.

**macOS 15+ · Apple Silicon and Intel builds · Self-contained packages · C# and Avalonia**

[Releases](https://github.com/galenblakeman/MacMon/releases) · [User guides](docs/USER-GUIDE.md) · [Example gallery](docs/example/README.md) · [Developer guide](docs/DEVELOPMENT.md) · [Publishing and updates](docs/RELEASING.md)

![MacMon dashboard with live resource gauges, shared history and individual process rankings](docs/example/example_individual.png)

*Illustrative identities and measurements rendered with MacMon 6.0.3 on December 11, 2026. Images show app content without native macOS window decorations. See the [gallery](docs/example/README.md) for more views and regeneration instructions.*

## Other platforms

[WinMon for Windows](https://github.com/galenblakeman/WinMon) · [LnxMon for Linux](https://github.com/galenblakeman/LnxMon)

## Get started

Download the ZIP for your Mac from [Releases](https://github.com/galenblakeman/MacMon/releases): `osx-arm64` for Apple Silicon or `osx-x64` for Intel. Choose the host you need:

| Host | Install and run | Guide |
| --- | --- | --- |
| **Desktop app** | Extract the app ZIP, move **MacMon.app** to **Applications**, and open it. | [App guide](docs/APP.md) |
| **CLI** | Extract `MacMon.Cli-VERSION-RUNTIME.zip`, keep its directory intact, and run `./MacMon.Cli` in a terminal. | [CLI guide](docs/CLI.md) |
| **MCP server** | Extract `MacMon.Mcp-VERSION-RUNTIME.zip` and configure your agent's stdio client with the absolute path to `MacMon.Mcp`. | [MCP guide](docs/MCP.md) |

Self-contained packages include the .NET runtime. CLI and MCP need neither a separate runtime nor the desktop app. Official packages are Developer ID signed and notarized; MCP packages begin with 6.0.2. Verify portable downloads with the accompanying checksum:

```sh
shasum -a 256 -c MacMon.Mcp-VERSION-osx-arm64.zip.sha256
```

Run this beside the downloaded ZIP and checksum, replacing the version and architecture. CLI and MCP Release publishes bundle managed assemblies into the executable, while native libraries and helpers remain separate. Keep the complete package directory intact.

Monitoring uses your account's permissions without administrator access. Each running host collects independently. The optional **Preferences → Background collection** agent keeps resource history while MacMon is quit and your account remains logged in. It pauses during sleep and stops at logout. Native local validation covers an M2 Pro on macOS 26.6.2; native Apple Silicon and Intel release runners also pass package tests and CLI/MCP smokes. Physical Intel desktop use and macOS 15 execution still need hardware acceptance. See [release evidence](docs/RELEASING.md#portable-mcp-packages).

## Find a slowdown

- **Compare resources at one moment.** Live gauges and Overlay, Small multiples, Heatmap, Logical processors and Focus charts share retained observations. Disk percent estimates I/O activity; Network shows decimal byte rates. Optional supported sensors add CPU, GPU and physical-disk temperatures and named fan speeds.
- **Find the busy app.** Rank individual processes or exact executable groups by CPU, GPU, resident memory, disk I/O or threads. Search, filter app bundles and pin rows above the rankings. Inspect properties or use confirmed process actions on eligible live targets.
- **Review startup configuration.** Startup lists legacy login items and launchd files. Use Login Items settings for modern background items and approval; configuration does not establish that an item is running.
- **Follow launchd jobs.** Inspect loaded jobs in your bootstrap context, verify their direct process readings and optionally include observed workers. Expand worker trees or use confirmed Start, Stop and Restart actions.
- **Investigate network activity.** Connections shows observed endpoints and coverage. Opt in to Process traffic for per-app rates and retained traffic histories; Usage accounts for observed CPU time and disk I/O by executable, with GPU % showing each executable’s share of observed GPU time.
- **Keep a spike.** Open History for before/during/after comparisons, contributors, native events and longer trends. Save an incident, configure an automatic capture rule or export retained CSV evidence. Missing observations remain gaps.

Click a chart to inspect a captured moment. The capture card shows CPU frequency
and temperature beneath CPU usage, used/total memory, GPU temperature and shared
memory, disk read/write rates with latency and temperature, and the network
interface. Readings stay tied to the selected sample; unavailable values show a dash.

Use **Tools → Performance tests…** to run CPU/GPU, memory, sequential disk or Internet speed tests while watching the dashboard. Tests run one at a time in an isolated worker, with Stop always available. GPU workloads use Metal; Internet tests require provider-specific consent. See [performance tests](docs/APP.md#performance-tests) for methods, units and result limits.

The activity tabs are **Processes → Jobs → Connections → Usage → Startup**. Their Top/All row limit and search are shared; sorts and other filters are specific to each view. See the [App guide](docs/APP.md) for measurement definitions, controls and capture workflows.

| Small multiples | Focus: Network |
| --- | --- |
| [![Aligned resource charts](docs/example/example_small_multiples.png)](docs/example/example_small_multiples.png) | [![Network receive and send history](docs/example/example_focus_network.png)](docs/example/example_focus_network.png) |

## Keep the monitor close

Choose **Compact view** (⌘⇧M) for a live resource strip. Its title bar offers **Full view**, **Keep on top** and **More…** for Hardware, Preferences and Export. Escape returns to the dashboard. Full and Compact remember their dimensions separately.

![MacMon Compact view with resource gauges and recent peaks](docs/example/example_compact.png)

Drag the divider below the gauges to reveal live details. Choose themes, palettes, gauge styles and peak windows under **Preferences → Appearance**. Enable supported temperatures and fans under **Hardware sensors**. Menu bar controls, startup view, login registration and an optional global shortcut are configured under General.

Official desktop builds use Sparkle for verified update checks and installation prompts under **Preferences → Updates**. In-app updates preserve bounded history and session Usage. CLI updates download a verified portable ZIP for manual extraction; MCP updates require replacing the complete package and reconnecting. Development packages are ad-hoc signed and have updates disabled.

## Terminal and agent examples

From an extracted CLI directory:

```sh
./MacMon.Cli watch --group --top 20
./MacMon.Cli watch --tab connections
./MacMon.Cli snapshot --format json
./MacMon.Cli diagnose --symptom slow --format json
./MacMon.Cli record --output /tmp/macmon-sample.mmincident --duration 30
./MacMon.Cli incident inspect /tmp/macmon-sample.mmincident --peak --format json
```

Watch has five views: Processes, Jobs, Connections, Usage and Hardware. Connections combines socket counts with per-app traffic rates and totals. Traffic starts enabled for fresh watch settings; press B to toggle it or pass `--traffic false`. Saved opt-outs are honored. Sensors require `--sensors`.

Use a new recording filename in an existing folder. Saved evidence may include private process names and paths; review it before sharing. See the [CLI guide](docs/CLI.md) for keyboard controls, recording, saved preferences and exports.

An MCP client using the common `mcpServers` layout can configure:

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

Ask your agent to “Use MacMon to check why my Mac is slow right now,” or compare two saved incidents. Sensors and per-process traffic require explicit startup flags. Diagnostic tools are read-only; recording tools create local evidence. See the [MCP guide](docs/MCP.md) for setup, tools and privacy limits.

## Build from source

Development requires macOS, Python 3 and the .NET 10 SDK pinned in [global.json](global.json). The build uses SDK 10.0.401 and runtime 10.0.14; install that runtime alongside the SDK if needed.

```sh
bash tools/bootstrap-shared.sh
bash tools/verify.sh --smoke
dotnet run --project src/MacMon -c Release --no-build
```

MacMon pins **MonCore 6.0.2-macos.3** and shared host packages `0.1.0-preview.4-macos.7`. Bootstrap builds pinned sources into the ignored `artifacts/local-feed`; an optional WinMon checkout can be supplied. See [package provenance](dependencies/moncore/README.md) and the [developer guide](docs/DEVELOPMENT.md) for locked restores, tests and native verification.

To create a self-contained local app:

```sh
bash tools/package-app.sh
open artifacts/osx-arm64/MacMon.app
```

Close the running packaged app before rebuilding. Local bundles are ad-hoc signed. See the [release guide](docs/RELEASING.md) for official signing and notarization, the [CLI/MCP reference](docs/CLI-MCP.md) for portable hosts, and the [gallery](docs/example/README.md#regenerate) to regenerate documentation images.

## Measurement limits

CPU is a percentage of machine capacity. Process memory is resident memory; grouped sums can count shared pages repeatedly. The GPU gauge is device-wide. Process GPU % uses observed driver GPU-time deltas across reporting devices, averaged over readable intervals in the five-second ranking window; overlapping work can exceed 100%. Grouped rows show the busiest member. Missing driver counters remain unavailable. Disk percentages estimate I/O activity rather than storage space used. Network rates count observed traffic, not Internet speed. Unsupported counters, missing baselines and wake gaps remain unavailable; short-lived processes may exit between samples.

For detailed definitions, see the [App guide](docs/APP.md#a-few-useful-details), [hardware sensors](docs/HARDWARE-SENSORS.md) and [macOS capability decisions](docs/MACOS-CAPABILITIES.md).

Built with C#, Avalonia and [MonCore from WinMon](https://github.com/galenblakeman/WinMon). Found a problem or have an idea? [Open an issue](https://github.com/galenblakeman/MacMon/issues).

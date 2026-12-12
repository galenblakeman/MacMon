# MacMon screenshot examples

Gallery images were generated December 11, 2026, using MacMon **6.0.3**. They use illustrative process identities, launchd labels, startup configuration and measurements, rendered through the real Avalonia controls. They are UI examples, not performance measurements or evidence of native hardware readings.

These are **app-content renders** from Avalonia's headless Skia renderer. They omit native macOS window decorations and traffic-light buttons. The full dashboard is 1000 × 900 pixels; Compact view is 1000 × 166; Appearance settings is 880 × 720. Generic icons are expected for the illustrative executable paths.

[App guide](../APP.md) · [CLI guide](../CLI.md) · [MCP guide](../MCP.md) · [Return to the main README](../../README.md)

| File | View |
| --- | --- |
| [example_individual.png](example_individual.png) | Dark live dashboard, five resource gauges, Overlay history and individual process rankings, including illustrative process GPU readings. |
| [example_grouped.png](example_grouped.png) | Executable groups with resident-memory sums; the two browser processes share one executable path. |
| [example_pinned.png](example_pinned.png) | Code Editor and Web Browser pinned in insertion order above the unpinned rankings. |
| [example_pinned_only.png](example_pinned_only.png) | The same pins with Pinned Only enabled. |
| [example_apps_only.png](example_apps_only.png) | Grouped processes with App Only enabled, excluding the illustrative WindowServer path outside an app bundle. |
| [example_small_multiples.png](example_small_multiples.png) | Aligned resource charts with a shared time axis and separate scales. |
| [example_focus_network.png](example_focus_network.png) | Network Focus with solid receive and dashed send traces above the remaining resources. |
| [example_heatmap.png](example_heatmap.png) | Resource activity shown as heatmap lanes. |
| [example_jobs.png](example_jobs.png) | Seven illustrative loaded launchd jobs, verified direct-process readings and 30-second histories. |
| [example_usage.png](example_usage.png) | Session CPU time, CPU share, observed GPU-time share, disk I/O, seen/running counts and Not attributed. |
| [example_startup.png](example_startup.png) | Illustrative legacy login item, launch agent and launch daemon configuration; no native inventory is read. |
| [example_compact.png](example_compact.png) | Dark Compact view with live resource gauges and two-minute peaks. |
| [example_compact_light.png](example_compact_light.png) | The same Compact view in Light appearance. |
| [example_light.png](example_light.png) | Full dashboard in Light appearance with Classic colors. |
| [example_neon.png](example_neon.png) | Dark dashboard with the Neon palette. |
| [example_arcade.png](example_arcade.png) | Dark dashboard with the Arcade palette. |
| [example_tropical.png](example_tropical.png) | Dark dashboard with the Tropical palette. |
| [example_settings.png](example_settings.png) | Appearance → Theme and charts with theme, palette, temperature units and chart previews. |

## Processes and pins

| Individual | Grouped |
| --- | --- |
| ![Individual process rankings](example_individual.png) | ![Grouped executable rankings](example_grouped.png) |

| Pins above rankings | Pinned Only |
| --- | --- |
| ![Pinned rows above the CPU rankings](example_pinned.png) | ![Only pinned rows visible](example_pinned_only.png) |

Memory is resident memory, and grouped sums may count shared pages repeatedly. App Only recognizes executable paths inside `.app/Contents/MacOS`, including helpers and background apps. It does not detect visible application windows.

## Resource history

| Small multiples | Focus: Network |
| --- | --- |
| ![Aligned resource charts](example_small_multiples.png) | ![Network Focus chart](example_focus_network.png) |

![Heatmap resource history](example_heatmap.png)

CPU, memory and GPU use percentage scales. Disk charts and gauges use a fixed 0–100% estimated I/O activity scale. Disk Focus additionally separates read/write throughput and latency. Network charts and gauges use decimal byte rates (KB/s, MB/s); Network Focus distinguishes receive and send. Adapter link speed, when available, remains Mbps/Gbps. These fixtures show a two-minute illustrative recording.

## Jobs and Usage

| Jobs | Usage |
| --- | --- |
| ![Launchd jobs and direct-process histories](example_jobs.png) | ![Observed session usage by executable](example_usage.png) |

Jobs are loaded launchd jobs in the current bootstrap context, with verified direct-process readings. This fixture leaves **Include workers** off, so its totals exclude child workers. Live Jobs also supports observed worker totals, expandable trees and confirmed Start, Stop and Restart actions; no action is invoked by the renderer. The example labels are fictional.

Usage groups observed CPU time, GPU time and disk I/O by executable. GPU % is each executable’s share of all observed GPU time in the selected period, rather than the process utilization shown in Processes. CPU share compares app time with machine busy time; the illustrative recording does not represent a measured workload.

## Startup configuration

![Illustrative startup configuration](example_startup.png)

Startup shows configured legacy login items and launchd files. Configured does not mean enabled or running. Modern background items and approval belong in macOS Login Items settings. These fictional paths are supplied directly to the view; the renderer does not read native startup inventory or open System Settings.

## Appearance and Compact view

| Light | Neon |
| --- | --- |
| ![Light dashboard](example_light.png) | ![Neon palette](example_neon.png) |

| Arcade | Tropical |
| --- | --- |
| ![Arcade palette](example_arcade.png) | ![Tropical palette](example_tropical.png) |

![Dark Compact view](example_compact.png)

![Light Compact view](example_compact_light.png)

![Appearance settings and preview](example_settings.png)

Settings uses the actual controls and their own illustrative preview. The example shows the development configuration; signed release builds enable Sparkle controls in the separate Updates section. Gauge styles and the six-resource preview are on the Gauges tab; palette editing is on Custom palettes. It does not demonstrate login registration, notification permission or update installation.

## Regenerate

From the repository root on macOS with the SDK pinned in `global.json` and the local MonCore package bootstrapped:

```sh
bash tools/bootstrap-shared.sh
dotnet restore MacMon.slnx --locked-mode
AVALONIA_TELEMETRY_OPTOUT=1 \
MACMON_RENDER_OUTPUT="$PWD/artifacts/readme-examples-6.0.3" \
  dotnet test tests/MonCore.MacOS.Tests/MonCore.MacOS.Tests.csproj \
  -c Release --no-restore -m:1 -p:UseSharedCompilation=false \
  --filter 'FullyQualifiedName~DocumentationExamples'
```

The renderer is an explicitly selected documentation fixture; ordinary test runs skip it. It hosts the initialized dashboard content without opening the collector-owning main window, supplies fictional process, job and startup rows, and renders English examples. It does not save preferences, copy to the clipboard, save capture reports or invoke process/job actions. It does not require an interactive desktop. The illustrative recording uses a fixed timestamp. Preview timestamps may vary.

Use a fresh output directory, confirm the command succeeds, and inspect every `example_*.png` before replacing the gallery. After inspection:

```sh
cp artifacts/readme-examples-6.0.3/example_*.png docs/example/
```

Keep the version/date above and the main README's screenshot note in sync with the build used. The renderer lives in [DocumentationExamples.cs](../../tests/MonCore.MacOS.Tests/DocumentationExamples.cs).

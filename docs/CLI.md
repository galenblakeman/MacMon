# MacMon CLI guide

[All guides](USER-GUIDE.md) · [MacMon App](APP.md) · [MacMon CLI](CLI.md) · [MacMon MCP](MCP.md)

Use `MacMon.Cli` for an interactive terminal monitor or table, JSON and CSV commands. It runs with your account's permissions, independently of the desktop app.

## Get started

Download `MacMon.Cli-VERSION-osx-arm64.zip` (Apple Silicon) or `MacMon.Cli-VERSION-osx-x64.zip` (Intel) from [MacMon releases](https://github.com/galenblakeman/MacMon/releases). Official packages are Developer ID signed and notarized. Verify the accompanying checksum before extracting:

```sh
shasum -a 256 -c MacMon.Cli-VERSION-osx-arm64.zip.sha256
```

Run this beside the ZIP and checksum, replacing the version and architecture.

Use a self-contained CLI package matching your Mac: `osx-arm64` for Apple Silicon or `osx-x64` for Intel. Keep the complete extracted directory together, including its native libraries and helpers. Published self-contained builds need no separate .NET runtime. Run the executable from its extracted directory with `./MacMon.Cli`, or use its absolute path.

For a development build, follow [build and run](CLI-MCP.md#build-and-run), then [publish the hosts](CLI-MCP.md#verification-and-development-publishing). Development hosts are ad-hoc signed. MacMon requires macOS 15 or later. Local native validation covers an M2 Pro on macOS 26.6.2, and native Apple Silicon and Intel release runners pass signed CLI/MCP smokes. Physical Intel and macOS 15 execution outside CI remain hardware acceptance gates. See [release evidence](RELEASING.md#portable-mcp-packages).

Examples below use `./MacMon.Cli` from that directory. Use `--help` on a command for its complete options.

```sh
./MacMon.Cli
./MacMon.Cli watch --group --top 20
./MacMon.Cli snapshot --format json
./MacMon.Cli processes --sort memory --top 20
./MacMon.Cli jobs --duration 5 --workers --format json
./MacMon.Cli --language fr watch
```

## Interactive monitor

Watch requires an interactive ANSI terminal of at least 48 × 13 cells. Larger terminals show resource gauges and histories. Use noninteractive commands when redirecting output. The five views are Processes, Jobs, Connections, Usage and Hardware.

| Key | Action |
| --- | --- |
| F1–F5 / Tab / Shift+Tab | Switch views |
| 1–6 / S | Choose numbered sort / cycle sort (Jobs S cycles reported state) |
| Up/Down, Page Up/Down, Home/End | Select and scroll |
| Left/Right | Reveal columns; pan full details |
| Enter / Escape | Open full details / return; search Enter applies and Escape cancels |
| `/` | Edit the active view's public-name/PID search |
| G / A / T | Group processes / App only / Top cycling |
| P / N | Pin process/group, job or connection / Pinned only |
| W / O | Jobs: observed worker totals / cycle sort |
| Space / `[` / `]` | Live/pause / previous / next retained observation |
| Alt+Left/Right / U | Move 60 observations / historical Usage period |
| B / R | Toggle native traffic / refresh Jobs or Hardware; Connections R changes period |
| ? / Q / Ctrl+C | Help / quit / cancel with exit 130 |

Q always quits. Escape closes help/details before quitting. Terminal screen and
cursor restoration run on normal quit, cancellation and render failure. macOS
measurements remain machine CPU, resident process memory (group sums may count
shared pages twice), estimated disk I/O activity and device-wide GPU. Windows
private-memory, handle and per-process GPU counters are not invented.

Space freezes the display while sampling, Usage and recording continue. `[` and `]` browse retained observations; Alt+Left/Right moves 60 observations. Return to Live with Space. History retains at most 30 minutes and 1,800 observations, subject to entry budgets. Evicted observations stay unavailable.

Jobs are loaded launchd jobs in your caller bootstrap context. Fresh views include observed workers by default; W toggles them and `--workers false` selects the direct host. Totals require verified lifetimes and exclude other job hosts; reparented or unobserved workers may be missing. CLI has no process or job control actions.

## Saved settings and pins

Watch saves CLI-only preferences in `~/Library/Application Support/MacMon/Cli/preferences.json`. They include views, filters, sorts, grouping and pins. P pins the selected row; N toggles pinned-only mode. Pins appear above the ranked rows and do not consume the unpinned row limit. Unknown targets show unavailable readings.

Use `--settings /absolute/preferences.json` for another settings file, `--no-save` to load without saving, or `--no-settings` to start from defaults without reading or writing preferences. Explicit options override saved choices for that invocation. GUI preferences remain separate. For concurrent saves, reset and backup behavior, see [saved watch preferences](CLI-MCP.md#cli-pins-and-saved-watch-preferences).

## Snapshots and scripting

```sh
./MacMon.Cli processes --group --sort memory --format csv > groups.csv
./MacMon.Cli usage --duration 5 --format json
./MacMon.Cli connections --top 20 --format json
./MacMon.Cli diagnose --symptom slow --format json
./MacMon.Cli crashes --days 7 --format json
```

Query output supports table, JSON and CSV. JSON and CSV keep invariant raw values and observation metadata. Null/empty measurements mean unavailable; check status, freshness, truncation and coverage before drawing conclusions. Cancellation returns 130; unavailable or failed queries return nonzero. Shell redirection follows ordinary shell overwrite rules.

Grouping uses exact case-sensitive executable paths. Grouped resident memory can count shared pages repeatedly. App-only filtering recognizes bundle executables, including helpers, rather than visible windows. A PID can be reused; when following a process lifetime, pass the paired expected start token and domain from its previous result.

## Devices, temperatures and traffic

```sh
./MacMon.Cli devices --format json
./MacMon.Cli sensors --wait 3 --format json
./MacMon.Cli traffic --duration 5 --sort received --format json
./MacMon.Cli watch --sensors --tab connections
```

Copy exact IDs from `devices` for `--disk`, `--disk2`, `--interface` and `--gpu`. Disconnected manual selections remain selected with unavailable readings. Disk temperature requires a readable physical disk selected with `--disk` plus sensors. Supported sensor helpers are read-only and need no service installation or administrator prompt.

Open **F3 Connections** with `./MacMon.Cli watch --tab connections`. Each executable group shows TCP and UDP counts alongside traffic rates and totals. Keys 1–4 sort by receive rate, send rate, received bytes and sent bytes. Keys 5–6 sort by TCP and UDP count. S cycles through these sorts plus PID and name.

Watch enables traffic by default and honors saved settings. Use `--traffic false` for one launch or press B to toggle collection. R cycles through totals since launch and over the last 1, 5 or 30 minutes; fresh settings select five minutes. Shorter retained coverage is marked partial. The old `--tab traffic` opens Connections. Sensors remain opt-in.

Traffic counts bytes observed by this host across interfaces, including loopback where available. It is not an Internet speed test or a process-lifetime total. Partial coverage, warm-up and missing baselines remain explicit. Endpoints require `--include-endpoints`; paths require explicit disclosure where supported. Review output before sharing.

## Record a spike

Choose a new file in an existing directory. These examples use `/tmp`; replace it with a private permanent location for evidence you need to keep.

```sh
./MacMon.Cli record --output /tmp/macmon-sample.mmincident --duration 30
./MacMon.Cli incident record --output /tmp/macmon-spike.mmincident --metric Cpu --threshold 80 --for 5 --duration 120
./MacMon.Cli incident record --output /tmp/macmon-app.mmincident --metric ApplicationMemory --target Safari --threshold 512 --duration 60
./MacMon.Cli incident watch /absolute/existing-folder --metric Cpu --threshold 80 --for 10 --keep 20 --maximum-seconds 3600
```

Threshold recording waits for consecutive observed seconds at or above the threshold. Missing readings and identity changes reset the hold. No trigger produces no incident. CPU thresholds use percent of machine capacity, memory targets use resident MiB, network targets use decimal Mbps, temperatures use Celsius and disk latency uses milliseconds. Network targets require `--traffic`; temperature rules require `--sensors`. Use an exact executable path if an app name is ambiguous. Job targets bind verified direct hosts rather than worker totals.

Existing destinations are refused unless an explicit supported overwrite option is used. Continuous watching rotates only its owned, unchanged completed captures. Ctrl+C exits with 130; incomplete bounded captures are discarded. Saved files may contain process names and private executable paths. Keep any `.cli-evidence.json.gz` companion beside its recording for saved Jobs, Connections and Traffic evidence. See [recording details](CLI-MCP.md#cli-incident-and-watch-recording) for bounds and file ownership.

Watch can also keep recent detailed history and longer trends using `watch --record-directory /absolute/cli-recording-folder`. Optional `--record-retention` selects detailed-history seconds and `--checkpoint-interval` selects the save interval. Recording continues during display pause and saves on normal quit or Ctrl+C. Use a dedicated empty directory or an existing CLI-owned recording directory; conflicting writers or invalid evidence are refused.

## Investigate and export saved evidence

```sh
./MacMon.Cli incident inspect /tmp/macmon-sample.mmincident --peak --format json
./MacMon.Cli incident compare /tmp/macmon-sample.mmincident /tmp/macmon-spike.mmincident --format json
./MacMon.Cli history investigate --cli --peak --metric Cpu --format json
./MacMon.Cli history trends --cli --metric Cpu --hours 24 --format json
./MacMon.Cli export --cli --kind resources --output /tmp/macmon-resources.csv --format json
./MacMon.Cli export --source incident --file /tmp/macmon-sample.mmincident --kind processes --output /tmp/macmon-processes.csv
./MacMon.Cli usage-history --start-date 2026-12-01 --end-date 2026-12-05 --format json
```

Archive queries read committed desktop evidence by default. `--cli` selects CLI recording history/trends; add `--record-directory` for a custom CLI location. Use `--file` for an explicit archive instead of `--cli`. Reading saved evidence does not start live collection or modify GUI archives.

Incident inspection accepts `--peak`, `--index N` or `--at UTC` for a nearest retained observation within two seconds. Comparisons preserve separate lifetimes and coverage. Missing minutes, process observations or export kinds are not replaced with live readings. Daily Usage dates use the archive's time zone and exclude unmonitored time.

CSV export kinds are `resources`, `processes`, `usage`, `jobs`, `connections` and `traffic`. Export writes all retained observations in the chosen range independently of query row limits. It can replace an existing CSV only after a complete write; failed input or cancellation preserves that destination. Parent folders must exist. See [archive and export options](CLI-MCP.md#saved-archives-and-incidents).

## Updates and measurement limits

`./MacMon.Cli update check --format json` checks signed update metadata. `./MacMon.Cli update install --download-directory /absolute/existing-folder` downloads a verified portable ZIP; close sessions and extract it to finish installation. Development builds without a trusted update key return unavailable.

CPU is machine-capacity percent, memory is resident memory and disk percent estimates I/O activity. GPU is device-wide; per-process GPU is unavailable. Network byte rates are decimal. Very short processes and restricted native counters may be missed. See the [desktop measurement notes](APP.md#a-few-useful-details) and [CLI/MCP technical reference](CLI-MCP.md) for coverage, command limits and acceptance evidence.

## Troubleshooting

- **The host will not start:** check the architecture and run `./MacMon.Cli --help`. Keep the complete extracted directory together; copying only the executable omits native libraries and helpers.
- **Watch cannot draw:** use an interactive ANSI terminal at least 48 × 13 cells, or use `snapshot --format json` for redirected output.
- **A recording or export fails:** check that its parent folder exists and that a new recording filename is unused. Keep any evidence companion beside the recording.
- **Saved history is unavailable:** desktop archives and CLI recordings are separate. Use `--cli` for CLI evidence and `--record-directory` for a custom recording location.
- **A counter is missing:** check provider status, selected devices and opt-in flags. Unsupported or denied readings remain unavailable.

### Read background resource trends

```sh
./MacMon.Cli history trends --source background --metric Cpu --hours 24 --format json
```

The source defaults to `session`. Background reads require already-recorded account history and never register or start the collector. Do not combine `--source background` with `--file` or `--cli`. Results report source, scope and observed coverage; unavailable time is not zero.

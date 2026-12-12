# WinMon UI source provenance

MacMon 0.9.0 adapts the current WinMon gauge geometry and resource-readout layout
to Avalonia. The comparison used the sibling WinMon checkout at commit
`dcac7448a8389185be38a9f40b98433596cf4190`; these source files were clean at inspection:

| WinMon source | SHA-256 |
| --- | --- |
| `src/WinMon/Controls/MetricGauge.cs` | `5094a2f68602a79ba67d181108f0b17dc8be222f1305e7db9f07959b044cee6d` |
| `src/WinMon/Controls/MetricReadout.cs` | `15ae60602fa844ea030cbeeae47320c7e251b02ba3bb766dbdf9c3790fc643fb` |

The Avalonia adaptations are [ResourceGaugeMarks](../../src/MacMon/ResourceGaugeMarks.cs)
and [ResourceGauge](../../src/MacMon/ResourceGauge.cs). The drawing uses Avalonia
primitives; it does not reference WPF or add any native metric collection.
The original [MIT license](LICENSE) is retained here and packaged as
`Contents/Resources/WinMon.LICENSE`.

Window chrome, chart controls and table layouts were also compared with the same
WinMon checkout. MacMon retains native Mac window controls, verified process
lifetimes, read-only launchd scope, and explicit unavailable readings for
unsupported platform metrics.

Settings themes and palettes additionally adapt `Preferences/ThemeFinishes.cs`
and `Preferences/ChartPalettes.cs` from the same clean reference commit. Their
catalog values are in `WinMonAppearanceCatalog.cs`; macOS uses solid Avalonia
surfaces and retains contrast adjustment. The existing MIT license covers these
adaptations as well.


English/Spanish labels also reuse matching entries from WinMon's
`Resources/Strings.resx` and `Resources/Strings.es.resx`, with Mac-specific
translations in `src/MacMon/Localization/es.json`. The retained MIT license
covers these translations.

Translation source SHA-256 values at the reference commit:

- `Strings.resx`: `76bc1a4a0894c9c43da7b865fca77a56365c4d58541ebf9b7ba1493c83af9008`
- `Strings.es.resx`: `1966b3a003e067cd10d9fabd88c59fb791e7a1454a2d3b5aa683af37394afe18`


Chart axes additionally adapt the label layout and network tick formatting from
`Controls/CpuGraph.cs` and `Monitoring/RateText.cs` at the same reference commit.
SHA-256 values: `0a34ef7a34eb56836c5c1d513204538b06210febd27e956a00e02afafe101a6f`
and `0fa78cf87cdd97b5ca4350ad053f753b78911c349cdded585e9c36686cf628b5`,
respectively. macOS disks retain throughput labels because active-time utilization
is unavailable; network scale rounding uses MacMon's visible download readings.


MacMon 0.13.2 adapts the exact button vectors from WinMon
`b5c60e43b5cdc06b89855c0010c40f35de69d896` (`Controls/ButtonIcon.cs`,
verified against the pushed main branch through GitHub). The clean sibling copy
contains the same 20 vector definitions. Source SHA-256: `a178b36d36c6ac18f7a52badbe720001b3b3d8d298a5bd155bab4ad39a7733d6`.
Settings navigation shapes additionally use `Preferences/SettingsWindow.cs`
from that revision. Avalonia adaptation: `src/MacMon/ButtonIcon.cs`. Capture
combines the shared frame with WinMon's filled 3px center dot. The existing MIT
license is retained and packaged.


MacMon 0.13.10 adapts inactive tab text colors from WinMon
`6eb190908b03885fbf4ed5605add8f252bb2f135`,
`Preferences/ThemeFinishes.cs` (`InactiveTabText`). MacMon checks contrast
against its solid header/window surfaces and adjusts colors when necessary.
The existing MIT license is retained.


MacMon's application icon reuses WinMon `Assets/WinMon.png` and the geometry,
gradient and colors from `docs/design/icon/WinMon.xaml`. Native macOS icon
frames (16–1024 pixels) are rendered by `tools/generate-app-icon.swift` and
assembled with `iconutil`. Regenerate with:

```sh
swift tools/generate-app-icon.swift artifacts/MacMon.iconset
iconutil -c icns artifacts/MacMon.iconset -o src/MacMon/Assets/MacMon.icns
```

The existing MIT license covers the shared artwork and is included in the app.

MacMon 0.14.0 also adapts the gauge peak arc/tick vector from WinMon 4.0.6,
commit `53474689c5bc5edfaa4e6dba858cfc0864dad3e8`, `Controls/ButtonIcon.cs`
(`Peak`). Its Avalonia catalog key is `Peak`; the existing MIT license applies.

German localization in MacMon 0.23 reuses 181 exact English-value matches from
WinMon 4.0.6 commit `53474689c5bc5edfaa4e6dba858cfc0864dad3e8` and supplies
MacMon-specific translations for the remaining entries. Resource identifiers and
the immutable source SHA-256 are recorded in
[localization-de-provenance.json](localization-de-provenance.json). The catalog is
maintained directly in `src/MacMon/Localization/de.json`; no external translation
service is used. The existing MIT license is retained in the app bundle.

French localization in MacMon 0.24 reuses 181 exact English-value matches from
the same pinned WinMon 4.0.6 reference and adds the MacMon-specific text. Resource
identifiers and source SHA-256 are recorded in
[localization-fr-provenance.json](localization-fr-provenance.json). French joins
the enabled English/Spanish/German catalogs; other candidate catalogs are not
runtime resources until completed and validated.

Japanese localization in MacMon 0.25 reuses 183 unambiguous exact English-value
matches from the pinned WinMon resources. One ambiguous English match is
translated specifically for MacMon rather than selecting an arbitrary source.
The resource map and immutable hash are recorded in
[localization-ja-provenance.json](localization-ja-provenance.json). Japanese uses
the same MIT attribution and is maintained directly in its complete JSON catalog.

Korean localization in MacMon 0.26 reuses 183 unambiguous exact English-value
matches from the pinned WinMon resources and adds 628 translated entries for
MacMon. Two ambiguous English matches are translated specifically for MacMon.
The resource map and source hash are recorded in
[localization-ko-provenance.json](localization-ko-provenance.json); the existing
MIT license applies to the reused labels.

Polish localization in MacMon 0.27 reuses 184 unambiguous English-value matches
from the pinned WinMon resources. Two ambiguous English matches are translated
for MacMon; the remaining text covers the native MacMon workflows. The resource
map and immutable source hash are recorded in
[localization-pl-provenance.json](localization-pl-provenance.json). The existing
MIT license applies to the reused labels.

Brazilian Portuguese localization in MacMon 0.28 reuses 187 unambiguous
English-value matches from the pinned WinMon resources and translates the
remaining MacMon workflows directly. The source hash and resource map are in
[localization-pt-BR-provenance.json](localization-pt-BR-provenance.json). The
existing MIT license applies to reused labels. This catalog targets pt-BR;
Portuguese cultures without a supported catalog retain the English fallback.

Russian localization in MacMon 0.29 reuses 186 unambiguous English-value matches
from the pinned WinMon resources, with MacMon-specific translations for the
remaining entries. The ambiguous process-count label is translated directly
using a count-neutral form. Source hash and resource identifiers are recorded in
[localization-ru-provenance.json](localization-ru-provenance.json). The existing
MIT license applies to reused labels.

In 0.29 the Russian and Polish generic Normal label from WinMon's PriorityNormal
resource is adapted to MacMon's memory-pressure context. The provenance maps
record this separately from exact matches (186 Russian and 183 Polish). Polish
critical-pressure agreement and both sorting descriptions are also corrected.

Simplified Chinese localization in MacMon 0.30 reuses 189 unambiguous English-value
matches from pinned WinMon resources, with direct translations for the native
MacMon workflows. Resource identifiers and source hash are recorded in
[localization-zh-Hans-provenance.json](localization-zh-Hans-provenance.json). The
existing MIT license applies to reused labels. This catalog targets zh-Hans;
Traditional Chinese cultures retain English fallback unless Simplified Chinese
is explicitly selected.

History in MacMon 0.31 reuses the Open, Open incident and Saved incidents labels
from WinMon 5.8.3 commit `ba9e9a3e6558bada2e53f581d100d552a52113b3`.
Resource identifiers and source hashes for all ten languages are recorded in
[parity-5.8.3-localization.json](parity-5.8.3-localization.json). Other new
History labels are translated directly for MacMon. The existing MIT license
covers the reused labels.

Preferences additionally adapts the navigation order, seven-color swatch order and
palette temperature colors, custom palette library actions, six-gauge preview,
and three capture tabs from WinMon 5.8.3 commit
`ba9e9a3e6558bada2e53f581d100d552a52113b3` (`Preferences/SettingsWindow.cs`,
`ChartPalettes.cs`, `CustomPaletteLibrary.xaml`, `CustomPaletteEditor.xaml`,
`AppearancePreview.xaml`, and `AutoCaptureSection.xaml`). Shared translated
labels and source resource hashes are recorded in
[preferences-localization-provenance.json](preferences-localization-provenance.json).
The existing MIT license applies. Mac-specific menu-bar, job, sensor, and RGB
picker behavior remains an Avalonia adaptation.

The Apps and jobs rule list and inline Add/Edit/Remove/Discard editor additionally
adapt `Preferences/AutoCaptureSection.Targets.cs` and `AutoCaptureSection.xaml`
from the same WinMon 5.8.3 revision. MacMon preserves up to eight targets per
metric and uses case-sensitive exact executable paths and launchd labels.
Process/job context shortcuts open an uncommitted draft rather than replacing
an existing target or enabling automatic captures.

Theme color parity uses WinMon 5.8.3 commit
`ba9e9a3e6558bada2e53f581d100d552a52113b3`: `Controls/ApplicationTheme.cs`,
`Preferences/ThemeFinishes.cs`, and `Preferences/ChartPalettes.cs`.
`WinMonThemeFinishes.cs` adapts the complete finish catalog, brushed grain and
header reflections to Avalonia. `Appearance.cs` uses the same surface and
selection colors and the same HSL lightness contrast search (4.75:1 gauge
readouts against the panel, 3.5:1 chart traces against the plot), including
custom palettes and temperature overlays. macOS renders opaque surfaces;
Windows DWM Mica/Acrylic backdrop composition remains platform-specific.
The independent WinMon output fixture at
`tests/MonCore.MacOS.Tests/Fixtures/winmon-theme-colors.json` records the source
hashes and all 280 theme/palette combinations, including a custom palette.
The retained MIT license covers these adaptations.

MacMon's Auto captures button and dropdown also adapt WinMon commit
`ba9e9a3e6558bada2e53f581d100d552a52113b3`, `MainWindow.xaml` and
`MainWindow.Captures.cs`: the bordered label with a trailing chevron,
enabled/history visibility, watching status, direct newest-first capture rows,
colored triangles, and report-folder/settings actions. The matching labels are
reused from that commit's `Resources/Strings*.resx` in all ten supported
languages under the existing MIT license. Avalonia adaptations are
`CaptureToolbar.cs` and `MainWindow.CapturesMenu.cs`; report opening retains
MacMon's live-history and saved-incident navigation.


The December 5 eight-area alignment additionally reuses the English/localized
`MenuExportCsv`, `MenuKeepOnTop`, `MenuHardwareInfo`, `GuideTitle`,
`SettingsResetShortcut`, and `ResetChartPreferences` labels from the same pinned
WinMon 5.8.3 source (Guide replaces the product name with MacMon). Focus detail
layout and native-compatible rendering behavior adapt `CpuGraph.FocusDetails.cs`;
connection history combines receive/send rates as in WinMon. The existing MIT
license applies. Windows-only commit, dedicated VRAM, handles, process GPU and
advanced control semantics are not synthesized on macOS.

The History incident save dialog additionally adapts WinMon 5.8.3's
`Controls/FlightRecorderSaveDialog.xaml`, its code-behind, and the range logic in
`Controls/FlightRecorderWindow.xaml.cs` at commit
`ba9e9a3e6558bada2e53f581d100d552a52113b3`. MacMon defaults to its incident
library and uses the recording's own monotonic frequency. Shared dialog labels
in all ten languages and source hashes are recorded in
[incident-save-localization.json](incident-save-localization.json); the retained
MIT license applies. The retained-observation count is translated directly.

History's collapsible/resizable Events rail, event selection, crash grouping and
chart markers additionally adapt the interaction patterns in WinMon 5.8.3
`Controls/FlightRecorderWindow.xaml` and its code-behind at the same pinned
`ba9e9a3e6558bada2e53f581d100d552a52113b3` reference. MacMon supplies native
macOS diagnostic-report and unified-log readers and direct translations for its
source/coverage labels. Windows event codes and process lifetimes are not
synthesized. The existing MIT license is retained.


Build 93 further adapts the same pinned WinMon 5.8.3 preference and activity
contracts: thermal/latency capture rows, device/fan choices, CPU Focus preview,
connection sort availability and totals, Usage counts, and short disk legends.
Native GPU identity, sensor association and audit-token process suspension are
Mac implementations. Windows-only metrics remain unavailable; performance tools
are excluded by user request.

The History Disk I/O tab also adapts WinMon 5.8.3's structured trace table and
coverage presentation from `Controls/FlightRecorderWindow.DiskTrace.cs` and
`Controls/FlightRecorderWindow.xaml` at the pinned reference. MacMon derives its
native view from retained sampled counters and displays original trace payloads
when present; source/coverage labels are translated directly. The existing MIT
license applies to the adapted layout and interactions.

Chart left-axis parity additionally follows WinMon 5.8.3 commit
`ba9e9a3e6558bada2e53f581d100d552a52113b3`, `Controls/CpuGraph.cs`,
`Controls/CpuGraph.Temperature.cs`, `Controls/CpuGraph.FocusDetails.cs`,
`Monitoring/RateText.cs` and `MonCore/Monitoring/NetworkChartScale.cs`:
integer percent ticks, the 39px overlay gutter and separate network scale,
compact Focus context names, rounded temperature ticks, adaptive byte-rate
precision and byte-based 1–2–5 chart maxima with a 100 KB/s minimum.
MacMon measures full lane ranges (including disk detail ranges) in every
language to prevent clipping. Its existing download-only overlay trace and
native metric availability are retained. The existing MIT license applies.

Hardware info layout adapts `Controls/HardwareInfoWindow.xaml` and
`Controls/DialogExpander.xaml` from the sibling WinMon checkout at `ba9e9a3`: window
geometry, ruled headers, collapsed summaries, indented details and divided footer.
MacMon retains native macOS window controls and its hardware inventory semantics.
Avalonia adaptation: `src/MacMon/HardwareInfoWindow.axaml`.

History event/process navigation and crash-group marker emphasis adapt the behavior
of `Controls/FlightRecorderWindow.xaml.cs` (`SelectEvent`, `UpdateEventPresentation`,
`OnCrashSelected`, `RefreshMarkerSelection`) at sibling WinMon revision `ba9e9a3`.
Avalonia implementations are `HistoryWindow.Events.cs` and `CpuChart.Events.cs`.
MacMon preserves native diagnostic grouping and requires a verified retained process
identity for process navigation. The existing MIT license applies.

The dedicated `KeyboardShortcutsWindow` adapts the sibling WinMon
`Controls/KeyboardShortcutsWindow.xaml` layout: 640 × 680 geometry, grouped
headers, 3:2 action/key columns, bordered key badges and a fixed footer.
Matching group/action labels and the Preferences hint reuse all ten WinMon
resource catalogs. MacMon retains its implemented Mac gestures and global
shortcut choices; Windows-only activity/Preferences navigation is omitted.
The existing MIT license covers these adaptations.

Build 94 continues the same pinned WinMon reference for CPU sensor-off pullout
fallbacks, GPU fan row order, disk-temperature capture rows, process suspension
indicators, Jobs count labels and Usage count help. Custom shortcut recording and
collapsed window constraints use native Mac implementations. Performance tools
are excluded. No Windows-only metrics are inferred.

History network overlays, probe timeout marks and selected-minute probe summaries
adapt `Controls/ResourceTrendGraph.cs`, `Controls/FlightRecorderWindow.NetworkProbes.cs`
and `RefreshMarkerSelection` in `Controls/FlightRecorderWindow.xaml.cs` from WinMon
`ba9e9a3`. Avalonia implementations are `TrendChart.cs`, `TrendsView`, and the
History-only probe marker path in `CpuChart`. MacMon uses retained native probe
observations and keeps Send available separately. The existing MIT license applies.

Asynchronous saved-library refresh and event coverage in previews adapt
`Controls/FlightRecorderWindow.SavedIncidents.cs` (`RefreshSavedIncidentsAsync`,
`SavedIncidentSummary`) at WinMon `ba9e9a3`. MacMon keeps its multi-folder library,
serializes cancellable scans, and labels saved coverage with native diagnostic and
unified-log sources. The existing MIT license applies.

Selected trend source/clock/restart annotations, partial-minute indication and
memory/disk supplements adapt `UpdateTrendSelectionText`, `TrendBreakText` and
`TrendSupplement` in `Controls/FlightRecorderWindow.xaml.cs` at WinMon `ba9e9a3`.
MacMon preserves independent missing readings, prevents conflicting disk identities
from being combined, and uses the frozen archive end for minute completion.
The existing MIT license applies.


The captured-reading card follows WinMon commit
`78839c2664aafe4dfc1016da464dce008d8739f8`, `MainWindow.xaml` and
`MainWindow.Snapshot.cs`: the report banner, three-column resource order,
small labels, large resource-colored values, scrollable body and divided action
footer. `CaptureCard.axaml` adds retained macOS secondary readings below the
values. The existing MIT license applies. Chart hover previews remain disabled.

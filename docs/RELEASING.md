# Publishing and automatic updates

MacMon uses GitHub Actions to build a stable version tag on native Apple Silicon
and Intel runners, sign and notarize both apps, sign the final ZIPs with Sparkle,
and publish a complete GitHub Release. Sparkle 2.10.1 is pinned by archive SHA-256
in `tools/bootstrap-sparkle.sh`.

Release apps check for updates automatically. **Preferences → Updates**
offers a manual check and an automatic-check preference; Save applies the preference
and Cancel leaves it alone. Sparkle stores that preference in macOS defaults.
Installation requires user confirmation; Sparkle also offers users its own option
to install future updates automatically. Downloaded archives must pass Ed25519
signature verification before extraction. Update-triggered relaunch waits for
MacMon's normal settings/history save and capture-report drain.

Development builds omit Sparkle and update networking. Existing installations that
predate this integration need one manual installation of an update-enabled release.
Install the app in `/Applications` and launch it there before testing updates.

## One-time GitHub configuration

The repository must be public: Sparkle fetches releases without a GitHub token.
Never embed a GitHub token or signing private key in MacMon.

In GitHub Settings → Environments, create an environment named **release**. Restrict
deployments to the release tags you intend to allow. Required reviewers are optional;
enabling them adds an approval step to otherwise automatic publishing.

Add these environment variables:

| Variable | Value |
| --- | --- |
| `DEVELOPER_ID_APPLICATION` | Exact `Developer ID Application: … (TEAMID)` signing identity |
| `SPARKLE_PUBLIC_ED_KEY` | Base64 public key printed by Sparkle's `generate_keys` |

Add these environment secrets:

| Secret | Value |
| --- | --- |
| `APPLE_CERTIFICATE_P12_BASE64` | Base64 of a password-protected exported Developer ID Application certificate **with its private key** |
| `APPLE_CERTIFICATE_PASSWORD` | Password of that P12 file |
| `APPLE_NOTARY_KEY_ID` | App Store Connect API key ID authorized for notarization |
| `APPLE_NOTARY_ISSUER_ID` | API issuer ID |
| `APPLE_NOTARY_PRIVATE_KEY` | Full contents of the matching `.p8` API private key |
| `SPARKLE_PRIVATE_ED_KEY` | Full contents of the private key file exported by Sparkle |

The workflow uses a temporary unlocked keychain on disposable macOS runners, deletes
signing files and the keychain in an `always()` cleanup step, and grants release
write permission only to the publishing job. No personal GitHub token is required.

To create a Sparkle key, run on your development Mac:

```sh
bash tools/bootstrap-sparkle.sh
artifacts/sparkle/2.10.1/bin/generate_keys --account MacMon
artifacts/sparkle/2.10.1/bin/generate_keys --account MacMon -x /private/tmp/macmon-sparkle-private.key
```

Store the exported file securely, copy its contents into `SPARKLE_PRIVATE_ED_KEY`,
then delete the temporary file. Keep a secure backup of the key. Keep the public
key stable between releases; changing it requires Sparkle's key-rotation process.
Do not commit private keys, P12 files or `.p8` files. The public key is embedded in
the signed app and is safe to publish.

See [Sparkle setup](https://sparkle-project.org/documentation/),
[publishing updates](https://sparkle-project.org/documentation/publishing/), and
[Apple notarization credentials](https://developer.apple.com/documentation/security/customizing-the-notarization-workflow).

## Publish a version

1. Increase **both** `Version` in `Directory.Build.props` and `MacMonBundleBuild` in
   `src/MacMon/MacMon.csproj`. Use a stable `MAJOR.MINOR.PATCH` version and a
   monotonically increasing positive integer build number.
2. Commit and push the reviewed changes, including the workflow and release tools.
3. Create and push the matching version tag, for example:

   ```sh
   git tag v0.14.0
   git push origin v0.14.0
   ```

The example tag assumes the project's Version was changed to `0.14.0` first.
The **Publish MacMon** workflow also supports manual dispatch. **validation_only**
defaults to true: select a branch or version tag to build, sign, notarize and
verify both architectures, including CLI updates and MCP packages, then download the workflow
artifacts. This rehearsal does not create or publish a GitHub Release. It uses
the same `release` environment credentials as publishing.

To publish through manual dispatch, select a matching version tag and uncheck
**validation_only**. Publishing from a branch is rejected. Pushing a version tag
continues to publish automatically.

Both native jobs fetch the exact shared-package archives from the dependency
release recorded in `dependencies/shared-packages.json`, verify their SHA-256 and
lock-file content hashes, run the verification suite,
build a self-contained app, sign nested code and the bundle with hardened runtime,
notarize with Apple, staple and assess the app, and create a ZIP with checksum.
The final stapled ZIP is signed with the Sparkle private key; a separate CryptoKit
verification checks that signature against the configured public key.

The publishing job requires matching versions, build numbers, source commits,
bundled public keys and architecture-specific feeds. It rejects an equal or older
version/build than the previous update-enabled release. It uploads both ZIPs,
checksums, manifests and feeds into a **draft** release, downloads and compares the
uploaded bytes, then publishes the release and marks it latest. A failed upload
leaves a draft; users continue to see the previous stable release. Release runs
are serialized so concurrent tags cannot race to become latest.

Public feeds:

- [Apple Silicon](https://github.com/galenblakeman/MacMon/releases/latest/download/appcast-osx-arm64.xml)
- [Intel](https://github.com/galenblakeman/MacMon/releases/latest/download/appcast-osx-x64.xml)

Each feed points to an immutable version-tagged ZIP for its own architecture.
Do not manually mark releases without both appcasts as latest; that would break
the feed URLs. Prerelease tags/channels are not supported by this workflow.

## Recover from a failure

Fix a transient signing, notarization or upload problem and rerun the failed jobs
on the same tag. An existing draft can be completed. Published releases cannot be
overwritten by the tooling: ship a new version/build instead. Do not move an
existing published tag or lower the build number. If a release needs to be rolled
back, ship the previous code under a new, higher version/build so Sparkle can offer it.

Notarization failures leave diagnostic JSON in the build runner's local staging
directory. Successful release artifacts are retained in Actions for seven days
and attached permanently to the GitHub Release. Only the public ZIP, checksum,
appcast and versioned release manifest are uploaded; signing material is excluded.

## Local verification

```sh
bash tools/bootstrap-sparkle.sh
bash tools/verify.sh --smoke
```

The Python suite tests release orchestration and update metadata/publication
failures. When Sparkle is bootstrapped on macOS it additionally signs a test ZIP
with a public RFC 8032 test key, verifies it with CryptoKit, and rejects a wrong
public key. It never generates or accesses production signing keys.

For an isolated local package with Sparkle linked, set `MACMON_ENABLE_UPDATES=1`,
`SPARKLE_PUBLIC_ED_KEY` to a test public key, and
`MACMON_PACKAGE_ROOT=artifacts/update-test` when running `tools/package-app.sh`.
This leaves the normal development bundle intact. An ad-hoc signed test package
does not qualify as a distributable notarized release.

Before broad distribution, validate an actual two-version update on Apple Silicon
and Intel: manual and scheduled checks, disabling checks and relaunching, download
and install, clean history/settings restoration, and refusal of a modified ZIP.
Live GitHub publishing, Developer ID notarization, and a complete installed-app
update require the configured credentials and cannot be established by mocked tests.

Update restarts save a separate, bounded `UpdateRestart` handoff containing resource history, correlated investigation intervals/native traffic
and the Usage ledger, regardless of the ordinary restart-history preference. The
next launch claims it once, validates the same boot and a ten-minute age limit,
rebases retained sample keys, and restores counted lifetimes before live sampling.
Normal quits still start a fresh Usage session. Failed or stale handoffs fall back
to ordinary startup; the signed two-version Sparkle installation remains a native
release validation requirement.

## Signed update acceptance — December 7, 2026

The installed, notarized Apple Silicon MacMon 6.0.0 (build 94) updated to
[6.0.1 (build 95)](https://github.com/galenblakeman/MacMon/releases/tag/v6.0.1)
through Sparkle's real GitHub feed, download, **Install and Relaunch** path on
macOS 26.6.2. Both architecture builds and publication passed in
[the release workflow](https://github.com/galenblakeman/MacMon/actions/runs/47893952143).

Observed on the Apple Silicon desktop:

- A one-byte-modified archive served through a temporary loopback feed was
  rejected as improperly signed before installation; 6.0.0 remained installed.
  The original feed preference was restored and the test server stopped.
- The valid update installed and relaunched 6.0.1; the installed copy passed
  strict code-signature verification and Gatekeeper's Notarized Developer ID check.
- All saved settings matched the pre-test backup. Automatic checks were disabled
  before the upgrade, remained disabled after relaunch, and were restored to the
  original enabled setting after the test.
- History survived despite ordinary restart-history retention being disabled:
  457 observations before the test became 595 after collection continued, with
  an additional explicit restart gap. Correlated investigation data was included
  in the handoff.
- The update handoff retained 317 Usage applications and 383 process lifetimes.
  Live Usage kept its original session start and continued accumulating after
  relaunch. The app reported restored history and session usage, and consumed the
  one-use handoff.

Physical Intel updater UI acceptance remains open. Native Intel CI
signing/notarization does not establish that desktop check. Apple Silicon
background scheduling acceptance is recorded below.

## Scheduled background checks — December 7, 2026

The installed, signed MacMon 6.0.1 with Sparkle 2.10.1 passed four controlled
scheduler checks on Apple Silicon/macOS 26.6.2. A loopback server served the
current-version appcast and recorded requests. No manual **Check for updates**
action or programmatic forced check was invoked.

| Scenario | Observed result |
| --- | --- |
| Automatic checks off, last-check timestamp absent | No feed request in 30 seconds after launch; timestamp stayed absent. |
| Automatic checks on, last-check timestamp absent | One automatic feed request; last-check time advanced. |
| Automatic checks on, recent last-check timestamp | No feed request in 30 seconds; timestamp stayed unchanged. |
| Automatic checks on, timer due while app remains running | No early request, then one request approximately 0.08 seconds after the persisted due time. |

The timer case used Sparkle's supported one-hour interval with the last-check
timestamp aged to leave about 40 seconds before expiry. Requests identified
`MacMon/6.0.1 Sparkle/2.10.1`. Current-version background checks stayed quiet and
did not show an update/error dialog or initiate installation. These are bounded
scheduler tests using timestamp controls, not a full-day soak test.

The original updater defaults, including feed, interval and last-check date,
were restored from a binary snapshot. The loopback server was stopped. Chart
history was retained across normal test restarts, then the original restart-history
preference and live dashboard were restored. Normal quits started new live Usage
sessions, as designed. Sparkle documents timestamp-based scheduler testing in its
[updater reference](https://sparkle-project.org/documentation/api-reference/Classes/SPUUpdater.html).

## Platform floor for 0.18.0

The application, appcast and native collectors require macOS 15 or later. This
aligns the distribution claim with the bundled .NET 10 runtime's current
[supported macOS matrix](https://github.com/dotnet/core/blob/main/release-notes/10.0/supported-os.md)
(rechecked December 4, 2026; matrix dated September 28, 2026). Earlier 13+
metadata overstated the supported runtime range. A Mach-O deployment target
below this floor does not establish runtime support. Native execution currently
covers Apple Silicon/macOS 26.6.2; macOS 15 and Intel execution remain release
acceptance gates on the respective hardware.

For the optional menu bar control, enable it in MacMon settings and use the
status item to hide and show the main window. Confirm the histories keep
recording while the window is hidden. Switch between Full and Compact, open
Settings and Info, then select Quit and confirm the app exits. Run this check
in a separate session from the sustained Jobs measurement.


## 5.8.3 parity release gates (December 4, 2026)

The current development builds are ad-hoc signed. Passing portable tests, native
smokes or Rosetta execution does not grant distributable-release acceptance.
Use the per-slice evidence in PARITY-STATUS.md and DEVELOPMENT.md.

Before a signed initial release, complete and record:

1. Physical Intel and macOS 15 execution, including collection, shutdown/restart
   and exact-byte IPv4/IPv6 traffic. Current x64 validation is Rosetta on Apple
   Silicon/macOS 26.6.2.
2. Physical sleep/wake/reboot and display changes. Confirm gaps remain gaps,
   past-boot processes are not actionable, native network clocks stay separate
   from rebased resource keys, and daily Usage does not replay restored samples.
3. On an unlocked desktop, create/edit/rename a palette, Cancel Settings, Save
   Settings, export/import through native pickers, and relaunch with the selected
   palette. Check collision names, original colors, live contrast and invalid-file
   recovery. On December 4, unlocked native creation/edit/rename, Settings
   cancellation/save, export/import, collision naming and invalid-file recovery
   passed in an isolated diagnostic profile. Original/exported colors and the
   selected custom ID persisted on shutdown. Relaunch/contrast still need manual
   acceptance. Automated working-library/file/persistence/contrast regressions pass.
4. Select commands from the actual menu-bar status item; verify hide/show,
   Full/Compact, Settings, Info and Quit, with histories continuing while hidden.
   Also complete the build 70 native File/View/Tools/Help click walkthrough.
   Top-level menus and the native ⌘E Export dialog route were observed; the
   desktop-control tool returned stale menu-item targets and empty modal-window
   trees, preventing a complete click walkthrough. Automated exporter dispatch,
   localization and view-checkmark regressions pass.
5. Run the Developer ID hardened-runtime, notarization, stapling and Gatekeeper
   path with configured credentials. Validate a signed two-version Sparkle upgrade
   on both physical architectures, including the correlated history/Usage handoff
   and modified-ZIP rejection. No release tag or public publication is part of
   the implementation goal.

CLI and MCP are implemented; see [host verification](CLI-MCP.md). User-facing
performance/stress/speed-test tools remain after the initial release; internal
regression/retention validation is not deferred.

## Release download table

The publisher leads release notes with a Downloads table for Desktop, CLI and MCP, with separate Apple Silicon and Intel ZIP links and product setup guides. Rows are generated from the validated release assets, so older or partial product sets do not advertise missing downloads. Generated changelog text follows the table and installation/checksum notes; draft retries preserve existing notes without duplicating the lead-in.

Updating a published release description does not replace its assets or tags. Published package bytes, checksums and signed manifests remain immutable.

## Portable CLI updates

The release workflow also invokes `tools/package-cli-release.sh` for both macOS
architectures. It embeds `SPARKLE_PUBLIC_ED_KEY` as the trusted CLI update key,
signs the portable host and native helpers, submits the ZIP for notarization,
and generates signed `cli-update-<runtime>.json` metadata with bounded length
and SHA-256. The publisher requires both CLI architectures, verifies metadata
signatures and archive integrity, and uploads all CLI assets before publishing
the complete release. Development hosts omit the trust key.

`MacMon.Cli update check` explicitly checks stable CLI metadata; `update install`
downloads a verified portable ZIP. Close running CLI sessions and extract it to
complete installation. This does not change desktop Sparkle updates, MCP or CLI
preferences. Official signing/notarization must run with release credentials;
local verification does not substitute for that distribution acceptance.

## Portable MCP packages

Starting with 6.0.2, the same workflow runs `tools/package-mcp-release.sh` on
native Apple Silicon and Intel runners. Each self-contained MCP directory
includes native collectors/helpers, the upstream license and client setup
instructions. Every Mach-O file is Developer ID signed with hardened runtime;
the host receives the .NET entitlements. The ZIP must pass Apple notarization
before its checksum and Ed25519-signed provenance manifest are generated.

Each architecture adds four release assets: `MacMon.Mcp-VERSION-RUNTIME.zip`,
its `.sha256`, `mcp-release-RUNTIME.json`, and its `.sig`. The publisher requires
both packages, verifies signatures, source commits, archive checksums and
required payload files, and checks uploaded bytes before making the release
visible. Existing published assets remain immutable.

See [MCP setup](MCP.md#set-up-the-server) for downloading and configuring the
stdio server. MCP updates are manual: stop the client session, extract a fresh
complete package and reconnect using its executable path. MCP packages do not
install a service or alter the desktop app's Sparkle configuration.

The first published MCP packages shipped in
[6.0.2](https://github.com/galenblakeman/MacMon/releases/tag/v6.0.2).
[Release run 47949593047](https://github.com/galenblakeman/MacMon/actions/runs/47949593047)
passed on native Apple Silicon and Intel runners: 986 macOS tests, 192 host
tests and 26 tooling tests per architecture, plus native collection and signed
CLI/MCP stdio smokes. Unsupported native energy and opt-in launchd control tests
were skipped; the explicit documentation gallery was excluded. Sensor
availability remained explicit on hosted hardware.

Both public MCP downloads were then verified locally against their signed
manifests, source commit, SHA-256 checksums and executable architectures. All 18
Mach-O files in each package passed strict Developer ID signature verification
with hardened runtime and team `77FAGLJ9NK`. The downloaded Apple Silicon server
reported `6.0.2.0`, discovered 26 tools, returned a live system snapshot and shut
down cleanly on EOF. Local evidence is under `artifacts/mcp-release-6.0.2/`.

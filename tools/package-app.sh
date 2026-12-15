#!/bin/bash
set -euo pipefail
cd "$(dirname "$0")/.."
runtime="${1:-osx-arm64}"
if [[ $# -gt 0 ]]; then shift; fi
identity="-"
if [[ $# -gt 0 ]]; then
    if [[ $# -ne 2 || "$1" != "--identity" ]]; then echo "Expected optional --identity CERTIFICATE." >&2; exit 1; fi
    identity="$2"
fi
python3 tools/sign-app.py --check-identity "$identity"
if [[ "${MACMON_ENABLE_UPDATES:-0}" == "1" ]]; then
    : "${SPARKLE_PUBLIC_ED_KEY:?Set the Sparkle public update key}"
    if [[ ! -d artifacts/sparkle/2.10.1/Sparkle.framework ]]; then
        echo "Run bash tools/bootstrap-sparkle.sh first." >&2; exit 1
    fi
fi
case "$runtime" in
    osx-arm64|osx-x64) ;;
    *) echo "Expected osx-arm64 or osx-x64." >&2; exit 1 ;;
esac
output_directory="${MACMON_PACKAGE_ROOT:-artifacts}/$runtime"
destination_bundle="$output_directory/MacMon.app"
mkdir -p "$output_directory"
stage_root="$(mktemp -d "$output_directory/.macmon-package.XXXXXX")"
stage_root="$(cd "$stage_root" && pwd)"
trap 'rm -rf "$stage_root"' EXIT
# Publish into a fresh directory: reused output can retain a newer-dated DLL from an older local package.
bundle="$stage_root/MacMon.app"
mkdir -p "$bundle/Contents/MacOS" "$bundle/Contents/Resources"
cp dependencies/winmon-ui/LICENSE "$bundle/Contents/Resources/WinMon.LICENSE"
cp src/MacMon/Assets/MacMon.icns "$bundle/Contents/Resources/MacMon.icns"
dotnet publish src/MacMon/MacMon.csproj -c Release -r "$runtime" --self-contained true \
    -p:RestoreLockedMode=true -m:1 -p:UseSharedCompilation=false -p:DebugType=None -p:DebugSymbols=false -o "$bundle/Contents/MacOS"
mkdir -p "$bundle/Contents/Library/LaunchAgents" "$bundle/Contents/Library/Collector"
cp packaging/LaunchAgents/com.galenblakeman.macmon.collector.plist "$bundle/Contents/Library/LaunchAgents/"
dotnet publish src/MacMon.Collector/MacMon.Collector.csproj -c Release -r "$runtime" --self-contained true \
    -p:RestoreLockedMode=true -m:1 -p:UseSharedCompilation=false -p:DebugType=None -p:DebugSymbols=false -o "$bundle/Contents/Library/Collector"
app_version="$(dotnet msbuild src/MacMon/MacMon.csproj -getProperty:Version -nologo)"
bundle_build="$(dotnet msbuild src/MacMon/MacMon.csproj -getProperty:MacMonBundleBuild -nologo)"
python3 - "$bundle/Contents/Info.plist" "$app_version" "$bundle_build" <<'PY'
import json, pathlib, plistlib, sys
catalogs = pathlib.Path("src/MacMon/Localization")
english = json.loads((catalogs / "en.json").read_text())
languages = []
for catalog in sorted(catalogs.glob("*.json")):
    translated = json.loads(catalog.read_text())
    if set(translated) != set(english) or any(not isinstance(value, str) or not value.strip() for value in translated.values()):
        raise ValueError("Incomplete language catalog: " + catalog.name)
    languages.append(catalog.stem)
with open(sys.argv[1], "wb") as stream:
    plistlib.dump(dict(CFBundleName="MacMon", CFBundleDisplayName="MacMon",
        CFBundleIdentifier="com.galenblakeman.macmon", CFBundleExecutable="MacMon", CFBundleIconFile="MacMon.icns",
        CFBundlePackageType="APPL", CFBundleShortVersionString=sys.argv[2],
        CFBundleVersion=sys.argv[3], NSHighResolutionCapable=True, LSMinimumSystemVersion="15.0",
        CFBundleDevelopmentRegion="en", CFBundleLocalizations=languages), stream)
PY
if [[ "${MACMON_ENABLE_UPDATES:-0}" == "1" ]]; then
    mkdir -p "$bundle/Contents/Frameworks"
    ditto artifacts/sparkle/2.10.1/Sparkle.framework "$bundle/Contents/Frameworks/Sparkle.framework"
    cp artifacts/sparkle/2.10.1/LICENSE "$bundle/Contents/Resources/Sparkle.LICENSE"
    python3 tools/configure-updates.py "$bundle" "$runtime"
fi
python3 tools/sign-app.py "$bundle" "$identity" packaging/MacMon.entitlements
host_arch="$(uname -m)"
if [[ "$runtime" == "osx-arm64" && "$host_arch" == "arm64" ]] || \
   [[ "$runtime" == "osx-x64" && "$host_arch" == "x86_64" ]]; then
    "$bundle/Contents/Library/Collector/MacMon.Collector" --smoke "$stage_root/collector-smoke"
    "$bundle/Contents/MacOS/MacMon" --runtime-smoke
    "$bundle/Contents/MacOS/MacMon" --smoke
    "$bundle/Contents/MacOS/MacMon" --connections-smoke
    "$bundle/Contents/MacOS/MacMon" --traffic-smoke
    "$bundle/Contents/MacOS/MacMon" --launchd-smoke
    "$bundle/Contents/MacOS/MacMon" --disk-sensors-smoke
    "$bundle/Contents/MacOS/MacMon" --sensors-smoke
    "$bundle/Contents/MacOS/MacMon" --application-smoke
    "$bundle/Contents/MacOS/MacMon" --process-details-smoke
else
    echo "Native bundle smoke skipped: $runtime differs from host $host_arch."
fi
archive_kind="dev"
if [[ "$identity" != "-" ]]; then archive_kind="signed"; fi
archive="MacMon-$app_version-$runtime-$archive_kind.zip"
ditto -c -k --sequesterRsrc --keepParent "$bundle" "$stage_root/$archive"
(cd "$stage_root" && shasum -a 256 "$archive" > "$archive.sha256")
rm -rf "$destination_bundle"
mv "$bundle" "$destination_bundle"
mv "$stage_root/$archive" "$output_directory/$archive"
mv "$stage_root/$archive.sha256" "$output_directory/$archive.sha256"
echo "Packaged app: $destination_bundle (identity: $identity)"
echo "Archive: $output_directory/$archive"

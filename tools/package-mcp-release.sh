#!/bin/bash
set -euo pipefail
cd "$(dirname "$0")/.."
if [[ $# -ne 3 ]]; then echo "Usage: package-mcp-release.sh osx-arm64|osx-x64 IDENTITY KEYCHAIN_PROFILE" >&2; exit 1; fi
runtime="$1"; identity="$2"; profile="$3"
case "$runtime" in osx-arm64|osx-x64) ;; *) echo "Unsupported architecture" >&2; exit 1;; esac
if [[ "$identity" == "-" ]]; then echo "Official MCP packages require Developer ID signing." >&2; exit 1; fi
python3 tools/sign-app.py --check-identity "$identity"
version="$(dotnet msbuild src/MacMon.Mcp/MacMon.Mcp.csproj -getProperty:Version -nologo)"
destination="$PWD/artifacts/releases/$version/$runtime"
mkdir -p "$destination"
archive="MacMon.Mcp-$version-$runtime.zip"
for file in "$archive" "$archive.sha256" "mcp-release-$runtime.json" "mcp-release-$runtime.json.sig"; do
    if [[ -e "$destination/$file" ]]; then echo "Release asset exists: $file" >&2; exit 1; fi
done
stage="$(mktemp -d "$destination/.mcp-release.XXXXXX")"
trap 'rm -rf "$stage"' EXIT
payload="$stage/payload"
dotnet publish src/MacMon.Mcp/MacMon.Mcp.csproj -c Release -r "$runtime" --self-contained true \
    -p:RuntimeFrameworkVersion=10.0.14 -p:RestoreLockedMode=true \
    -m:1 -p:UseSharedCompilation=false -o "$payload"
cp dependencies/winmon-ui/LICENSE "$payload/WinMon.LICENSE"
cp packaging/MCP-README.md "$payload/README.md"
python3 tools/sign-app.py --portable "$payload" MacMon.Mcp "$identity" packaging/MacMon.entitlements
ditto -c -k --sequesterRsrc "$payload" "$stage/$archive"
xcrun notarytool submit "$stage/$archive" --keychain-profile "$profile" --wait --output-format json > "$stage/notarization.json"
python3 tools/create-mcp-release.py "$stage" "$version" "$runtime" "$(git rev-parse HEAD)"
for file in "$archive" "$archive.sha256" "mcp-release-$runtime.json" "mcp-release-$runtime.json.sig"; do
    mv "$stage/$file" "$destination/$file"
done

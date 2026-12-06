#!/bin/bash
set -euo pipefail
cd "$(dirname "$0")/.."
if [[ $# -ne 3 ]]; then echo "Usage: package-cli-release.sh osx-arm64|osx-x64 IDENTITY KEYCHAIN_PROFILE" >&2; exit 1; fi
runtime="$1"; identity="$2"; profile="$3"
case "$runtime" in osx-arm64|osx-x64) ;; *) echo "Unsupported architecture" >&2; exit 1;; esac
: "${SPARKLE_PUBLIC_ED_KEY:?Configure the public CLI update key}"
: "${SPARKLE_PRIVATE_KEY_FILE:?Configure the release metadata signing key file}"
if [[ "$identity" == "-" ]]; then echo "Official CLI packages require Developer ID signing." >&2; exit 1; fi
version="$(dotnet msbuild src/MacMon.Cli/MacMon.Cli.csproj -getProperty:Version -nologo)"
destination="$PWD/artifacts/releases/$version/$runtime"
mkdir -p "$destination"
stage="$(mktemp -d "$destination/.cli-release.XXXXXX")"
trap 'rm -rf "$stage"' EXIT
payload="$stage/payload"
dotnet publish src/MacMon.Cli/MacMon.Cli.csproj -c Release -r "$runtime" --self-contained true \
    -p:RuntimeFrameworkVersion=10.0.14 -p:RestoreLockedMode=true -p:MacMonUpdatePublicKey="$SPARKLE_PUBLIC_ED_KEY" \
    -m:1 -p:UseSharedCompilation=false -o "$payload"
python3 - "$payload" "$identity" "$PWD/packaging/MacMon.entitlements" <<'PY'
from pathlib import Path
import subprocess
import sys
root = Path(sys.argv[1])
for path in sorted(root.rglob('*')):
    if not path.is_file() or path.is_symlink():
        continue
    with path.open('rb') as stream:
        magic = stream.read(4)
    if magic not in (b'\xcf\xfa\xed\xfe', b'\xce\xfa\xed\xfe', b'\xca\xfe\xba\xbe', b'\xbe\xba\xfe\xca'):
        continue
    command = ['codesign', '--force', '--timestamp', '--options', 'runtime', '--sign', sys.argv[2]]
    if path.name == 'MacMon.Cli':
        command += ['--entitlements', sys.argv[3]]
    subprocess.run(command + [str(path)], check=True)
    subprocess.run(['codesign', '--verify', '--strict', str(path)], check=True)
PY
archive="MacMon.Cli-$version-$runtime.zip"
ditto -c -k --sequesterRsrc "$payload" "$stage/$archive"
xcrun notarytool submit "$stage/$archive" --keychain-profile "$profile" --wait --output-format json > "$stage/cli-notarization.json"
python3 - "$stage/cli-notarization.json" <<'PY'
import json, sys
if json.load(open(sys.argv[1])).get('status') != 'Accepted':
    raise SystemExit('CLI notarization failed; no CLI update is published.')
PY
python3 tools/create-cli-update.py "$stage" "$version" "$runtime"
for file in "$archive" "$archive.sha256" "cli-update-$runtime.json" "cli-update-$runtime.json.sig"; do
    if [[ -e "$destination/$file" ]]; then echo "Release asset exists: $file" >&2; exit 1; fi
    mv "$stage/$file" "$destination/$file"
done

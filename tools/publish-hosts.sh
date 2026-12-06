#!/bin/bash
set -euo pipefail
cd "$(dirname "$0")/.."
runtime="${1:-osx-arm64}"
case "$runtime" in osx-arm64|osx-x64) ;; *) echo 'Expected osx-arm64 or osx-x64.' >&2; exit 1;; esac
output_root="$PWD/artifacts/hosts/$runtime"
mkdir -p "$output_root"
for host in Cli Mcp; do
    # Fresh output avoids retaining stale assemblies/native assets between builds.
    stage="$(mktemp -d "$output_root/MacMon.$host.XXXXXX")"
    dotnet publish "src/MacMon.$host/MacMon.$host.csproj" -c Release -r "$runtime" --self-contained true \
        -p:RuntimeFrameworkVersion=10.0.14 -p:RestoreLockedMode=true -m:1 -p:UseSharedCompilation=false -o "$stage"
    cp dependencies/winmon-ui/LICENSE "$stage/WinMon.LICENSE"
    for native in libMacMonCollectors.dylib MacMonSensorHelper MacMonDiskSensorHelper; do
        test -f "$stage/$native"
        codesign --force --sign - "$stage/$native"
    done
    if [[ "$host" == "Cli" ]]; then codesign --force --sign - "$stage/MacMonCliUpdateVerifier"; fi
    codesign --force --sign - "$stage/MacMon.$host"
    echo "Published development host: $stage/MacMon.$host"
done

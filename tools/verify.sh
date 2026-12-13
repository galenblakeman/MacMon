#!/bin/bash
set -euo pipefail
cd "$(dirname "$0")/.."
# Keep compiler caches writable in workspace-restricted verification runs.
export CLANG_MODULE_CACHE_PATH="${CLANG_MODULE_CACHE_PATH:-$PWD/artifacts/clang-module-cache}"
export SWIFT_MODULECACHE_PATH="${SWIFT_MODULECACHE_PATH:-$PWD/artifacts/swift-module-cache}"
mkdir -p "$CLANG_MODULE_CACHE_PATH" "$SWIFT_MODULECACHE_PATH"
if [[ ! -f artifacts/local-feed/MonCore.6.0.3-macos.4.nupkg ]]; then
    echo "Stage MonCore 6.0.3-macos.4 in artifacts/local-feed first." >&2
    exit 1
fi
for package in MonCore.Headless MonCore.Terminal MonCore.Mcp; do
    if [[ ! -f "artifacts/local-feed/$package.0.1.0-preview.4-macos.8.nupkg" ]]; then
        echo "Run bash tools/bootstrap-shared.sh to stage $package 0.1.0-preview.4-macos.8 first." >&2
        exit 1
    fi
done
dotnet restore MacMon.slnx --locked-mode
dotnet build MacMon.slnx -c Release --no-restore -m:1 -p:UseSharedCompilation=false
python3 tools/verify-shared-packages.py
swiftc -swift-version 5 src/MacMon.Native/StartupInventory.swift tools/check-startup-inventory.swift -o artifacts/check-startup-inventory
artifacts/check-startup-inventory
xcrun clang -fsyntax-only -arch arm64 -arch x86_64 tools/check-endpoint-layout.c
xcrun clang -fsyntax-only -arch arm64 -arch x86_64 tools/check-background-layout.c
xcrun clang -Wall -Wextra -Werror -fsyntax-only -arch arm64 -arch x86_64 src/MonCore.MacOS.Native/TrafficControl.c
xcrun clang -Wall -Wextra -Werror -fsyntax-only -arch arm64 -arch x86_64 src/MonCore.MacOS.Native/SensorHelper.c
xcrun clang -Wall -Wextra -Werror -fsyntax-only -arch arm64 -arch x86_64 src/MonCore.MacOS.Native/DiskSensorHelper.c
dotnet run --project tools/LocalizationAudit -c Release --no-build --no-restore
dotnet test tests/MonCore.MacOS.Tests/MonCore.MacOS.Tests.csproj -c Release --no-build --no-restore -m:1 -p:UseSharedCompilation=false --blame-hang-timeout 3m
dotnet test tests/MacMon.Hosts.Tests/MacMon.Hosts.Tests.csproj -c Release --no-build --no-restore -m:1 -p:UseSharedCompilation=false --blame-hang-timeout 3m
bash -n tools/package-app.sh tools/package-release.sh tools/bootstrap-sparkle.sh tools/ci-signing.sh tools/build-native.sh tools/build-collectors.sh tools/bootstrap-shared.sh tools/publish-hosts.sh tools/build-cli-verifier.sh tools/package-cli-release.sh tools/package-mcp-release.sh
PYTHONDONTWRITEBYTECODE=1 python3 -m unittest discover -s tools/tests -p 'test_*.py'
if [[ "${1:-}" == "--smoke" ]]; then
    dotnet run --project src/MacMon -c Release --no-build --no-restore -- --smoke
    dotnet run --project src/MacMon -c Release --no-build --no-restore -- --probes-smoke
    dotnet run --project src/MacMon -c Release --no-build --no-restore -- --connections-smoke
    dotnet run --project src/MacMon -c Release --no-build --no-restore -- --traffic-smoke
    dotnet run --project src/MacMon -c Release --no-build --no-restore -- --launchd-smoke
    dotnet run --project src/MacMon -c Release --no-build --no-restore -- --application-smoke
    dotnet run --project src/MacMon -c Release --no-build --no-restore -- --process-details-smoke
    dotnet run --project src/MacMon -c Release --no-build --no-restore -- --disk-sensors-smoke
    dotnet run --project src/MacMon -c Release --no-build --no-restore -- --sensors-smoke
    dotnet run --project src/MacMon -c Release --no-build --no-restore -- --hardware-smoke
fi

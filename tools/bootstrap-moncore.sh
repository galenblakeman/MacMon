#!/bin/bash
set -euo pipefail

macmon_root="$(cd "$(dirname "$0")/.." && pwd)"
winmon_root="${1:-$(dirname "$macmon_root")/WinMon}"
expected_commit=ba9e9a3e6558bada2e53f581d100d552a52113b3
package_version=5.8.3-macos.10

if [[ ! -d "$winmon_root/.git" ]]; then
    git clone https://github.com/galenblakeman/WinMon.git "$winmon_root"
fi
if ! git -C "$winmon_root" cat-file -e "$expected_commit^{commit}" 2>/dev/null; then
    git -C "$winmon_root" fetch origin "$expected_commit"
fi
mkdir -p "$macmon_root/artifacts/local-feed"
build_root="$(mktemp -d "$macmon_root/artifacts/moncore-build.XXXXXX")"
trap 'rm -rf "$build_root"' EXIT

# Build a pinned base plus the handoff patch without altering the shared checkout's work in progress.
git clone --shared --no-checkout "$winmon_root" "$build_root/source"
git -C "$build_root/source" checkout --detach "$expected_commit"
git -C "$build_root/source" apply --check "$macmon_root/dependencies/moncore/portable-network-identity.patch"
git -C "$build_root/source" apply "$macmon_root/dependencies/moncore/portable-network-identity.patch"

# Resolve MacMon's SDK and normalize compiler paths so temporary checkouts do not change package content.
cd "$macmon_root"
dotnet test "$build_root/source/tests/MonCore.Tests/MonCore.Tests.csproj" -c Release \
    -m:1 -p:UseSharedCompilation=false -p:PathMap="$build_root/source=/_/WinMon"
dotnet pack "$build_root/source/src/MonCore/MonCore.csproj" -c Release \
    -m:1 -p:UseSharedCompilation=false -p:PathMap="$build_root/source=/_/WinMon" \
    -p:Version="$package_version" -p:RepositoryCommit="$expected_commit" -o "$macmon_root/artifacts/local-feed"
python3 tools/normalize-local-package.py "$macmon_root/artifacts/local-feed/MonCore.$package_version.nupkg"
echo "MonCore $package_version verified and packaged from $expected_commit plus the portable network identity patch"

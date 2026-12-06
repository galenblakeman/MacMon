#!/bin/bash
set -euo pipefail
output="$1"
runtime="${2:-}"
root="$(cd "$(dirname "$0")/.." && pwd)"
export CLANG_MODULE_CACHE_PATH="${CLANG_MODULE_CACHE_PATH:-$root/artifacts/clang-module-cache}"
export SWIFT_MODULECACHE_PATH="${SWIFT_MODULECACHE_PATH:-$root/artifacts/swift-module-cache}"
mkdir -p "$(dirname "$output")" "$CLANG_MODULE_CACHE_PATH" "$SWIFT_MODULECACHE_PATH"
case "$runtime" in osx-arm64) target=arm64-apple-macos15.0;; osx-x64) target=x86_64-apple-macos15.0;; *) target="$(uname -m)-apple-macos15.0";; esac
if [[ ! -f "$output" || "$root/tools/cli-update-verifier.swift" -nt "$output" ]]; then
    xcrun swiftc -O -target "$target" "$root/tools/cli-update-verifier.swift" -o "$output"
fi

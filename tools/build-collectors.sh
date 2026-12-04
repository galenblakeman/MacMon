#!/bin/bash
set -euo pipefail
cd "$(dirname "$0")/.."
output="$1"
runtime="${2:-}"
arch="$(uname -m)"
if [[ "$runtime" == "osx-x64" ]]; then arch="x86_64"; fi
if [[ "$runtime" == "osx-arm64" ]]; then arch="arm64"; fi
mkdir -p "$output"
library="$output/libMacMonCollectors.dylib"
source_file=src/MonCore.MacOS.Native/TrafficControl.c
if [[ ! -f "$library" || "$source_file" -nt "$library" || "$0" -nt "$library" || "$(cat "$library.arch" 2>/dev/null || true)" != "$arch" ]]; then
    xcrun clang -Wall -Wextra -Werror -O2 -arch "$arch" -mmacosx-version-min=15.0 \
        -dynamiclib -fvisibility=hidden "$source_file" -o "$library" \
        -Wl,-install_name,@rpath/libMacMonCollectors.dylib
    echo "$arch" > "$library.arch"
fi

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
network_source=src/MonCore.MacOS.Native/NetworkInterfaces.c
if [[ ! -f "$library" || "$source_file" -nt "$library" || "$network_source" -nt "$library" || "$0" -nt "$library" || "$(cat "$library.arch" 2>/dev/null || true)" != "$arch" ]]; then
    xcrun clang -Wall -Wextra -Werror -O2 -arch "$arch" -mmacosx-version-min=15.0 \
        -dynamiclib -fvisibility=hidden "$source_file" "$network_source" -o "$library" \
        -Wl,-install_name,@rpath/libMacMonCollectors.dylib
    echo "$arch" > "$library.arch"
fi

helper="$output/MacMonSensorHelper"
sensor_source=src/MonCore.MacOS.Native/SensorHelper.c
if [[ ! -f "$helper" || "$sensor_source" -nt "$helper" || "$0" -nt "$helper" || "$(cat "$helper.arch" 2>/dev/null || true)" != "$arch" ]]; then
    xcrun clang -Wall -Wextra -Werror -O2 -arch "$arch" -mmacosx-version-min=15.0 \
        "$sensor_source" -o "$helper" -framework IOKit -framework CoreFoundation
    echo "$arch" > "$helper.arch"
fi

helper="$output/MacMonDiskSensorHelper"
sensor_source=src/MonCore.MacOS.Native/DiskSensorHelper.c
if [[ ! -f "$helper" || "$sensor_source" -nt "$helper" || "$0" -nt "$helper" || "$(cat "$helper.arch" 2>/dev/null || true)" != "$arch" ]]; then
    xcrun clang -Wall -Wextra -Werror -O2 -arch "$arch" -mmacosx-version-min=15.0 \
        "$sensor_source" -o "$helper" -framework IOKit -framework CoreFoundation
    echo "$arch" > "$helper.arch"
fi

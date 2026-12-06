#!/bin/bash
set -euo pipefail
macmon_root="$(cd "$(dirname "$0")/.." && pwd)"
winmon_root="${1:-$(dirname "$macmon_root")/WinMon}"
expected_commit=6fec2a16deefb0e7e72975e7cfac23d3e7035158
package_version=0.1.0-preview.4-macos.2
build_root="$(mktemp -d "$macmon_root/artifacts/headless-build.XXXXXX")"
trap 'rm -rf "$build_root"' EXIT
cd "$macmon_root"
if [[ ! -f artifacts/local-feed/MonCore.5.8.3-macos.12.nupkg ]]; then
    echo 'Run bash tools/bootstrap-moncore.sh first.' >&2
    exit 1
fi
# Export shared source only. Never alter the sibling checkout or replace MacMon's core.
git -C "$winmon_root" archive "$expected_commit" Directory.Build.props src/MonCore.Headless src/MonCore.Terminal src/MonCore.Mcp tests/MonCore.Headless.Tests | tar -x -C "$build_root"
cp NuGet.Config "$build_root/NuGet.Config"
python3 - "$build_root" "$macmon_root" "$package_version" <<'PY'
import sys
from pathlib import Path
root, repo, version = Path(sys.argv[1]), Path(sys.argv[2]), sys.argv[3]
config = root / 'NuGet.Config'
config.write_text(config.read_text().replace('artifacts/local-feed', str(repo / 'artifacts/local-feed')))
for project in root.rglob('*.csproj'):
    text = project.read_text().replace('<Version>0.1.0-preview.4</Version>', f'<Version>{version}</Version>')
    text = text.replace('<ProjectReference Include="../MonCore/MonCore.csproj" />',
                        '<PackageReference Include="MonCore" Version="[5.8.3-macos.12]" />')
    project.write_text(text)
PY
dotnet test "$build_root/tests/MonCore.Headless.Tests/MonCore.Headless.Tests.csproj" -c Release \
    -m:1 -p:UseSharedCompilation=false -p:PathMap="$build_root=/_/WinMon"
for project in MonCore.Headless MonCore.Terminal MonCore.Mcp; do
    dotnet pack "$build_root/src/$project/$project.csproj" -c Release \
        -m:1 -p:UseSharedCompilation=false -p:PathMap="$build_root=/_/WinMon" \
        -p:RepositoryCommit="$expected_commit" -o "$macmon_root/artifacts/local-feed"
    python3 tools/normalize-local-package.py "artifacts/local-feed/$project.$package_version.nupkg"
done
echo "Shared hosts $package_version verified against MacMon's pinned MonCore"

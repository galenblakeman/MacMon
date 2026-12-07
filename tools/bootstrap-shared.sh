#!/bin/bash
set -euo pipefail

macmon_root="$(cd "$(dirname "$0")/.." && pwd)"
winmon_root="${1:-$(dirname "$macmon_root")/WinMon}"
core_commit=8d28221dba2604bb7e19e0d5dafcc454ada63736
host_commit=6fec2a16deefb0e7e72975e7cfac23d3e7035158
core_version=6.0.2-macos.3
host_version=0.1.0-preview.4-macos.7

cd "$macmon_root"
mkdir -p artifacts/local-feed
build_root="$(mktemp -d "$macmon_root/artifacts/shared-build.XXXXXX")"
trap 'rm -rf "$build_root"' EXIT
mkdir -p "$build_root/core" "$build_root/hosts" "$build_root/feed"
core_source_path="$build_root/core"
host_source_path="$build_root/hosts"
if command -v cygpath >/dev/null 2>&1; then
    core_source_path="$(cygpath -w "$core_source_path")"
    host_source_path="$(cygpath -w "$host_source_path")"
fi
# Export immutable source without switching or modifying the sibling checkout.
git -C "$winmon_root" archive "$core_commit" Directory.Build.props src/MonCore tests/MonCore.Tests | tar -x -C "$build_root/core"
git -C "$winmon_root" archive "$host_commit" Directory.Build.props src/MonCore.Headless src/MonCore.Terminal src/MonCore.Mcp tests/MonCore.Headless.Tests | tar -x -C "$build_root/hosts"
python3 - "$build_root" "$core_version" "$host_version" <<'PY'
import sys
from pathlib import Path
root, core_version, host_version = Path(sys.argv[1]), sys.argv[2], sys.argv[3]
for project in (root / 'hosts').rglob('*.csproj'):
    text = project.read_text().replace('<Version>0.1.0-preview.4</Version>', f'<Version>{host_version}</Version>')
    text = text.replace('<ProjectReference Include="../MonCore/MonCore.csproj" />',
                        f'<PackageReference Include="MonCore" Version="[{core_version}]" />')
    project.write_text(text)
(root / 'hosts/NuGet.Config').write_text(f'''<configuration>
  <packageSources><clear /><add key="shared-build" value="{root / 'feed'}" /><add key="nuget.org" value="https://api.nuget.org/v3/index.json" /></packageSources>
  <packageSourceMapping><packageSource key="shared-build"><package pattern="MonCore" /></packageSource><packageSource key="nuget.org"><package pattern="*" /></packageSource></packageSourceMapping>
</configuration>''')
PY
dotnet test "$build_root/core/tests/MonCore.Tests/MonCore.Tests.csproj" -c Release \
    -m:1 -p:UseSharedCompilation=false -p:PathMap="$core_source_path=/_/WinMon"
dotnet pack "$build_root/core/src/MonCore/MonCore.csproj" -c Release \
    -m:1 -p:UseSharedCompilation=false -p:PathMap="$core_source_path=/_/WinMon" \
    -p:Version="$core_version" -p:RepositoryCommit="$core_commit" -o "$build_root/feed"
python3 tools/normalize-local-package.py "$build_root/feed/MonCore.$core_version.nupkg"
dotnet test "$build_root/hosts/tests/MonCore.Headless.Tests/MonCore.Headless.Tests.csproj" -c Release \
    -m:1 -p:UseSharedCompilation=false -p:PathMap="$host_source_path=/_/WinMon"
for project in MonCore.Headless MonCore.Terminal MonCore.Mcp; do
    dotnet pack "$build_root/hosts/src/$project/$project.csproj" -c Release \
        -m:1 -p:UseSharedCompilation=false -p:PathMap="$host_source_path=/_/WinMon" \
        -p:RepositoryCommit="$host_commit" -o "$build_root/feed"
    python3 tools/normalize-local-package.py "$build_root/feed/$project.$host_version.nupkg"
done
# Never overwrite an existing package identity with different bytes.
for package in "$build_root/feed/"*.nupkg; do
    destination="$macmon_root/artifacts/local-feed/$(basename "$package")"
    if [[ -f "$destination" ]] && ! cmp -s "$package" "$destination"; then
        echo "Refusing to replace different bytes: $destination. Assign a new version." >&2
        exit 1
    fi
done
# The checked-in manifest also protects identities on machines with an empty feed.
python3 - "$build_root/feed" <<'PY'
import hashlib
import json
import sys
from pathlib import Path
feed = Path(sys.argv[1])
for package in json.loads(Path('dependencies/shared-packages.json').read_text())['packages']:
    path = feed / f"{package['id']}.{package['version']}.nupkg"
    if hashlib.sha256(path.read_bytes()).hexdigest() != package['sha256']:
        raise SystemExit(f"Package differs from recorded provenance: {path.name}. Assign a new version for different bytes.")
PY
cp "$build_root/feed/"*.nupkg artifacts/local-feed/
python3 - "$core_version" "$host_version" <<'PY'
import hashlib
import sys
from pathlib import Path
core_version, host_version = sys.argv[1:]
feed = Path('artifacts/local-feed')
paths = [feed / f'MonCore.{core_version}.nupkg', *sorted(feed.glob(f'MonCore.*.{host_version}.nupkg'))]
for path in paths:
    print(hashlib.sha256(path.read_bytes()).hexdigest(), path)
PY

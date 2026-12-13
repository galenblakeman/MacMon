"""Fetch or reproduce the exact shared archives recorded in the provenance manifest."""
import base64
import hashlib
import json
import tempfile
import subprocess
import urllib.request
from pathlib import Path


def stage_packages(manifest, destination, fetch):
    destination = Path(destination)
    destination.mkdir(parents=True, exist_ok=True)
    # Validate the entire set before making any downloaded package available.
    with tempfile.TemporaryDirectory(dir=destination) as temporary:
        staged = []
        for package in manifest['packages']:
            name = f"{package['id']}.{package['version']}.nupkg"
            data = fetch(manifest['archiveRelease'] + '/' + name)
            if hashlib.sha256(data).hexdigest() != package['sha256'] or \
                    base64.b64encode(hashlib.sha512(data).digest()).decode() != package['contentHash']:
                raise ValueError(f'Package differs from recorded provenance: {name}')
            target = destination / name
            if target.exists() and target.read_bytes() != data:
                raise ValueError(f'Refusing to replace different bytes: {target}')
            path = Path(temporary) / name
            path.write_bytes(data)
            staged.append((path, target))
        for path, target in staged:
            path.replace(target)
    print(f"Staged {len(staged)} shared packages with verified SHA-256 and lock-file hashes.")


def download(url):
    with urllib.request.urlopen(url, timeout=120) as response:
        return response.read()


def prepare_packages(root, manifest):
    if manifest.get('archiveRelease'):
        stage_packages(manifest, root / 'artifacts/local-feed', download)
        return
    # New immutable identities can be reproduced before their release assets exist.
    # bootstrap-shared checks every resulting hash against the checked-in manifest.
    with tempfile.TemporaryDirectory(prefix='macmon-shared-') as temporary:
        checkout = Path(temporary) / 'WinMon'
        subprocess.run(['git', 'clone', '--filter=blob:none', '--no-checkout', manifest['repository'], str(checkout)], check=True)
        subprocess.run(['bash', str(root / 'tools/bootstrap-shared.sh'), str(checkout)], cwd=root, check=True)


if __name__ == '__main__':
    root = Path(__file__).resolve().parents[1]
    prepare_packages(root, json.loads((root / 'dependencies/shared-packages.json').read_text()))

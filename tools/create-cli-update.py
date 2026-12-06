"""Generate and sign CLI-only metadata after the portable archive passed notarization."""
import hashlib
import json
import os
from pathlib import Path
import re
import subprocess
import sys


def create(directory, version, runtime, public_key, private_key):
    if not re.fullmatch(r"\d+\.\d+\.\d+", version) or runtime not in ("osx-arm64", "osx-x64"):
        raise ValueError("Expected stable version and macOS runtime")
    directory = Path(directory)
    archive = directory / f"MacMon.Cli-{version}-{runtime}.zip"
    manifest = directory / f"cli-update-{runtime}.json"
    if not 0 < archive.stat().st_size <= 256 * 1024 * 1024:
        raise ValueError("CLI archive exceeds signed update bounds")
    manifest.write_text(json.dumps(dict(version=version, runtime=runtime,
        url=f"https://github.com/galenblakeman/MacMon/releases/download/v{version}/{archive.name}",
        length=archive.stat().st_size, sha256=hashlib.sha256(archive.read_bytes()).hexdigest()), indent=2) + "\n")
    root = Path(__file__).resolve().parents[1]
    signature = subprocess.check_output([str(root / "artifacts/sparkle/2.10.1/bin/sign_update"),
        "--ed-key-file", str(private_key), "-p", str(manifest)], text=True).strip()
    subprocess.run(["swift", str(root / "tools/verify-update.swift"), public_key, signature, str(manifest)], check=True)
    Path(str(manifest) + ".sig").write_text(signature + "\n")
    Path(str(archive) + ".sha256").write_text(hashlib.sha256(archive.read_bytes()).hexdigest() + "  " + archive.name + "\n")
    return manifest


if __name__ == "__main__":
    print(create(sys.argv[1], sys.argv[2], sys.argv[3], os.environ["SPARKLE_PUBLIC_ED_KEY"], os.environ["SPARKLE_PRIVATE_KEY_FILE"]))

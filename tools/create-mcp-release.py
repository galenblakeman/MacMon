"""Record and sign provenance only after the MCP ZIP passed notarization."""
import hashlib
import json
import os
from pathlib import Path
import re
import subprocess
import sys


def create(directory, version, runtime, commit, public_key, private_key):
    if not re.fullmatch(r"\d+\.\d+\.\d+", version) or runtime not in ("osx-arm64", "osx-x64") or not re.fullmatch(r"[a-f0-9]{40}", commit):
        raise ValueError("Expected stable version, macOS runtime and full source commit")
    directory = Path(directory)
    notarization = json.loads((directory / "notarization.json").read_text())
    if notarization.get("status") != "Accepted" or not notarization.get("id"):
        raise ValueError("MCP notarization was not accepted; no MCP package is published")
    archive = directory / f"MacMon.Mcp-{version}-{runtime}.zip"
    digest = hashlib.sha256(archive.read_bytes()).hexdigest()
    manifest = directory / f"mcp-release-{runtime}.json"
    manifest.write_text(json.dumps(dict(version=version, runtime=runtime, commit=commit,
        archive=archive.name, length=archive.stat().st_size, sha256=digest,
        notarized=True, notarizationId=notarization["id"]), indent=2) + "\n")
    root = Path(__file__).resolve().parents[1]
    signature = subprocess.check_output([str(root / "artifacts/sparkle/2.10.1/bin/sign_update"),
        "--ed-key-file", str(private_key), "-p", str(manifest)], text=True).strip()
    subprocess.run(["swift", str(root / "tools/verify-update.swift"), public_key, signature, str(manifest)], check=True)
    Path(str(manifest) + ".sig").write_text(signature + "\n")
    Path(str(archive) + ".sha256").write_text(digest + "  " + archive.name + "\n")
    return manifest


if __name__ == "__main__":
    print(create(*sys.argv[1:], os.environ["SPARKLE_PUBLIC_ED_KEY"], os.environ["SPARKLE_PRIVATE_KEY_FILE"]))

"""Check the pinned archives, lock hashes and copy-local DLL bytes after building."""
import base64
import hashlib
import json
import zipfile
import xml.etree.ElementTree as ET
from pathlib import Path


def main():
    root = Path(__file__).resolve().parent.parent
    manifest = json.loads((root / "dependencies/shared-packages.json").read_text())
    locks = list((root / "src").glob("*/packages.lock.json")) + list((root / "tests").glob("*/packages.lock.json"))
    outputs = 0
    for package in manifest["packages"]:
        name, version = package["id"], package["version"]
        archive = root / "artifacts/local-feed" / f"{name}.{version}.nupkg"
        data = archive.read_bytes()
        if hashlib.sha256(data).hexdigest() != package["sha256"]:
            raise ValueError(f"Package differs from recorded provenance: {archive}")
        content_hash = base64.b64encode(hashlib.sha512(data).digest()).decode()
        if content_hash != package["contentHash"]:
            raise ValueError(f"Package content hash differs from recorded provenance: {archive}")
        with zipfile.ZipFile(archive) as source:
            dll = source.read(f"lib/net10.0/{name}.dll")
        for lock in locks:
            graphs = json.loads(lock.read_text())["dependencies"].values()
            entries = [graph[name] for graph in graphs if name in graph]
            for entry in entries:
                if entry["resolved"] != version or entry["contentHash"] != content_hash:
                    raise ValueError(f"Package lock differs from pinned archive: {lock}: {name}")
            if entries:
                output = lock.parent / "bin/Release/net10.0" / f"{name}.dll"
                project = ET.parse(next(lock.parent.glob("*.csproj"))).getroot()
                runnable = any(node.text in ("Exe", "WinExe") for node in project.iter("OutputType"))
                runnable |= any(node.get("Include") == "Microsoft.NET.Test.Sdk" for node in project.iter("PackageReference"))
                # Class libraries do not copy all package dependencies by default.
                if not runnable and not output.exists():
                    continue
                if output.read_bytes() != dll:
                    raise ValueError(f"Stale shared DLL: {output}. Rebuild with Directory.Build.targets.")
                outputs += 1
    print(f"Pinned shared packages: {len(manifest['packages'])} archives and {outputs} build outputs match provenance and locks.")


if __name__ == "__main__":
    main()

#!/usr/bin/env python3
"""Validate both architectures, upload a draft, then expose the complete stable release."""
import hashlib
import json
import os
import pathlib
import plistlib
import re
import subprocess
import sys
import tempfile
import xml.etree.ElementTree as ET
import zipfile

SPARKLE = "{http://www.andymatuschak.org/xml-namespaces/sparkle}"
RUNTIMES = ("osx-arm64", "osx-x64")


def digest_file(path):
    digest = hashlib.sha256()
    with pathlib.Path(path).open("rb") as stream:
        for block in iter(lambda: stream.read(1024 * 1024), b""):
            digest.update(block)
    return digest.hexdigest()


def validate_cli(folder, version, runtime, repository, public_key):
    manifest = folder / f"cli-update-{runtime}.json"
    signature = pathlib.Path(str(manifest) + ".sig")
    archive = folder / f"MacMon.Cli-{version}-{runtime}.zip"
    checksum = pathlib.Path(str(archive) + ".sha256")
    metadata = json.loads(manifest.read_text())
    digest = digest_file(archive)
    if (metadata.get("version"), metadata.get("runtime"), metadata.get("url"), metadata.get("length"), metadata.get("sha256")) != (
            version, runtime, f"https://github.com/{repository}/releases/download/v{version}/{archive.name}", archive.stat().st_size, digest):
        raise ValueError("CLI update metadata does not match the release archive")
    if not 0 < archive.stat().st_size <= 256 * 1024 * 1024 or checksum.read_text().split() != [digest, archive.name]:
        raise ValueError("CLI archive checksum or length is invalid")
    subprocess.run(["swift", str(pathlib.Path(__file__).with_name("verify-update.swift")),
                    public_key, signature.read_text().strip(), str(manifest)], check=True)
    return [archive, checksum, manifest, signature]


def validate_mcp(folder, version, runtime, commit, public_key):
    manifest = folder / f"mcp-release-{runtime}.json"
    signature = pathlib.Path(str(manifest) + ".sig")
    archive = folder / f"MacMon.Mcp-{version}-{runtime}.zip"
    checksum = pathlib.Path(str(archive) + ".sha256")
    metadata = json.loads(manifest.read_text())
    digest = digest_file(archive)
    if (metadata.get("version"), metadata.get("runtime"), metadata.get("commit"),
        metadata.get("archive"), metadata.get("length"), metadata.get("sha256"), metadata.get("notarized")) != (
            version, runtime, commit, archive.name, archive.stat().st_size, digest, True) or not metadata.get("notarizationId"):
        raise ValueError("MCP manifest does not match the notarized release archive")
    if checksum.read_text().split() != [digest, archive.name]:
        raise ValueError("MCP archive checksum mismatch")
    subprocess.run(["swift", str(pathlib.Path(__file__).with_name("verify-update.swift")),
                    public_key, signature.read_text().strip(), str(manifest)], check=True)
    with zipfile.ZipFile(archive) as package:
        required = {"MacMon.Mcp", "libMacMonCollectors.dylib", "MacMonSensorHelper",
                    "MacMonDiskSensorHelper", "WinMon.LICENSE", "README.md"}
        if not required.issubset(package.namelist()):
            raise ValueError("MCP archive is missing its executable, native helpers, licenses or instructions")
    return [archive, checksum, manifest, signature]


def validate(directory, version, commit, repository, public_key, require_cli=False, require_mcp=False):
    files, builds = [], []
    for runtime in RUNTIMES:
        folder = pathlib.Path(directory) / runtime
        metadata = json.loads((folder / "release.json").read_text())
        if metadata.get("version") != version or metadata.get("commit") != commit or metadata.get("runtime") != runtime or metadata.get("notarized") is not True:
            raise ValueError("Release manifests must match the tag, commit and architecture")
        build = metadata["build"]
        if type(build) is not int or build < 1:
            raise ValueError("Expected a positive bundle build")
        builds.append(build)
        archive = folder / f"MacMon-{version}-{runtime}.zip"
        checksum = pathlib.Path(str(archive) + ".sha256")
        digest = digest_file(archive)
        if checksum.read_text().split() != [digest, archive.name]:
            raise ValueError("Release archive checksum mismatch")
        with zipfile.ZipFile(archive) as package:
            info = plistlib.loads(package.read("MacMon.app/Contents/Info.plist"))
        feed_url = f"https://github.com/{repository}/releases/latest/download/appcast-{runtime}.xml"
        if (info.get("CFBundleVersion"), info.get("CFBundleShortVersionString"), info.get("SUPublicEDKey"), info.get("SUFeedURL")) != (str(build), version, public_key, feed_url):
            raise ValueError("Bundle version, public key or feed does not match release configuration")
        feed = folder / f"appcast-{runtime}.xml"
        item = ET.parse(feed).getroot().find("channel/item")
        enclosure = item.find("enclosure")
        if (item.findtext(SPARKLE + "version"), item.findtext(SPARKLE + "shortVersionString"),
            enclosure.get("url"), enclosure.get("length")) != (
                str(build), version, f"https://github.com/{repository}/releases/download/v{version}/{archive.name}", str(archive.stat().st_size)):
            raise ValueError("Appcast metadata does not match archive")
        subprocess.run(["swift", str(pathlib.Path(__file__).with_name("verify-update.swift")),
                        public_key, enclosure.get(SPARKLE + "edSignature", ""), str(archive)], check=True)
        # GitHub assets share one namespace; give each architecture's manifest a unique name.
        manifest = folder / f"release-{runtime}.json"
        manifest.write_text(json.dumps(metadata, indent=2) + "\n")
        files.extend([archive, checksum, feed, manifest])
        if require_cli or any(folder.glob("cli-update-*")) or any(folder.glob("MacMon.Cli-*")):
            files.extend(validate_cli(folder, version, runtime, repository, public_key))
        if require_mcp or any(folder.glob("mcp-release-*")) or any(folder.glob("MacMon.Mcp-*")):
            files.extend(validate_mcp(folder, version, runtime, commit, public_key))
    if len(set(builds)) != 1:
        raise ValueError("Architecture builds must match")
    return files, builds[0]


def gh(*args):
    return subprocess.check_output(["gh", *args], text=True)


def ensure_newer(version, build, previous_feeds):
    for path in previous_feeds:
        item = ET.parse(path).getroot().find("channel/item")
        previous_version = item.findtext(SPARKLE + "shortVersionString")
        if build <= int(item.findtext(SPARKLE + "version")) or tuple(map(int, version.split("."))) <= tuple(map(int, previous_version.split("."))):
            raise ValueError("Version and MacMonBundleBuild must both increase over the previous release")


def release_intro(version, repository, asset_names):
    """Lead with available products; never advertise an asset absent from this release."""
    names = set(asset_names)
    base = f"https://github.com/{repository}/releases/download/v{version}"
    docs = f"https://github.com/{repository}/blob/v{version}/docs"
    lines = ["## Downloads", "", "macOS 15 or later. No separate .NET installation required.", "",
             "| Product | Apple Silicon | Intel | Guide |", "| --- | --- | --- | --- |"]
    for label, prefix, guide in (("Desktop", "MacMon", "APP"), ("CLI", "MacMon.Cli", "CLI"), ("MCP", "MacMon.Mcp", "MCP")):
        archives = [f"{prefix}-{version}-{runtime}.zip" for runtime in RUNTIMES]
        if not any(name in names for name in archives):
            continue
        links = [f"[Download ZIP]({base}/{name})" if name in names else "—" for name in archives]
        lines.append(f"| {label} | {links[0]} | {links[1]} | [Setup]({docs}/{guide}.md) |")
    lines += ["", "Desktop: extract and move **MacMon.app** to **Applications**. CLI: extract and run `MacMon.Cli`. MCP: extract and configure your client's stdio command with the absolute path to `MacMon.Mcp`. Keep portable directories intact, including native libraries and helpers.", "",
              "Official packages are Developer ID signed and notarized. Each ZIP has a matching `.sha256` checksum; verify it with `shasum -a 256 -c FILE.zip.sha256`. XML, JSON and SIG assets support updates and release verification.", ""]
    return "\n".join(lines)


def release_notes(version, repository, asset_names, body):
    intro = release_intro(version, repository, asset_names)
    return body if body.startswith(intro) else intro + "\n" + body


def publish(directory, tag, commit, repository, public_key):
    if not re.fullmatch(r"v\d+\.\d+\.\d+", tag):
        raise ValueError("Only stable vMAJOR.MINOR.PATCH tags can publish updates")
    if not re.fullmatch(r"[A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+", repository) or not re.fullmatch(r"[a-f0-9]{40}", commit):
        raise ValueError("Expected repository and full commit SHA")
    files, build = validate(directory, tag[1:], commit, repository, public_key,
                            require_cli=os.environ.get("MACMON_REQUIRE_CLI_RELEASE") == "1",
                            require_mcp=os.environ.get("MACMON_REQUIRE_MCP_RELEASE") == "1")
    releases = json.loads(gh("release", "list", "--repo", repository, "--limit", "1000", "--json", "tagName,isDraft,isPrerelease"))
    existing = next((r for r in releases if r["tagName"] == tag), None)
    if existing and not existing["isDraft"]:
        raise ValueError("Published releases are immutable; use a new version tag")
    stable = [r for r in releases if not r["isDraft"] and not r["isPrerelease"] and re.fullmatch(r"v\d+\.\d+\.\d+", r["tagName"])]
    with tempfile.TemporaryDirectory(prefix="macmon-publish-") as temporary:
        if stable:
            previous = max(stable, key=lambda r: tuple(map(int, r["tagName"][1:].split("."))))
            if tuple(map(int, tag[1:].split("."))) <= tuple(map(int, previous["tagName"][1:].split("."))):
                raise ValueError("Cannot publish an older or equal version as latest")
            assets = json.loads(gh("release", "view", previous["tagName"], "--repo", repository, "--json", "assets"))["assets"]
            feeds = [a["name"] for a in assets if a["name"] in [f"appcast-{r}.xml" for r in RUNTIMES]]
            if feeds:
                if len(feeds) != 2:
                    raise ValueError("Previous release has incomplete update feeds")
                gh("release", "download", previous["tagName"], "--repo", repository, "--pattern", "appcast-*.xml", "--dir", temporary)
                ensure_newer(tag[1:], build, pathlib.Path(temporary).glob("appcast-*.xml"))
        if not existing:
            gh("release", "create", tag, "--repo", repository, "--draft", "--verify-tag", "--target", commit,
               "--title", f"MacMon {tag[1:]}", "--generate-notes")
        gh("release", "upload", tag, "--repo", repository, "--clobber", *map(str, files))
        # Check downloaded bytes before making the release visible to Sparkle's latest feed URL.
        downloaded = pathlib.Path(temporary) / "uploaded"
        gh("release", "download", tag, "--repo", repository, "--dir", str(downloaded))
        for path in files:
            if digest_file(path) != digest_file(downloaded / path.name):
                raise ValueError("Uploaded release asset differs from validated bytes")
        body = json.loads(gh("release", "view", tag, "--repo", repository, "--json", "body"))["body"]
        notes = pathlib.Path(temporary) / "release-notes.md"
        notes.write_text(release_notes(tag[1:], repository, [path.name for path in files], body), encoding="utf-8")
        gh("release", "edit", tag, "--repo", repository, "--notes-file", str(notes), "--draft=false", "--latest")


if __name__ == "__main__":
    publish(sys.argv[1], os.environ["MACMON_RELEASE_TAG"], os.environ["GITHUB_SHA"],
            os.environ["GITHUB_REPOSITORY"], os.environ["SPARKLE_PUBLIC_ED_KEY"])

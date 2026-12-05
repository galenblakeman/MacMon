#!/usr/bin/env python3
"""Explicit native integration: force-stop only a disposable child after a checkpoint."""
import argparse
import datetime
import gzip
import hashlib
import json
from pathlib import Path
import subprocess
import time
import uuid


def stop_child(process):
    if process.poll() is None:
        process.kill()
        process.wait(timeout=10)


def sha256(path):
    digest = hashlib.sha256()
    with path.open("rb") as stream:
        for block in iter(lambda: stream.read(1024 * 1024), b""):
            digest.update(block)
    return digest.hexdigest()


def run(bundle, output):
    root = Path(__file__).resolve().parents[1]
    executable = bundle.resolve() / "Contents/MacOS/MacMon"
    app_hash = sha256(executable)
    output = output.resolve()
    output.mkdir(parents=True, exist_ok=True)
    profile = output / ("native-recovery-" + uuid.uuid4().hex[:8])
    profile.mkdir()
    (profile / ".macmon-diagnostic").touch()
    settings = {
        "Version": 1, "RetentionSeconds": 1800, "KeepHistory": True,
        "PerAppTrafficEnabled": True, "Language": "en", "Theme": "Dark",
        "Palette": "Classic", "ActionsHidden": True,
        "Captures": {
            "Enabled": True, "CooldownSeconds": 60, "Notify": False,
            "Rules": [
                {"Metric": "Cpu", "Enabled": True, "Threshold": 1, "Seconds": 1},
                {"Metric": "ServiceCpu", "Enabled": True, "Threshold": 90,
                 "Seconds": 1, "Target": "macmon.parity.nonexistent"},
            ],
        },
    }
    settings_path = profile / "settings.json"
    settings_path.write_text(json.dumps(settings))
    arguments = [str(executable), "--diagnostic-profile", str(profile), "--diagnostic-seconds"]
    with (profile / "first-process.log").open("w") as log:
        process = subprocess.Popen(arguments + ["180"], cwd=root, stdout=log, stderr=subprocess.STDOUT)
        started = time.monotonic()
        try:
            while time.monotonic() - started < 95:
                if process.poll() is not None:
                    raise RuntimeError("Diagnostic process exited before the crash test.")
                incidents = list((profile / "Captures/Incidents").glob("*.mmincident"))
                history = profile / "history.mmh.gz"
                if history.exists() and incidents and time.monotonic() - started >= 65:
                    break
                time.sleep(1)
            else:
                raise RuntimeError("Checkpoint and automatic incident were not both saved before the deadline.")
            with gzip.open(incidents[0], "rt") as stream:
                incident = json.load(stream)
            frames = incident["Observations"]
            selected = frames[incident["SelectedIndex"]]["Sample"]
            post = (datetime.datetime.fromisoformat(frames[-1]["Sample"]["Timestamp"])
                    - datetime.datetime.fromisoformat(selected["Timestamp"])).total_seconds()
            if post < 29:
                raise RuntimeError("Automatic incident is missing its post-trigger context.")
            usage_path = profile / "usage-history.json"
            trend_path = profile / "resource-trends.json.gz"
            sidecar = Path(str(history) + ".investigation.gz")
            usage = json.loads(usage_path.read_text())
            observed = sum(day["ObservedSeconds"] for day in usage["Days"])
            with gzip.open(trend_path, "rt") as stream:
                trends = json.load(stream)
            with gzip.open(sidecar, "rt") as stream:
                investigation = json.load(stream)
            if observed < 45 or not trends["Buckets"] or not (investigation.get("Frames") or investigation.get("EncodedFrames")):
                raise RuntimeError("The periodic checkpoint did not include daily Usage, trends and investigation context.")
            if investigation["CorrelationId"] != sha256(history).upper():
                raise RuntimeError("Investigation checkpoint does not correlate with resource history.")
            summary = {
                "usageObservedSecondsBeforeCrash": observed,
                "trendMinutesBeforeCrash": len(trends["Buckets"]),
                "investigationFramesBeforeCrash": len(investigation.get("Frames") or investigation.get("EncodedFrames") or []),
                "appSha256": app_hash, "profile": str(profile),
                "checkpointBytesBeforeCrash": history.stat().st_size,
                "automaticIncidentBytes": incidents[0].stat().st_size,
                "incidentObservations": len(frames), "postTriggerSeconds": post,
                "triggerMetric": incident["Trigger"]["Metric"],
                "trafficObservations": sum(frame.get("Network") is not None for frame in frames),
            }
        finally:
            stop_child(process)
    print("Saved checkpoint and automatic incident; stopped only the isolated test child.", flush=True)
    settings["Captures"]["Enabled"] = False
    settings_path.write_text(json.dumps(settings))
    with (profile / "second-process.log").open("w") as log:
        recovered = subprocess.Popen(arguments + ["30"], cwd=root, stdout=log, stderr=subprocess.STDOUT)
        try:
            code = recovered.wait(timeout=50)
        finally:
            stop_child(recovered)
    if code != 0:
        raise RuntimeError("Recovered diagnostic process failed.")
    readings = json.loads((profile / "diagnostic-samples.json").read_text())
    if not readings or readings[0]["State"]["ResourceSamples"] < 45:
        raise RuntimeError("Restarted application did not restore recent observations.")
    restored_usage = json.loads((profile / "usage-history.json").read_text())
    observed_after = sum(day["ObservedSeconds"] for day in restored_usage["Days"])
    if observed_after < observed + 20:
        raise RuntimeError("Daily Usage was not restored and extended after restart.")
    summary.update({
        "usageObservedSecondsAfterRestart": observed_after,
        "restartExitCode": code,
        "firstRestartResourceSamples": readings[0]["State"]["ResourceSamples"],
        "lastRestartResourceSamples": readings[-1]["State"]["ResourceSamples"],
        "restartResidentPeakMiB": max(row["ResidentBytes"] for row in readings) / 1048576,
    })
    (profile / "validation.json").write_text(json.dumps(summary, indent=2))
    (output / "native-recovery-latest.json").write_text(json.dumps(summary, indent=2))
    print(json.dumps(summary), flush=True)


def main():
    root = Path(__file__).resolve().parents[1]
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--bundle", type=Path, default=root / "artifacts/osx-arm64/MacMon.app")
    parser.add_argument("--output", type=Path, default=root / "artifacts/native-recovery")
    options = parser.parse_args()
    run(options.bundle, options.output)


if __name__ == "__main__":
    main()

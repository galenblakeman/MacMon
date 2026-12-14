#!/usr/bin/env python3
"""Explicit, bounded native acceptance checks. Never runs an Internet speed test."""
import argparse
import base64
import json
from pathlib import Path
import subprocess
import tempfile
import threading
import time
import getpass

parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument("executable", type=Path)
parser.add_argument("--output", type=Path, default=Path("artifacts/performance-tests"))
parser.add_argument("--workloads", action="store_true", help="Run one-second CPU/GPU, memory and 256 MiB disk workloads")
parser.add_argument("--gpu", help="Metal registry ID for an optional GPU smoke")
parser.add_argument("--extended-gpu", action="store_true", help="Run 30 seconds of GPU Automatic mode to verify all phase transitions")
parser.add_argument("--sensors", action="store_true", help="Verify a readable CPU temperature limit stops before workload execution")
parser.add_argument("--previews", action="store_true", help="Verify actual CPU core counters and completed Metal preview pixels during workloads")
args = parser.parse_args()
args.output.mkdir(parents=True, exist_ok=True)
base = dict(Kind=0, Mode="CPU", Seconds=1, Device=None, Directory=None,
            FileBytes=268435456, Passes=1, Provider="MLab", Consent=False)


def run(name, config, expect, eof=False, send_lease=True):
    started = time.monotonic()
    process = subprocess.Popen([str(args.executable.resolve()), "--performance-test-worker"],
                               stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=subprocess.PIPE, text=True)
    process.stdin.write(json.dumps(base | config) + "\n")
    process.stdin.flush()
    finished = threading.Event()

    def lease():
        while not finished.wait(.5):
            try:
                process.stdin.write("lease\n")
                process.stdin.flush()
            except (BrokenPipeError, ValueError):
                return

    if eof:
        process.stdin.close()
    elif send_lease:
        threading.Thread(target=lease, daemon=True).start()
    # Bound the entire smoke even if the protocol or native workload hangs.
    watchdog = threading.Timer(45, process.kill)
    watchdog.start()
    messages = []
    try:
        for line in process.stdout:
            messages.append(json.loads(line))
            if messages[-1]["Type"] == "result":
                break
        finished.set()
        if not process.stdin.closed:
            process.stdin.close()
        process.wait(timeout=8)
    finally:
        finished.set()
        watchdog.cancel()
        if process.poll() is None:
            process.kill()
            process.wait()
    record = dict(exit=process.returncode, seconds=time.monotonic() - started,
                  messages=messages, stderr=process.stderr.read())
    (args.output / (name + ".json")).write_text(json.dumps(record, indent=2))
    outcome = messages[-1] if messages else {}
    assert outcome.get("Type") == "result" and outcome.get("State") == expect, (name, outcome, record["exit"], record["stderr"])
    print(name, outcome["Reason"], f"{record['seconds']:.2f}s", flush=True)
    return record


run("network-consent-rejected", dict(Kind=3), 6)
run("invalid-duration-rejected", dict(Seconds=1801), 6)
run("parent-eof-stops", dict(Seconds=30), 5, eof=True)
# Hold the ownership lock during setup, without starting a workload.
owner = subprocess.Popen([str(args.executable.resolve()), "--performance-test-worker"],
                         stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=subprocess.PIPE, text=True)
try:
    assert json.loads(owner.stdout.readline())["Type"] == "ready"
    run("concurrent-worker-rejected", {}, 6)
finally:
    owner.stdin.close()
    owner.wait(timeout=12)
if args.workloads:
    run("expired-parent-lease-stops", dict(Seconds=30), 5, send_lease=False)
    record = run("cpu-completed", dict(Seconds=2 if args.previews else 1), 4)
    if args.previews:
        cores = [m["Update"]["Preview"]["CpuCores"] for m in record["messages"]
                 if (m.get("Update") or {}).get("Preview") and m["Update"]["Preview"].get("CpuCores")]
        assert cores and all(0 <= value <= 100 for frame in cores for value in frame if value is not None), cores
    if args.gpu:
        for workload in ["Shader", "Geometry", "Texture", "Automatic"]:
            record = run("gpu-" + workload.lower() + "-completed", dict(Mode="GPU", Device=args.gpu, GpuWorkload=workload), 4)
            if args.previews:
                frames = [m["Update"]["Preview"] for m in record["messages"] if (m.get("Update") or {}).get("Preview")]
                assert frames, "No completed Metal preview"
                for frame in frames:
                    pixels = base64.b64decode(frame["Rgba"], validate=True)
                    assert len(pixels) == 96 * 64 * 4 and set(pixels[3::4]) == {255}
                    assert frame["Phase"] == ("Shader" if workload == "Automatic" else workload)
                    assert any(pixels[channel::4] != bytes(96 * 64) for channel in range(3)), "Empty Metal output"
        if args.extended_gpu:
            record = run("gpu-automatic-phases", dict(Mode="GPU", Device=args.gpu, Seconds=30), 4)
            phases = {(m.get("Update") or {}).get("Phase") for m in record["messages"]}
            assert {"Shader", "Geometry", "Texture"} <= phases, phases
            result = next(m["Update"] for m in record["messages"] if (m.get("Update") or {}).get("Phase") == "Result")
            metrics = {r["Name"]: r["Value"] for r in result["Readings"]}
            assert all(metrics.get(name, 0) > 0 for name in ["GPU shader threads", "GPU geometry vertices", "GPU texture threads"]), metrics
    if args.sensors:
        record = run("cpu-temperature-limit", dict(Sensors=True, CpuTemperatureLimit=20), 5)
        assert record["messages"][-1]["Reason"] == "A configured temperature limit was reached.", record["messages"][-1]
    run("memory-completed", dict(Kind=1), 4)
    with tempfile.TemporaryDirectory(prefix="macmon-disk-smoke-") as folder:
        run("disk-completed", dict(Kind=2, Directory=folder), 4)
        assert not list(Path(folder).iterdir()), "Disk test left scratch artifacts"
    with tempfile.TemporaryDirectory(prefix="macmon-disk-acl-") as folder:
        subprocess.run(["chmod", "+a", f"user:{getpass.getuser()} deny delete_child", folder], check=True)
        try:
            record = run("disk-unlink-denied", dict(Kind=2, Directory=folder), 6)
            result = record["messages"][-1]
            assert result["Reason"] == "Temporary test file could not be removed.", result
            assert result.get("CleanupPath") and Path(result["CleanupPath"]).parent == Path(folder), result
            assert Path(result["CleanupPath"]).is_file(), result
        finally:
            subprocess.run(["chmod", "-N", folder], check=True)
    with tempfile.TemporaryDirectory(prefix="macmon-disk-kill-") as folder:
        process = subprocess.Popen([str(args.executable.resolve()), "--performance-test-worker"],
                                   stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=subprocess.PIPE, text=True)
        watchdog = threading.Timer(10, process.kill)
        watchdog.start()
        messages = []
        try:
            process.stdin.write(json.dumps(base | dict(Kind=2, Directory=folder, FileBytes=2147483648, Passes=5)) + "\n")
            process.stdin.flush()
            for line in process.stdout:
                message = json.loads(line)
                messages.append(message)
                if (message.get("Update") or {}).get("Phase") == "Write":
                    process.kill()
                    break
            process.wait(timeout=8)
            assert any((m.get("Update") or {}).get("Phase") == "Write" for m in messages), messages
            assert not list(Path(folder).iterdir()), "Forced disk termination left scratch artifacts"
            (args.output / "forced-disk-cleanup.json").write_text(json.dumps(dict(exit=process.returncode, messages=messages, remaining=[]), indent=2))
            print("forced-disk-cleanup passed", flush=True)
        finally:
            watchdog.cancel()
            if process.poll() is None:
                process.kill()
                process.wait()

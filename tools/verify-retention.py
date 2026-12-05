#!/usr/bin/env python3
"""Run a disposable native retention/archives acceptance profile."""
import argparse
import gzip
import hashlib
import json
from pathlib import Path
import statistics
import subprocess
import time
import uuid


def run(bundle, output, seconds=180, retention=120):
    if retention not in (120, 600, 1800) or not retention + 30 <= seconds <= 3600:
        raise ValueError("Choose a supported retention and duration at least 30 seconds longer.")
    executable = bundle.resolve() / 'Contents/MacOS/MacMon'
    profile = output.resolve() / ('native-retention-' + uuid.uuid4().hex[:8])
    profile.mkdir(parents=True)
    (profile / '.macmon-diagnostic').touch()
    palette_id = str(uuid.uuid4())
    selection = 'custom:' + palette_id
    colors = dict(zip(('Cpu', 'Memory', 'Disk', 'Network', 'Gpu', 'SecondDisk', 'Temperature'),
                      ('#7EE36E', '#5FA8FF', '#FF9C52', '#FF7DB8', '#45E0C6', '#FFD25E', '#A18CFF')))
    settings = {
        'Version': 1, 'TabOrderVersion': 1, 'StartupView': 'Full', 'CompactMode': False,
        'DataTab': 1, 'JobLimit': 20, 'JobIncludeWorkers': True, 'ActionsHidden': True,
        'RetentionSeconds': retention, 'KeepHistory': True, 'KeepResourceTrends': True,
        'PerAppTrafficEnabled': True, 'NetworkProbesEnabled': False, 'Language': 'en',
        'Theme': 'Dark', 'Palette': selection,
        'CustomPalettes': [{'Id': palette_id, 'Name': 'Retention acceptance', 'Colors': colors}],
    }
    (profile / 'settings.json').write_text(json.dumps(settings))
    with (profile / 'process.log').open('w') as log:
        child = subprocess.Popen([str(executable), '--diagnostic-profile', str(profile), '--diagnostic-seconds', str(seconds)],
                                 stdout=log, stderr=subprocess.STDOUT)
        try:
            started = time.monotonic()
            while True:
                remaining = seconds + 45 - (time.monotonic() - started)
                if remaining <= 0:
                    raise RuntimeError('Native diagnostic exceeded its shutdown deadline.')
                try:
                    code = child.wait(timeout=min(30, remaining))
                    break
                except subprocess.TimeoutExpired:
                    status = subprocess.run(['/bin/ps', '-p', str(child.pid), '-o', 'rss=,time=,etime='], capture_output=True, text=True, check=False)
                    progress = {'seconds': round(time.monotonic() - started, 1), 'rssKiB_cpuTime_elapsed': status.stdout.strip()}
                    with (profile / 'progress.jsonl').open('a') as stream:
                        stream.write(json.dumps(progress) + '\n')
                    print(json.dumps(progress), flush=True)
        finally:
            if child.poll() is None:
                child.kill()
                child.wait(timeout=10)
    if code != 0:
        raise RuntimeError('Native retention application failed.')
    readings = json.loads((profile / 'diagnostic-samples.json').read_text())
    tail = [row for row in readings if row['Seconds'] >= seconds - 30]
    if len(tail) < 20 or any(not retention - 5 <= row['State']['ResourceSamples'] <= retention + 1 for row in tail):
        raise RuntimeError('Resource history did not remain bounded after the selected retention period.')
    if any(row['State']['ConnectionSamples'] > retention + 1 for row in tail):
        raise RuntimeError('Connection history exceeded the selected retention period.')
    saved = json.loads((profile / 'settings.json').read_text())
    if saved['Palette'] != selection or saved['CustomPalettes'][0]['Colors'] != colors:
        raise RuntimeError('Native shutdown did not preserve original named palette colors and selection.')
    usage = json.loads((profile / 'usage-history.json').read_text())
    observed = sum(day['ObservedSeconds'] for day in usage['Days'])
    with gzip.open(profile / 'resource-trends.json.gz', 'rt') as stream:
        trends = json.load(stream)
    history = profile / 'history.mmh.gz'
    with gzip.open(Path(str(history) + '.investigation.gz'), 'rt') as stream:
        investigation = json.load(stream)
    if observed < seconds - 30 or not trends['Buckets'] or len(investigation.get('Frames') or investigation.get('EncodedFrames') or []) > retention + 1:
        raise RuntimeError('Final daily, trend or investigation archive is missing or unbounded.')
    if investigation['CorrelationId'] != hashlib.sha256(history.read_bytes()).hexdigest().upper():
        raise RuntimeError('Resource and investigation archives do not correlate.')
    first, last = tail[0], tail[-1]
    cpu = (last['CpuMilliseconds'] - first['CpuMilliseconds']) / ((last['Seconds'] - first['Seconds']) * 10)
    summary = {
        'appSha256': hashlib.sha256(executable.read_bytes()).hexdigest(), 'profile': str(profile),
        'durationSeconds': readings[-1]['Seconds'], 'retentionSeconds': retention, 'observations': len(readings), 'exitCode': code,
        'tailResourceSamples': [min(r['State']['ResourceSamples'] for r in tail), max(r['State']['ResourceSamples'] for r in tail)],
        'tailConnectionSamples': [min(r['State']['ConnectionSamples'] for r in tail), max(r['State']['ConnectionSamples'] for r in tail)],
        'residentPeakMiB': max(r['ResidentBytes'] for r in readings) / 1048576,
        'tailResidentMedianMiB': statistics.median(r['ResidentBytes'] for r in tail) / 1048576,
        'tailCpuPercentOfOneCore': cpu, 'usageObservedSeconds': observed,
        'trendMinutes': len(trends['Buckets']), 'investigationFrames': len(investigation.get('Frames') or investigation.get('EncodedFrames') or []),
        'tailJobFreshObservations': sum(r['State']['JobInventoryFresh'] for r in tail),
        'tailJobInventoryRange': [min(r['State']['JobInventoryCount'] for r in tail), max(r['State']['JobInventoryCount'] for r in tail)],
        'tailTrafficAvailableObservations': sum(not r['State']['TrafficUnavailable'] for r in tail),
        'tailNetworkOwnersRange': [min(r['State']['NetworkOwners'] for r in tail), max(r['State']['NetworkOwners'] for r in tail)],
        'tailInlineWorkerRowsRange': [min(r['State']['InlineWorkerRows'] for r in tail), max(r['State']['InlineWorkerRows'] for r in tail)],
        'namedPalettePreserved': True,
    }
    (profile / 'validation.json').write_text(json.dumps(summary, indent=2))
    print(json.dumps(summary), flush=True)


if __name__ == '__main__':
    root = Path(__file__).resolve().parents[1]
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--bundle', type=Path, default=root / 'artifacts/osx-arm64/MacMon.app')
    parser.add_argument('--output', type=Path, default=root / 'artifacts/native-retention')
    parser.add_argument('--seconds', type=int, default=180)
    parser.add_argument('--retention', type=int, default=120)
    args = parser.parse_args()
    run(args.bundle, args.output, args.seconds, args.retention)

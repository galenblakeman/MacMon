#!/usr/bin/env python3
"""Validate opt-in probes in disposable native profiles using loopback destinations only."""
import argparse
import gzip
import hashlib
import json
from pathlib import Path
import subprocess
import uuid


def run(bundle, output):
    executable = bundle.resolve() / 'Contents/MacOS/MacMon'
    digest = hashlib.sha256(executable.read_bytes()).hexdigest()
    output = output.resolve() / ('native-probes-' + uuid.uuid4().hex[:8])
    output.mkdir(parents=True)
    children = []
    try:
        for enabled in (False, True):
            profile = output / ('enabled' if enabled else 'disabled')
            profile.mkdir()
            (profile / '.macmon-diagnostic').touch()
            settings = {
                'Version': 1, 'KeepHistory': True, 'NetworkProbesEnabled': enabled,
                'NetworkProbeTargets': ['127.0.0.1', '::1'], 'Language': 'en',
                'Captures': {'Enabled': True, 'CooldownSeconds': 600, 'Notify': False,
                             'Rules': [{'Metric': 'Cpu', 'Enabled': True, 'Threshold': 1, 'Seconds': 1}]},
            }
            (profile / 'settings.json').write_text(json.dumps(settings))
            log = (profile / 'process.log').open('w')
            child = subprocess.Popen([str(executable), '--diagnostic-profile', str(profile),
                                      '--diagnostic-seconds', '45'], stdout=log, stderr=subprocess.STDOUT)
            children.append((child, log, profile, enabled))
        results = []
        for child, log, profile, enabled in children:
            if child.wait(timeout=65) != 0:
                raise RuntimeError('Native probe diagnostic failed.')
            log.close()
            with gzip.open(profile / 'resource-trends.json.gz', 'rt') as stream:
                trends = json.load(stream)
            minutes = [p for bucket in trends['Buckets'] for p in (bucket.get('NetworkProbes') or [])]
            incidents = list((profile / 'Captures/Incidents').glob('*.mmincident'))
            if not incidents:
                raise RuntimeError('No automatic incident available for checking persisted probes.')
            with gzip.open(incidents[0], 'rt') as stream:
                incident = json.load(stream)
            readings = [frame['Sample']['Resources']['NetworkProbe'] for frame in incident['Observations']
                        if frame['Sample']['Resources'].get('NetworkProbe') is not None]
            if enabled:
                if len(readings) < 4 or sum(p['Replies'] for p in minutes) < 5:
                    raise RuntimeError('Enabled probes were not preserved in incidents and minute trends.')
                if {p['Target'] for p in readings} != {'127.0.0.1', '::1'}:
                    raise RuntimeError('Expected only the two configured loopback probe targets.')
            elif minutes or readings:
                raise RuntimeError('Disabled probes produced retained observations.')
            result = {'enabled': enabled, 'incidentProbeReadings': len(readings), 'minuteProbeEntries': len(minutes),
                      'minuteReplies': sum(p['Replies'] for p in minutes), 'exitCode': child.returncode}
            results.append(result)
            print(json.dumps(result), flush=True)
        summary = {'appSha256': digest, 'profileRoot': str(output), 'results': results}
        (output / 'validation.json').write_text(json.dumps(summary, indent=2))
        print(json.dumps(summary), flush=True)
    finally:
        for child, log, _, _ in children:
            if child.poll() is None:
                child.kill()
                child.wait(timeout=10)
            log.close()


if __name__ == '__main__':
    root = Path(__file__).resolve().parents[1]
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--bundle', type=Path, default=root / 'artifacts/osx-arm64/MacMon.app')
    parser.add_argument('--output', type=Path, default=root / 'artifacts/native-probes')
    args = parser.parse_args()
    run(args.bundle, args.output)

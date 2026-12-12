#!/usr/bin/env python3
"""Compare two CLI publishes with interleaved, bounded subprocess measurements."""
import argparse
import datetime
import hashlib
import json
from pathlib import Path
import random
import statistics
import subprocess
import tempfile
import time


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--baseline', type=Path, required=True)
    parser.add_argument('--candidate', type=Path, required=True)
    parser.add_argument('--output', type=Path, required=True)
    parser.add_argument('--runs', type=int, default=31)
    parser.add_argument('--live', action='store_true', help='Also measure read-only native queries')
    args = parser.parse_args()
    if args.runs < 3:
        parser.error('--runs must be at least 3')
    binaries = {name: directory.resolve() / 'MacMon.Cli' for name, directory in
                [('baseline', args.baseline), ('candidate', args.candidate)]}
    for binary in binaries.values():
        if not binary.is_file():
            parser.error(f'Missing published executable: {binary}')
    cases = {'help': ['--help'], 'version': ['--version'],
             'processes-help': ['processes', '--help'],
             'localized-help': ['--language', 'fr', '--help']}
    if args.live:
        cases.update({'processes': ['processes', '--top', '20', '--format', 'json'],
                      'devices': ['devices', '--format', 'json']})
    result = {'startedUtc': datetime.datetime.now(datetime.timezone.utc).isoformat(),
              'runs': args.runs, 'warmups': 1,
              'binaries': {name: {'path': str(binary), 'assemblySha256': hashlib.sha256(
                  binary.with_name(binary.name + '.dll').read_bytes()).hexdigest()}
                  for name, binary in binaries.items()}, 'cases': {}}
    rng = random.Random(12)
    with tempfile.TemporaryDirectory(prefix='macmon-cli-profile-') as folder:
        cases['settings'] = ['settings', 'show', '--settings', str(Path(folder) / 'missing.json'), '--format', 'json']
        for name, command in cases.items():
            values = {label: [] for label in binaries}
            for iteration in range(args.runs + 1):
                order = list(binaries)
                rng.shuffle(order)
                outputs = {}
                for label in order:
                    started = time.perf_counter()
                    run = subprocess.run([str(binaries[label]), *command], capture_output=True, timeout=20, check=True)
                    elapsed = (time.perf_counter() - started) * 1000
                    if iteration:
                        values[label].append(elapsed)
                    outputs[label] = (run.stdout, run.stderr)
                if name not in ('processes', 'devices') and outputs['baseline'] != outputs['candidate']:
                    raise RuntimeError(f'{name}: baseline and candidate output differ')
                if name in ('processes', 'devices'):
                    for stdout, stderr in outputs.values():
                        data = json.loads(stdout)
                        if data['status'] != 'ok' or data['freshness'] != 'current' or stderr:
                            raise RuntimeError(f'{name}: native query did not return current, successful evidence')
            medians = {label: statistics.median(samples) for label, samples in values.items()}
            improvement = (1 - medians['candidate'] / medians['baseline']) * 100
            result['cases'][name] = {'arguments': command, 'medianMilliseconds': medians,
                                     'improvementPercent': improvement, 'samplesMilliseconds': values}
            print(f'{name}: {medians["baseline"]:.2f} -> {medians["candidate"]:.2f} ms ({improvement:.1f}% faster)', flush=True)
    startup = [case for name, case in result['cases'].items() if name not in ('processes', 'devices')]
    medians = {label: statistics.median(case['medianMilliseconds'][label] for case in startup)
               for label in binaries}
    result['startupSuite'] = {'medianMilliseconds': medians,
                              'improvementPercent': (1 - medians['candidate'] / medians['baseline']) * 100}
    print(f'Startup suite: {result["startupSuite"]["improvementPercent"]:.1f}% faster', flush=True)
    medians = {label: statistics.median(case['medianMilliseconds'][label] for case in result['cases'].values())
               for label in binaries}
    result['fullSuite'] = {'medianMilliseconds': medians,
                           'improvementPercent': (1 - medians['candidate'] / medians['baseline']) * 100}
    print(f'Full suite: {result["fullSuite"]["improvementPercent"]:.1f}% faster', flush=True)
    args.output.parent.mkdir(parents=True, exist_ok=True)
    args.output.write_text(json.dumps(result, indent=2) + '\n')


if __name__ == '__main__':
    main()

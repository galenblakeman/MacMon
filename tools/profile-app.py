#!/usr/bin/env python3
"""Run a marked, disposable GUI performance profile; never opens the user's profile."""
import argparse
import datetime
import hashlib
import json
import os
from pathlib import Path
import resource
import signal
import shutil
import subprocess
import time


def cpu_seconds(value):
    parts = value.replace('-', ':').split(':')
    return sum(float(part) * 60 ** index for index, part in enumerate(reversed(parts)))


def process_tree(pid):
    result = subprocess.run(['/bin/ps', '-axo', 'pid=,ppid=,rss=,time='],
                            capture_output=True, text=True, check=True)
    processes = {}
    for line in result.stdout.splitlines():
        fields = line.split()
        if len(fields) == 4:
            processes[int(fields[0])] = (int(fields[1]), int(fields[2]), cpu_seconds(fields[3]))
    descendants = {pid}
    while True:
        expanded = descendants | {child for child, data in processes.items() if data[0] in descendants}
        if expanded == descendants:
            break
        descendants = expanded
    children = [data for child, data in processes.items() if child in descendants and child != pid]
    parent = processes.get(pid, (0, 0, 0))
    return {'residentBytes': (parent[1] + sum(data[1] for data in children)) * 1024,
            'parentCpuMilliseconds': parent[2] * 1000,
            'liveChildCpuMilliseconds': sum(data[2] for data in children) * 1000,
            'liveChildren': len(children), 'systemProcesses': len(processes)}


def freeze(source, target):
    target.mkdir()
    for path in source.iterdir():
        if path.is_file():
            shutil.copy2(path, target / path.name)
    shutil.copytree(source / 'runtimes' / 'osx', target / 'runtimes' / 'osx')


def compare(before, after):
    cpu_ratio = after['wholeAppCpuPercentOfOneCore'] / before['wholeAppCpuPercentOfOneCore']
    memory_ratio = after['peakResidentBytes'] / before['peakResidentBytes']
    checks = dict(cpuReducedAtLeast25Percent=cpu_ratio <= .75, peakMemoryWithin5Percent=memory_ratio <= 1.05,
                  bothThirtyMinutes=min(before['measuredSeconds'], after['measuredSeconds']) >= 1798,
                  noSamplingGaps=before['samplingGaps'] == after['samplingGaps'] == 0,
                  visibleChartsAndConnections=before['allVisible'] and after['allVisible'],
                  trafficAvailable=before['trafficUnavailableReadings'] == after['trafficUnavailableReadings'] == 0,
                  responsive=after['maximumSampleAgeSeconds'] <= 2.5 and after['maximumUiTickSeconds'] <= 2.5)
    return dict(cpuReductionPercent=(1-cpu_ratio)*100, peakMemoryChangePercent=(memory_ratio-1)*100,
                checks=checks, passed=all(checks.values()))


def run(args):
    output = args.output.resolve()
    output.mkdir(parents=True, exist_ok=False)
    binary = output / 'binary'
    source = args.binary_dir.resolve()
    freeze(source, binary)
    if args.test_binary_dir:
        freeze(args.test_binary_dir.resolve(), output / 'tests')
    (output / 'controller-pid').write_text(str(os.getpid()))
    prerequisite = args.wait_for or args.compare
    if prerequisite:
        deadline = time.monotonic()+3600
        while not (prerequisite / 'summary.json').exists():
            failed = prerequisite / 'exit.json'
            if failed.exists() and json.loads(failed.read_text())['exitCode'] != 0:
                raise RuntimeError('Baseline failed; candidate was not started')
            if time.monotonic() >= deadline:
                raise RuntimeError('Baseline did not finish within the wait deadline')
            time.sleep(15)
    profile = output / 'profile'
    profile.mkdir(mode=0o700)
    (profile / '.macmon-diagnostic').touch()
    settings = dict(Version=1, TabOrderVersion=2, StartupView='Full', CompactMode=False,
                    DataTab=2, ProcessLimit=20, ConnectionLimit=20, ConnectionSort=3,
                    ConnectionTrafficLayoutVersion=2, ConnectionTrafficDisplay=1,
                    RetentionSeconds=1800, HistoryRange=2, PerAppTrafficEnabled=True,
                    HardwareSensorsEnabled=False, NetworkProbesEnabled=False,
                    ChartPanelCollapsed=False, ActivityPanelCollapsed=False,
                    VisibleMetrics=31, Width=1000, Height=840, Language='en',
                    Theme='Dark', Palette='Classic', KeepHistory=False, KeepResourceTrends=True)
    (profile / 'settings.json').write_text(json.dumps(settings, indent=2))
    hashes = {path.name: hashlib.sha256(path.read_bytes()).hexdigest()
              for path in binary.iterdir() if path.is_file()}
    manifest = dict(startedUtc=datetime.datetime.now(datetime.timezone.utc).isoformat(),
                    durationSeconds=args.seconds, warmupSeconds=args.warmup,
                    measuredSeconds=args.measure_seconds or args.seconds-args.warmup,
                    measurementEndSeconds=args.warmup+args.measure_seconds if args.measure_seconds else None,
                    settings=settings, binaries=hashes)
    (output / 'manifest.json').write_text(json.dumps(manifest, indent=2))
    with (output / 'app.log').open('w') as log:
        command = ['dotnet', str(binary / 'MacMon.dll'), '--diagnostic-profile', str(profile),
                   '--diagnostic-seconds', str(args.seconds)]
        if args.measure_seconds:
            command += ['--diagnostic-measure-until', str(args.warmup+args.measure_seconds)]
        child = subprocess.Popen(command,
                                 stdout=log, stderr=subprocess.STDOUT)
        awake = subprocess.Popen(['/usr/bin/caffeinate', '-di', '-w', str(child.pid)])
        validation = None
        trace = None
        trace_log = None
        validation_log = None
        if args.test_binary_dir:
            validation_log = (output / 'regression-tests.log').open('w')
            validation = subprocess.Popen(['dotnet', 'vstest', str(output / 'tests' / 'MonCore.MacOS.Tests.dll'),
                                            '--TestAdapterPath:'+str(output / 'tests'),
                                            '--ResultsDirectory:'+str(output / 'test-results')],
                                           stdout=validation_log, stderr=subprocess.STDOUT, start_new_session=True)
        (output / 'pid').write_text(str(child.pid))
        began = time.monotonic()
        print(json.dumps({'pid': child.pid, 'output': str(output)}), flush=True)
        try:
            while child.poll() is None:
                try:
                    child.wait(timeout=15)
                except subprocess.TimeoutExpired:
                    progress = dict(seconds=time.monotonic()-began, **process_tree(child.pid))
                    with (output / 'progress.jsonl').open('a') as stream:
                        stream.write(json.dumps(progress)+'\n')
                    print(json.dumps(progress), flush=True)
                    marker = profile / 'measurement-complete'
                    if args.trace_tool and trace is None and marker.exists():
                        trace_log = (output / 'tail-trace.log').open('w')
                        trace = subprocess.Popen([str(args.trace_tool.resolve()), 'collect', '-p', str(child.pid),
                            '--profile', 'dotnet-sampled-thread-time', '--duration', '00:00:00:15', '--format', 'Speedscope',
                            '-o', str(output / 'tail-managed.nettrace')], stdout=trace_log, stderr=subprocess.STDOUT)
                        (output / 'tail-trace-start.json').write_text(json.dumps(dict(
                            measurementEndedAt=float(marker.read_text()), observerSeconds=progress['seconds'])))
                    if validation is not None and validation.poll() is None and progress['seconds'] >= args.warmup-15:
                        raise RuntimeError('Regression checks exceeded warmup; measurement aborted to avoid contention')
                    if progress['seconds'] > args.seconds + 60:
                        raise RuntimeError('GUI exceeded its shutdown deadline')
        finally:
            if child.poll() is None:
                child.kill()
                child.wait(timeout=10)
            awake.wait(timeout=10)
            if validation is not None:
                if validation.poll() is None:
                    os.killpg(validation.pid, signal.SIGTERM)
                validation.wait(timeout=30)
                validation_log.close()
                (output / 'test-exit.json').write_text(json.dumps({'exitCode': validation.returncode}))
            if trace is not None:
                trace.wait(timeout=30)
                trace_log.close()
    usage = resource.getrusage(resource.RUSAGE_CHILDREN)
    (output / 'exit.json').write_text(json.dumps(dict(exitCode=child.returncode,
        waitedChildCpuSeconds=usage.ru_utime+usage.ru_stime), indent=2))
    if child.returncode:
        raise RuntimeError('GUI failed; see app.log')
    readings = json.loads((profile / 'diagnostic-samples.json').read_text())
    end = args.warmup+args.measure_seconds if args.measure_seconds else float('inf')
    measured = [row for row in readings if args.warmup <= row['Seconds'] < end]
    if len(measured) < 2:
        raise RuntimeError('Insufficient measured readings')
    first, last = measured[0], measured[-1]
    duration = last['Seconds']-first['Seconds']
    tree = [json.loads(line) for line in (output / 'progress.jsonl').read_text().splitlines()]
    steady_tree = [row for row in tree if args.warmup <= row['seconds'] < end]
    def live_cpu(at):
        return min(tree, key=lambda row: abs(row['seconds']-at))['liveChildCpuMilliseconds']
    parent_cpu = last['CpuMilliseconds']-first['CpuMilliseconds']
    reaped_cpu = (last['ReapedChildCpuMilliseconds'] or 0)-(first['ReapedChildCpuMilliseconds'] or 0)
    live_delta = live_cpu(last['Seconds'])-live_cpu(first['Seconds'])
    summary = dict(measuredSeconds=duration, parentCpuMilliseconds=parent_cpu,
        reapedChildCpuMilliseconds=reaped_cpu, liveChildCpuDeltaMilliseconds=live_delta,
        wholeAppCpuPercentOfOneCore=(parent_cpu+reaped_cpu+live_delta)/(duration*10),
        peakResidentBytes=max([row['ResidentBytes'] for row in measured] +
                              [row['residentBytes'] for row in steady_tree]),
        samplingGaps=last['Sampling']['Gaps']-first['Sampling']['Gaps'],
        samples=last['Sampling']['Samples']-first['Sampling']['Samples'],
        maximumSampleAgeSeconds=max(row['LatestSampleAgeSeconds'] or 0 for row in measured),
        maximumUiTickSeconds=max(b['Seconds']-a['Seconds'] for a,b in zip(measured, measured[1:])),
        allVisible=all(row['State']['WindowVisible'] and row['State']['ChartVisible'] and
                       row['State']['ActivityVisible'] and row['State']['Tab']==2 for row in measured),
        trafficUnavailableReadings=sum(row['State']['TrafficUnavailable'] for row in measured),
        minimumSystemProcesses=min(row['systemProcesses'] for row in steady_tree),
        maximumSystemProcesses=max(row['systemProcesses'] for row in steady_tree))
    (output / 'summary.json').write_text(json.dumps(summary, indent=2)+'\n')
    print(json.dumps(summary), flush=True)
    if args.compare:
        baseline = json.loads((args.compare / 'summary.json').read_text())
        baseline_manifest = json.loads((args.compare / 'manifest.json').read_text())
        comparison = compare(baseline, summary)
        comparison['checks']['matchedSettings'] = baseline_manifest['settings'] == settings
        comparison['checks']['regressionsPassed'] = validation is not None and validation.returncode == 0
        comparison['passed'] = all(comparison['checks'].values())
        (output / 'comparison.json').write_text(json.dumps(comparison, indent=2)+'\n')
        print(json.dumps(comparison), flush=True)


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--binary-dir', type=Path, default=Path('src/MacMon/bin/Release/net10.0'))
    parser.add_argument('--output', type=Path, required=True)
    parser.add_argument('--seconds', type=int, default=2100)
    parser.add_argument('--warmup', type=int, default=300)
    parser.add_argument('--measure-seconds', type=int, help='Measure this many seconds after warmup; leave the rest as a diagnostic tail')
    parser.add_argument('--trace-tool', type=Path, help='Collect a managed stack trace only after the measurement-complete marker')
    parser.add_argument('--compare', type=Path, help='Wait for this baseline, then run and compare')
    parser.add_argument('--wait-for', type=Path, help='Wait for this preceding run before starting')
    parser.add_argument('--test-binary-dir', type=Path, help='Freeze and run these regression binaries during warmup')
    args = parser.parse_args()
    if not 30 <= args.seconds <= 3660 or not 0 <= args.warmup < args.seconds-2:
        parser.error('Choose 30..3660 seconds and leave at least two seconds after warmup')
    if args.measure_seconds and (args.measure_seconds < 2 or args.warmup+args.measure_seconds > args.seconds):
        parser.error('The measured window must fit within the duration')
    if args.trace_tool and (not args.measure_seconds or args.seconds-args.warmup-args.measure_seconds < 45):
        parser.error('Post-measurement tracing requires at least 45 seconds of diagnostic tail')
    run(args)

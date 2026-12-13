#!/usr/bin/env python3
"""Independently audit matched whole-app profiles from their raw observations."""
import argparse
import json
import math
from pathlib import Path
import re


def read_run(root):
    manifest = json.loads((root / 'manifest.json').read_text())
    readings = json.loads((root / 'profile' / 'diagnostic-samples.json').read_text())
    end = manifest.get('measurementEndSeconds') or float('inf')
    measured = [row for row in readings if manifest['warmupSeconds'] <= row['Seconds'] < end]
    tree = [json.loads(line) for line in (root / 'progress.jsonl').read_text().splitlines()]
    steady_tree = [row for row in tree if manifest['warmupSeconds'] <= row['seconds'] < end]
    if len(measured) < 2 or not steady_tree:
        raise ValueError('Insufficient raw observations in '+str(root))
    first, last = measured[0], measured[-1]
    duration = last['Seconds']-first['Seconds']
    def live_cpu(seconds):
        return min(tree, key=lambda row: abs(row['seconds']-seconds))['liveChildCpuMilliseconds']
    child_available = all(row.get('ReapedChildCpuMilliseconds') is not None for row in measured)
    cpu = last['CpuMilliseconds']-first['CpuMilliseconds']
    cpu += (last['ReapedChildCpuMilliseconds'] or 0)-(first['ReapedChildCpuMilliseconds'] or 0)
    cpu += live_cpu(last['Seconds'])-live_cpu(first['Seconds'])
    samples = last['Sampling']['Samples']-first['Sampling']['Samples']
    peak = max([row['ResidentBytes'] for row in measured]+[row['residentBytes'] for row in steady_tree])
    state = dict(durationSeconds=duration, samples=samples, cpuPercentOfOneCore=cpu/(duration*10),
        minimumResourceSamples=min(row['State'].get('ResourceSamples', 0) for row in measured),
        minimumConnectionSamples=min(row['State'].get('ConnectionSamples', 0) for row in measured),
        memoryLimitedReadings=sum(bool(row['State'].get('HistoryMemoryLimited')) for row in measured),
        peakResidentBytes=peak, gaps=last['Sampling']['Gaps']-first['Sampling']['Gaps'],
        maximumUiTickSeconds=max(b['Seconds']-a['Seconds'] for a,b in zip(measured, measured[1:])),
        maximumSampleAgeSeconds=max(row['LatestSampleAgeSeconds'] or 0 for row in measured),
        helpersAccounted=child_available,
        maximumLiveHelpers=max(row['liveChildren'] for row in steady_tree),
        visible=all(row['State']['WindowVisible'] and row['State']['ChartVisible'] and
                    row['State']['ActivityVisible'] and row['State']['Tab']==2 for row in measured),
        trafficAvailable=all(not row['State']['TrafficUnavailable'] for row in measured),
        exitedNormally=json.loads((root / 'exit.json').read_text())['exitCode']==0)
    return manifest, state


def regression_counts(root):
    log = (root / 'regression-tests.log').read_text()
    # VSTest console logger supports both compact and expanded summary formats.
    counts = {}
    for field in ('Failed', 'Passed', 'Skipped', 'Total'):
        match = re.search(r'\b'+field+r'(?: tests)?:\s*([\d,]+)', log)
        if match:
            counts[field.lower()] = int(match.group(1).replace(',', ''))
    counts['exitCode'] = json.loads((root / 'test-exit.json').read_text())['exitCode']
    return counts


def audit(before_root, after_root):
    before_manifest, before = read_run(before_root)
    after_manifest, after = read_run(after_root)
    regressions = regression_counts(after_root)
    checks = dict(matchedSettings=before_manifest['settings']==after_manifest['settings'],
        fullRegressionSuite=regressions['exitCode']==0 and regressions.get('failed', 0)==0 and
                            regressions.get('passed', 0)>=1000)
    settings = after_manifest['settings']
    checks['requiredWorkload'] = settings['DataTab']==2 and settings['PerAppTrafficEnabled'] and not \
        settings['ChartPanelCollapsed'] and not settings['ActivityPanelCollapsed']
    for label, run in [('baseline', before), ('candidate', after)]:
        checks[label+'Duration'] = 1798 <= run['durationSeconds'] <= 1802
        checks[label+'OneSecondSampling'] = abs(run['samples']-run['durationSeconds']) <= 3
        checks[label+'NoGaps'] = run['gaps']==0
        checks[label+'Visible'] = run['visible']
        checks[label+'TrafficAvailable'] = run['trafficAvailable']
        checks[label+'HelperAccounting'] = run['helpersAccounted']
        checks[label+'NormalExit'] = run['exitedNormally']
        # Startup/JIT warmup alone does not fill a 30-minute retained chart.
        # Prove the actual history was filled throughout the measured window.
        checks[label+'RetainedChartWarmed'] = run['minimumResourceSamples'] >= 1799
    checks['responsive'] = after['maximumUiTickSeconds']<=2.5 and after['maximumSampleAgeSeconds']<=2.5
    checks['cpuReducedAtLeast25Percent'] = 0 < after['cpuPercentOfOneCore'] <= before['cpuPercentOfOneCore']*.75
    checks['peakMemoryWithin5Percent'] = after['peakResidentBytes'] <= before['peakResidentBytes']*1.05
    checks['finiteMeasurements'] = all(math.isfinite(run['cpuPercentOfOneCore']) for run in [before, after])
    return dict(baseline=before, candidate=after, regressions=regressions, checks=checks,
        cpuReductionPercent=(1-after['cpuPercentOfOneCore']/before['cpuPercentOfOneCore'])*100,
        peakMemoryChangePercent=(after['peakResidentBytes']/before['peakResidentBytes']-1)*100,
        passed=all(checks.values()))


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('baseline', type=Path)
    parser.add_argument('candidate', type=Path)
    args = parser.parse_args()
    result = audit(args.baseline, args.candidate)
    (args.candidate / 'acceptance-audit.json').write_text(json.dumps(result, indent=2)+'\n')
    print(json.dumps(result, indent=2))
    raise SystemExit(0 if result['passed'] else 1)

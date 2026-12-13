import importlib.util
import json
from pathlib import Path
import tempfile
import unittest


spec = importlib.util.spec_from_file_location('app_performance_audit', Path(__file__).resolve().parents[1] / 'verify-app-performance.py')
audit_module = importlib.util.module_from_spec(spec)
spec.loader.exec_module(audit_module)


class AppPerformanceAuditTests(unittest.TestCase):
    def setUp(self):
        self.temporary = tempfile.TemporaryDirectory()
        self.addCleanup(self.temporary.cleanup)
        self.root = Path(self.temporary.name)
        self.before = self.write_run('before', 40, 1000)
        self.after = self.write_run('after', 30, 1050)

    def write_run(self, name, cpu_per_second, memory):
        root = self.root / name
        (root / 'profile').mkdir(parents=True)
        settings = dict(DataTab=2, PerAppTrafficEnabled=True, ChartPanelCollapsed=False, ActivityPanelCollapsed=False)
        (root / 'manifest.json').write_text(json.dumps(dict(warmupSeconds=300, settings=settings)))
        readings = [dict(Seconds=second, CpuMilliseconds=second*cpu_per_second,
            ReapedChildCpuMilliseconds=0, ResidentBytes=memory, LatestSampleAgeSeconds=.1,
            Sampling=dict(Samples=second, Gaps=0), State=dict(WindowVisible=True,
            ChartVisible=True, ActivityVisible=True, Tab=2, TrafficUnavailable=False,
            ResourceSamples=1800, ConnectionSamples=1800, HistoryMemoryLimited=False)) for second in range(300, 2101)]
        (root / 'profile' / 'diagnostic-samples.json').write_text(json.dumps(readings))
        tree = [dict(seconds=second, residentBytes=memory, liveChildCpuMilliseconds=0, liveChildren=0)
                for second in range(300, 2101, 15)]
        (root / 'progress.jsonl').write_text('\n'.join(json.dumps(row) for row in tree))
        (root / 'exit.json').write_text(json.dumps(dict(exitCode=0)))
        (root / 'test-exit.json').write_text(json.dumps(dict(exitCode=0)))
        (root / 'regression-tests.log').write_text('Passed! - Failed: 0, Passed: 1,034, Skipped: 1, Total: 1,035\n')
        return root

    def change_readings(self, change):
        path = self.after / 'profile' / 'diagnostic-samples.json'
        readings = json.loads(path.read_text())
        for row in readings:
            change(row)
        path.write_text(json.dumps(readings))

    def test_accepts_exact_cpu_and_memory_boundaries(self):
        result = audit_module.audit(self.before, self.after)
        self.assertTrue(result['passed'])
        self.assertEqual(25, result['cpuReductionPercent'])
        self.assertEqual(1034, result['regressions']['passed'])

    def test_rejects_cpu_savings_obtained_by_reducing_sampling_cadence(self):
        self.change_readings(lambda row: row['Sampling'].update(Samples=int(row['Seconds']*.75)))
        result = audit_module.audit(self.before, self.after)
        self.assertFalse(result['passed'])
        self.assertFalse(result['checks']['candidateOneSecondSampling'])

    def test_rejects_a_measured_window_with_partly_empty_retained_charts(self):
        self.change_readings(lambda row: row['State'].update(ResourceSamples=min(1800, int(row['Seconds']))))
        result = audit_module.audit(self.before, self.after)
        self.assertFalse(result['passed'])
        self.assertFalse(result['checks']['candidateRetainedChartWarmed'])

    def test_rejects_missing_helper_accounting(self):
        self.change_readings(lambda row: row.update(ReapedChildCpuMilliseconds=None))
        self.assertFalse(audit_module.audit(self.before, self.after)['checks']['candidateHelperAccounting'])

    def test_rejects_focused_tests_as_full_regression_evidence(self):
        (self.after / 'regression-tests.log').write_text('Passed! - Failed: 0, Passed: 50, Skipped: 0, Total: 50\n')
        self.assertFalse(audit_module.audit(self.before, self.after)['checks']['fullRegressionSuite'])

    def test_reads_expanded_vstest_summary(self):
        (self.after / 'regression-tests.log').write_text('Total tests: 1035\n     Passed: 1034\n    Skipped: 1\n')
        self.assertTrue(audit_module.audit(self.before, self.after)['passed'])

    def test_excludes_post_measurement_profiler_cpu_memory_and_gaps(self):
        manifest_path = self.after / 'manifest.json'
        manifest = json.loads(manifest_path.read_text())
        manifest['measurementEndSeconds'] = 2100
        manifest_path.write_text(json.dumps(manifest))
        def contaminate_tail(row):
            if row['Seconds'] >= 2100:
                row.update(CpuMilliseconds=10_000_000, ResidentBytes=10_000_000)
                row['Sampling']['Gaps'] = 10
        self.change_readings(contaminate_tail)
        result = audit_module.audit(self.before, self.after)
        self.assertTrue(result['passed'])
        self.assertEqual(1799, result['candidate']['durationSeconds'])
        self.assertEqual(1050, result['candidate']['peakResidentBytes'])

    def test_rejects_excess_memory_and_gaps_even_with_fast_cpu(self):
        self.change_readings(lambda row: row.update(ResidentBytes=1051) or row['Sampling'].update(Gaps=int(row['Seconds']>=600)))
        checks = audit_module.audit(self.before, self.after)['checks']
        self.assertFalse(checks['peakMemoryWithin5Percent'])
        self.assertFalse(checks['candidateNoGaps'])

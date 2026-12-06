"""Record real Mac evidence and consume it with the source-free CLI readers."""
import argparse
import json
import os
import signal
import subprocess
import tempfile
import time
from pathlib import Path


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument('--cli', type=Path, required=True)
    cli = str(parser.parse_args().cli.resolve())
    with tempfile.TemporaryDirectory(prefix='MacMon recording smoke ') as directory:
        folder = Path(directory)

        def query(*args, ok=True):
            result = subprocess.run([cli, *args, '--format', 'json'], cwd=directory, capture_output=True, text=True, timeout=35)
            if ok:
                assert result.returncode == 0, result.stderr
            return result, json.loads(result.stdout)

        bounded = folder / 'bounded.mmincident'
        _, summary = query('record', '--duration', '2', '--traffic', '--events', '--output', str(bounded))
        assert summary['status'] == 'ok' and summary['data']['observations'] >= 2
        assert bounded.stat().st_mode & 0o777 == 0o600
        _, saved = query('incidents', 'read', '--file', str(bounded), '--top', '3')
        assert saved['status'] == 'ok' and saved['data']['totalObservations'] == summary['data']['observations']
        assert len(saved['data']['eventCoverage']) == 2
        assert all(p['identity']['domain'] == 'UnixMicroseconds' for point in saved['data']['points'] for p in point['processes'])
        _, diagnosis = query('diagnose', '--incident-file', str(bounded))
        assert diagnosis['status'] == 'ok' and diagnosis['data']['source'] == 'savedIncident'
        csv = folder / 'bounded.csv'
        query('export', '--source', 'incident', '--file', str(bounded), '--kind', 'processes', '--output', str(csv))
        assert csv.stat().st_size > 0
        print('Bounded native recording, private file, saved readers, diagnosis and CSV: passed')

        triggered = folder / 'triggered.mmincident'
        _, summary = query('record', '--duration', '5', '--metric', 'Cpu', '--threshold', '0', '--for', '1',
                           '--before', '1', '--after', '1', '--output', str(triggered))
        assert summary['data']['mode'] == 'threshold' and summary['data']['triggerUtc'] is not None
        _, saved = query('incidents', 'read', '--file', str(triggered))
        assert saved['data']['savedTriggerAvailable']
        print('Native threshold, peak selection and pre/post evidence: passed')

        preserved = folder / 'preserved.mmincident'
        preserved.write_text('existing evidence')
        result, timeout = query('record', '--duration', '1', '--threshold', '100', '--for', '300',
                                '--after', '0', '--overwrite', '--output', str(preserved), ok=False)
        assert result.returncode != 0 and timeout['status'] == 'notTriggered'
        assert preserved.read_text() == 'existing evidence'
        process = subprocess.Popen([cli, 'record', '--duration', '30', '--overwrite', '--output', str(preserved), '--format', 'json'],
                                   cwd=directory, stdout=subprocess.PIPE, stderr=subprocess.PIPE, text=True)
        try:
            # The previous timeout left the persistent writer lock. Wait for native startup, then cancel.
            time.sleep(1)
            process.send_signal(signal.SIGINT)
            process.communicate(timeout=15)
            assert process.returncode == 130, process.returncode
            assert preserved.read_text() == 'existing evidence'
        finally:
            if process.poll() is None:
                process.kill()
                process.communicate()
        assert not list(folder.glob('.macmon-recording-*'))
        print('No-trigger and Ctrl+C preserve destination and clean staging: passed')


if __name__ == '__main__':
    main()

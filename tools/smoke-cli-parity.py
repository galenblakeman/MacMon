"""Exercise completed CLI workflows from outside the checkout with disposable evidence."""
import argparse
import base64
import csv
import io
import json
import subprocess
import tempfile
from pathlib import Path


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument('--cli', required=True, type=Path)
    cli = parser.parse_args().cli.resolve()
    with tempfile.TemporaryDirectory(prefix='MacMon CLI parity ') as directory:
        folder = Path(directory)

        def run(*args, code=0):
            result = subprocess.run([str(cli), *args], cwd=directory, capture_output=True, text=True, timeout=45)
            assert result.returncode == code, (args, result.returncode, result.stderr, result.stdout)
            return result.stdout

        settings = folder / 'preferences.json'
        data = json.loads(run('settings', 'set', '--settings', str(settings), '--top', '15', '--network', 'true', '--traffic-seconds', '60', '--format', 'json'))
        assert data['status'] == 'ok'
        private = json.loads(settings.read_text())
        assert private['top'] == 15 and private['trafficEnabled'] and private['trafficSeconds'] == 60

        run('incident', 'watch', str(folder), '--metric', 'Cpu', '--threshold', '0', '--for', '1',
            '--before', '0', '--after', '0', '--cooldown', '0', '--max-captures', '2', '--keep', '1', '--traffic', '--maximum-seconds', '30')
        captures = list(folder.glob('*.mmincident'))
        assert len(captures) == 1
        source = captures[0]
        companion = Path(str(source) + '.cli-evidence.json.gz')
        assert companion.exists() and companion.stat().st_mode & 0o777 == 0o600
        peak = json.loads(run('incident', 'inspect', str(source), '--peak', '--format', 'json'))
        assert peak['status'] == 'ok' and peak['data']['peak'] is not None
        nearest = json.loads(run('incident', 'inspect', str(source), '--at', peak['data']['selectedUtc'], '--format', 'json'))
        assert nearest['data']['selectedUtc'] == peak['data']['selectedUtc']
        duplicate = folder / 'copy.mmincident'
        duplicate.write_bytes(source.read_bytes())
        comparison = json.loads(run('incident', 'compare', str(source), str(duplicate), '--format', 'json'))
        assert comparison['status'] == 'ok' and comparison['data']['peakChange'] == 0
        for kind in ('resources', 'processes', 'usage', 'jobs', 'connections', 'traffic'):
            destination = folder / (kind + '.csv')
            report = json.loads(run('export', '--source', 'incident', '--file', str(source), '--kind', kind,
                                    '--output', str(destination), '--format', 'json'))
            assert report['status'] == 'ok', (kind, report)
            rows = list(csv.DictReader(io.StringIO(destination.read_text(encoding='utf-8-sig'))))
            assert rows, kind
            assert not any('address' in key and any(row[key] for row in rows) for key in rows[0]), kind
        print('Continuous capture, owned retention, inspection/comparison and all six saved exports: passed')

        helper = cli.parent / 'MacMonCliUpdateVerifier'
        key = bytes.fromhex('d75a980182b10ab7d54bfed3c964073a0ee172f3daa62325af021a68f707511a')
        signature = bytes.fromhex('e5564300c360ac729086e2cc806e828a84877f1eb8e5d974d873e065224901555fb8821590a33bacc61e39701cf9b46bd25bf5f0595bbe24655141438e7a100b')
        payload = folder / 'signature-test'
        payload.write_bytes(b'')
        args = [str(helper), base64.b64encode(key).decode(), base64.b64encode(signature).decode(), str(payload)]
        assert subprocess.run(args, cwd=directory).returncode == 0
        payload.write_bytes(b'changed')
        assert subprocess.run(args, cwd=directory).returncode == 1
        print('Published native Ed25519 verifier accepts RFC8032 and rejects changed bytes: passed')


if __name__ == '__main__':
    main()

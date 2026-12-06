"""Exercise read-only native CLI and MCP hosts from a directory outside the checkout."""
import argparse
import csv
import io
from datetime import datetime, timedelta, timezone
import asyncio
import json
import queue
import subprocess
import tempfile
import threading
from pathlib import Path


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument('--cli', required=True, type=Path)
    parser.add_argument('--mcp', required=True, type=Path)
    args = parser.parse_args()
    cli, mcp = args.cli.resolve(), args.mcp.resolve()
    with tempfile.TemporaryDirectory(prefix='MacMon host smoke ') as directory:
        inventory = None
        for command in ['snapshot', 'processes', 'connections', 'jobs', 'hardware', 'usage', 'sample', 'devices']:
            command_args = [str(cli), command, '--format', 'json']
            if command in ('usage', 'sample'):
                command_args += ['--duration', '1']
            completed = subprocess.run(command_args, cwd=directory, capture_output=True, text=True, timeout=30)
            if completed.returncode:
                raise RuntimeError(f'{command} failed: {completed.stderr}')
            report = json.loads(completed.stdout)
            assert report['schemaVersion'] == 1 and report['status'] == 'ok', command
            if command == 'snapshot':
                assert report['freshness'] == 'current' and report['data']['processes']
            if command == 'connections':
                assert not report['data']['endpointsIncluded']
                assert all(c['localAddress'] is None and c['localPort'] is None for c in report['data']['connections'])
            if command == 'devices':
                inventory = report['data']
            print(f'CLI {command}: passed')

        for grouped in (False, True):
            command = [str(cli), 'processes', '--format', 'csv', '--top', '5'] + (['--group'] if grouped else [])
            completed = subprocess.run(command, cwd=directory, capture_output=True, text=True, timeout=30)
            assert completed.returncode == 0, completed.stderr
            rows = list(csv.DictReader(io.StringIO(completed.stdout)))
            assert rows and rows[0]['query_status'] == 'ok' and rows[0]['row_present'] == 'true'
            if grouped:
                assert len(rows[0]['group_id']) == 64 and int(rows[0]['member_count']) >= 1
                assert 'identity_pid' not in rows[0]
            else:
                assert rows[0]['identity_domain'] == 'UnixMicroseconds' and int(rows[0]['identity_pid']) > 0
            assert all('image_path' not in key for key in rows[0])
        print('CLI individual/grouped CSV, identities and raw-unit schema: passed')
        completed = subprocess.run([str(cli), 'jobs', '--format', 'csv', '--top', '1'], cwd=directory,
                                   capture_output=True, text=True, timeout=30)
        rows = list(csv.DictReader(io.StringIO(completed.stdout)))
        assert completed.returncode == 0 and rows[0]['query_freshness'] == 'recentObservation'
        print('CLI CSV windowed jobs acquisition metadata: passed')
        destination = Path(directory) / 'preserved.csv'
        destination.write_text('preserved destination')
        missing_export = subprocess.run([str(cli), 'export', '--file', str(Path(directory) / 'missing-history.gz'),
                                        '--output', str(destination), '--format', 'json'], cwd=directory,
                                       capture_output=True, text=True, timeout=30)
        assert missing_export.returncode != 0 and json.loads(missing_export.stdout)['status'] == 'unavailable'
        assert destination.read_text() == 'preserved destination' and not list(Path(directory).glob('*.tmp'))
        print('CLI missing-source export preserves destination: passed')

        missing_selection = subprocess.run([str(cli), 'snapshot', '--disk', 'missing-smoke-disk', '--interface', 'missing-smoke-interface',
                                            '--gpu', 'missing-smoke-gpu', '--format', 'json'], cwd=directory,
                                           capture_output=True, text=True, timeout=30)
        selected = json.loads(missing_selection.stdout)['data']['system']
        assert selected['diskEstimatedActivityPercent'] is None and selected['receiveBytesPerSecond'] is None and selected['gpuDevicePercent'] is None
        assert selected['selection']['diskId'] == 'missing-smoke-disk'
        print('CLI missing manual selections do not fall back: passed')

        for command, extra in [('sensors', ['--wait', '3']), ('traffic', ['--duration', '1'])]:
            completed = subprocess.run([str(cli), command, '--format', 'json'] + extra, cwd=directory,
                                       capture_output=True, text=True, timeout=30)
            observed = json.loads(completed.stdout)
            assert observed['status'] in ('ok', 'warmingUp', 'unavailable'), command
            if observed['data'] is not None:
                if command == 'sensors':
                    assert observed['data'].get('status') is not None
                else:
                    assert observed['data']['sessionId'] != '00000000-0000-0000-0000-000000000000'
            print(f'CLI {command} native availability contract: passed ({observed["status"]})')

        process = subprocess.Popen([str(mcp)], cwd=directory, stdin=subprocess.PIPE, stdout=subprocess.PIPE,
                                   stderr=subprocess.PIPE, text=True, bufsize=1)
        lines, errors = queue.Queue(), []

        def read_stdout():
            for line in process.stdout:
                lines.put(line)
            lines.put(None)

        def read_stderr():
            for line in process.stderr:
                errors.append(line)

        threading.Thread(target=read_stdout, daemon=True).start()
        threading.Thread(target=read_stderr, daemon=True).start()

        def request(identifier, method, params):
            process.stdin.write(json.dumps(dict(jsonrpc='2.0', id=identifier, method=method, params=params)) + '\n')
            process.stdin.flush()
            while True:
                line = lines.get(timeout=25)
                if line is None:
                    raise RuntimeError('MCP closed stdout: ' + ''.join(errors))
                message = json.loads(line)  # Any non-protocol stdout fails this smoke.
                if 'id' not in message:
                    continue
                assert message['id'] == identifier and 'error' not in message, message
                return message['result']

        try:
            initialized = request(1, 'initialize', dict(protocolVersion='2025-06-18', capabilities={},
                                  clientInfo=dict(name='MacMon native smoke', version='1')))
            assert initialized['protocolVersion']
            process.stdin.write('{"jsonrpc":"2.0","method":"notifications/initialized"}\n')
            process.stdin.flush()
            tools = request(2, 'tools/list', {})['tools']
            expected = {'get_system_snapshot', 'list_processes', 'get_process_details', 'get_network_connections',
                        'get_hardware_info', 'get_usage', 'list_jobs', 'sample_performance', 'get_usage_history',
                        'get_resource_trends', 'list_incident_bundles', 'read_incident_bundle', 'get_monitored_devices',
                        'get_hardware_sensors', 'get_process_network_traffic', 'get_detailed_history',
                        'get_historical_events', 'diagnose_system'}
            assert {tool['name'] for tool in tools} == expected
            assert all(tool['annotations']['readOnlyHint'] and tool['outputSchema'] for tool in tools)
            for identifier, name in enumerate(['get_system_snapshot', 'list_processes', 'get_network_connections',
                                               'get_hardware_info', 'get_usage', 'list_jobs', 'sample_performance'], 3):
                arguments = {'durationSeconds': 1} if name == 'sample_performance' else {}
                result = request(identifier, 'tools/call', dict(name=name, arguments=arguments))
                assert not result.get('isError') and result['structuredContent']['status'] == 'ok', name
                assert len(json.dumps(result).encode()) <= 256 * 1024
                print(f'MCP {name}: passed')
            detail = request(10, 'tools/call', dict(name='get_process_details', arguments={'pid': process.pid}))
            identity = detail['structuredContent']['data']['identity']
            assert identity['domain'] == 'UnixMicroseconds'
            matched = request(11, 'tools/call', dict(name='get_process_details', arguments={
                'pid': process.pid, 'expectedStartToken': identity['startToken'], 'expectedDomain': identity['domain']}))
            assert matched['structuredContent']['status'] == 'ok'
            mismatch = request(12, 'tools/call', dict(name='get_process_details', arguments={
                'pid': process.pid, 'expectedStartToken': str(int(identity['startToken']) + 1),
                'expectedDomain': identity['domain']}))
            assert mismatch['isError'] and mismatch['structuredContent']['status'] == 'identityMismatch'
            assert mismatch['structuredContent']['data'] is None
            print('MCP get_process_details and lifetime mismatch: passed')
            missing = str(Path(directory) / 'absent')
            saved_queries = [
                ('get_usage_history', dict(startDate='2026-12-05', endDate='2026-12-05', filePath=missing + '.json')),
                ('get_resource_trends', dict(metric='Cpu', filePath=missing + '.json.gz')),
                ('list_incident_bundles', dict(folder=missing)),
                ('read_incident_bundle', dict(filePath=missing + '.mmincident')),
            ]
            for identifier, (name, arguments) in enumerate(saved_queries, 13):
                result = request(identifier, 'tools/call', dict(name=name, arguments=arguments))
                saved = result['structuredContent']
                assert saved['status'] == 'unavailable' and saved['freshness'] == 'historical', name
                assert saved['data'] is None and saved['isGap'], name
                print(f'MCP {name} missing evidence: passed')
            now = datetime.now(timezone.utc)
            start, end = (now - timedelta(minutes=5)).isoformat(), now.isoformat()
            for identifier, name, arguments in [
                (40, 'get_detailed_history', dict(startUtc=start, endUtc=end, filePath=missing + '.mmh.gz')),
                (41, 'diagnose_system', dict(incidentPath=missing + '.mmincident')),
            ]:
                result = request(identifier, 'tools/call', dict(name=name, arguments=arguments))['structuredContent']
                assert result['status'] == 'unavailable' and result['freshness'] == 'historical' and result['isGap'], name
                print(f'MCP {name} missing evidence: passed')
            events = request(42, 'tools/call', dict(name='get_historical_events', arguments=dict(startUtc=start, endUtc=end)))['structuredContent']
            assert events['status'] in ('ok', 'unavailable') and events['data'] is not None
            assert {row['source'] for row in events['data']['coverage']} == {'diagnosticReports', 'unifiedLog'}
            assert all('message' not in row and 'reason' not in row and 'path' not in row for row in events['data']['events'])
            print('MCP native historical event coverage and text omission: passed')
            diagnosis_result = request(43, 'tools/call', dict(name='diagnose_system', arguments=dict(includeNames=False)))
            diagnosis = diagnosis_result['structuredContent']
            assert diagnosis['status'] == 'ok' and diagnosis['freshness'] == 'recentObservation'
            assert diagnosis['data']['source'] == 'liveSampling' and diagnosis['data']['measurements']
            assert all(row['name'] == '' for row in diagnosis['data']['processes'])
            assert len(json.dumps(diagnosis_result).encode()) <= 256 * 1024
            print('MCP live Mac diagnosis and name omission: passed')
            for command, extra in [
                ('history', ['--start-utc', start, '--end-utc', end, '--file', missing + '.mmh.gz']),
                ('events', ['--start-utc', start, '--end-utc', end, '--hide-names']),
                ('diagnose', ['--incident-file', missing + '.mmincident']),
            ]:
                completed = subprocess.run([str(cli), command, '--format', 'json'] + extra, cwd=directory,
                                           capture_output=True, text=True, timeout=30)
                report = json.loads(completed.stdout)
                assert report['freshness'] == 'historical' and report['status'] in ('ok', 'unavailable'), command
                if command == 'events':
                    assert all(row['application'] is None for row in report['data']['events'])
                else:
                    assert report['status'] == 'unavailable' and report['data'] is None
                print(f'CLI {command} evidence contract: passed')
            assert not list(Path(directory).glob('absent*')), 'Historical reads created files'
            devices = request(17, 'tools/call', dict(name='get_monitored_devices', arguments={}))
            assert devices['structuredContent']['status'] == 'ok'
            for identifier, name in enumerate(['get_hardware_sensors', 'get_process_network_traffic'], 18):
                disabled = request(identifier, 'tools/call', dict(name=name, arguments={}))['structuredContent']
                assert disabled['status'] == 'disabled' and disabled['freshness'] == 'notRequested'
            print('MCP devices and disabled opt-in contracts: passed')
            process.stdin.close()
            assert process.wait(timeout=10) == 0
            while not lines.empty():
                line = lines.get_nowait()
                if line is not None:
                    json.loads(line)
            print('MCP discovery, protocol-only stdout, and EOF shutdown: passed')
        finally:
            if process.poll() is None:
                process.kill()
                process.wait(timeout=5)
        asyncio.run(check_enabled_mcp(mcp, directory, inventory))


async def check_enabled_mcp(executable, directory, inventory):
    arguments = [str(executable), '--sensors', '--traffic']
    physical = next((disk['id'] for disk in inventory['disks'] if 'APPLE SSD' in disk['name']), None)
    if physical:
        arguments += ['--disk', physical]
    for option, key in [('--interface', 'observedInterfaceId'), ('--gpu', 'observedGpuId')]:
        if inventory[key]:
            arguments += [option, inventory[key]]
    process = await asyncio.create_subprocess_exec(*arguments, cwd=directory, stdin=asyncio.subprocess.PIPE,
                                                   stdout=asyncio.subprocess.PIPE, stderr=asyncio.subprocess.PIPE)
    errors = asyncio.create_task(process.stderr.read())

    async def request(identifier, method, params):
        process.stdin.write((json.dumps(dict(jsonrpc='2.0', id=identifier, method=method, params=params)) + '\n').encode())
        await process.stdin.drain()
        while True:
            line = await asyncio.wait_for(process.stdout.readline(), timeout=25)
            assert line, 'Enabled MCP closed stdout'
            message = json.loads(line)
            if 'id' not in message:
                continue
            assert message['id'] == identifier and 'error' not in message, message
            return message['result']

    try:
        await request(1, 'initialize', dict(protocolVersion='2025-06-18', capabilities={},
                      clientInfo=dict(name='MacMon enabled features smoke', version='1')))
        process.stdin.write(b'{"jsonrpc":"2.0","method":"notifications/initialized"}\n')
        await process.stdin.drain()
        devices = (await request(2, 'tools/call', dict(name='get_monitored_devices', arguments={})))['structuredContent']
        assert devices['status'] == 'ok'
        assert devices['data']['requested']['sensors'] and devices['data']['requested']['traffic']
        if physical:
            assert devices['data']['requested']['diskId'] == physical
        sensors = (await request(3, 'tools/call', dict(name='get_hardware_sensors', arguments={'waitSeconds': 3})))['structuredContent']
        assert sensors['status'] in ('ok', 'warmingUp', 'unavailable') and sensors['data'] is not None
        if physical:
            assert sensors['data']['primaryDisk']['deviceId'] == physical
        traffic = (await request(4, 'tools/call', dict(name='get_process_network_traffic', arguments={'durationSeconds': 1})))['structuredContent']
        assert traffic['status'] in ('ok', 'warmingUp', 'unavailable') and traffic['data'] is not None
        assert traffic['data']['sessionId'] != '00000000-0000-0000-0000-000000000000'
        assert 'all interfaces' in traffic['data']['scope']
        for entry in traffic['data']['processes']:
            assert entry['identity']['domain'] == 'UnixMicroseconds'
            assert 'imagePath' not in entry and 'localAddress' not in entry
        process.stdin.close()
        assert await asyncio.wait_for(process.wait(), timeout=10) == 0
        await errors
        print(f'Enabled MCP selections, sensors and source-owned traffic: passed ({sensors["status"]}, {traffic["status"]})')
    finally:
        if process.returncode is None:
            process.kill()
            await process.wait()
        await errors


if __name__ == '__main__':
    main()

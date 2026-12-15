"""Exercise native CLI and MCP monitoring/opt-in recording hosts from a directory outside the checkout."""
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


def check_background(report):
    assert report['status'] in ('ok', 'notObserved', 'unavailable'), report
    assert report['freshness'] == 'historical'
    if report['data'] is not None:
        data = report['data']
        assert data['source'] == 'Background'
        assert data['scope'] == 'This account; machine resources'
        assert data['metric'] == 'Cpu' and len(data['points']) <= 120
        assert 'processes' not in data
    else:
        assert report['isGap']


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

        completed = subprocess.run([str(cli), 'trends', '--source', 'background', '--metric', 'Cpu',
                                    '--hours', '168', '--format', 'json'], cwd=directory,
                                   capture_output=True, text=True, timeout=30)
        background = json.loads(completed.stdout)
        check_background(background)
        assert completed.returncode == (0 if background['status'] == 'ok' else 1)
        print(f'CLI committed background history: passed ({background["status"]})')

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
                line = lines.get(timeout=40)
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
                        'get_historical_events', 'diagnose_system', 'get_recorder_status',
                        'get_resource_trend_summary', 'get_performance_history', 'record_incident',
                        'compare_incident_bundles', 'start_incident_watch', 'get_incident_watch_status', 'stop_incident_watch'}
            assert {tool['name'] for tool in tools} == expected
            assert all(tool['annotations']['readOnlyHint'] == (tool['name'] not in
                       {'record_incident', 'start_incident_watch', 'stop_incident_watch'}) and tool['outputSchema'] for tool in tools)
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
            background = request(44, 'tools/call', dict(name='get_resource_trends', arguments=dict(
                metric='Cpu', hours=168, source='Background')))['structuredContent']
            check_background(background)
            rejected = request(45, 'tools/call', dict(name='get_resource_trends', arguments=dict(
                metric='Cpu', source='Background', filePath=missing + '.json.gz')))['structuredContent']
            assert rejected['status'] == 'invalidInput' and rejected['data'] is None
            print(f'MCP committed background history and source/file exclusion: passed ({background["status"]})')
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
            minute_end = datetime.now(timezone.utc).replace(second=0, microsecond=0)
            for identifier, name, arguments in [
                (50, 'get_recorder_status', dict(filePath=missing + '.json.gz')),
                (51, 'get_resource_trend_summary', dict(metrics=['Cpu', 'Gpu'],
                     startUtc=(minute_end - timedelta(hours=1)).isoformat(), endUtc=minute_end.isoformat(), filePath=missing + '.json.gz')),
            ]:
                report = request(identifier, 'tools/call', dict(name=name, arguments=arguments))['structuredContent']
                assert report['status'] == 'unavailable' and report['freshness'] == 'historical', name
            retained = request(52, 'tools/call', dict(name='get_performance_history', arguments={}))['structuredContent']
            assert retained['status'] == 'ok' and retained['data']['points']
            assert len(retained['data']['points']) <= 120
            incident_file = Path(directory) / 'mcp-capture.mmincident'
            recorded = request(53, 'tools/call', dict(name='record_incident', arguments=dict(filePath=str(incident_file), durationSeconds=1)))['structuredContent']
            assert recorded['status'] == 'ok' and incident_file.exists()
            assert str(Path(directory)) not in json.dumps(recorded)
            preserved = incident_file.read_bytes()
            duplicate = request(54, 'tools/call', dict(name='record_incident', arguments=dict(filePath=str(incident_file), durationSeconds=1)))['structuredContent']
            assert duplicate['status'] == 'unavailable' and incident_file.read_bytes() == preserved
            second_file = Path(directory) / 'mcp-second.mmincident'
            second_file.write_bytes(preserved)
            compared = request(55, 'tools/call', dict(name='compare_incident_bundles', arguments=dict(firstPath=str(incident_file), secondPath=str(second_file))))['structuredContent']
            assert compared['status'] == 'ok' and compared['data']['peakChange'] == 0
            started = request(56, 'tools/call', dict(name='start_incident_watch', arguments=dict(folder=directory, metric='Cpu', threshold=100, holdSeconds=1, maximumSeconds=30)))['structuredContent']
            assert started['status'] == 'ok' and started['data']['status'] == 'running'
            state = request(57, 'tools/call', dict(name='get_incident_watch_status', arguments={}))['structuredContent']
            assert state['data']['status'] == 'running' and directory not in json.dumps(state)
            stopped = request(58, 'tools/call', dict(name='stop_incident_watch', arguments={}))['structuredContent']
            assert stopped['data']['status'] == 'stopped' and stopped['data']['savedCount'] == 0
            print('MCP recorder status, summaries, retained history, recording, comparison and session watch lifecycle: passed')
            for identifier, metric, target, unit in [
                (60, 'ProcessCpu', str(process.pid), 'percentOfMachineCapacity'),
                (61, 'ApplicationMemory', str(mcp), 'residentMiB'),
            ]:
                scoped_file = Path(directory) / (metric + '.mmincident')
                arguments = dict(filePath=str(scoped_file), metric=metric, target=target, threshold=0,
                                 holdSeconds=1, durationSeconds=5)
                if metric == 'ProcessCpu':
                    arguments.update(expectedStartToken=identity['startToken'], expectedDomain=identity['domain'])
                scoped = request(identifier, 'tools/call', dict(name='record_incident', arguments=arguments))['structuredContent']
                assert scoped['status'] == 'ok' and scoped_file.exists(), (metric, scoped)
                assert scoped['data']['metric'] == metric and scoped['data']['unit'] == unit
                assert directory not in json.dumps(scoped)
                print(f'MCP native {metric} capture, units and target privacy: passed')
            scoped_invalid = request(62, 'tools/call', dict(name='record_incident', arguments=dict(
                filePath=str(Path(directory) / 'no-traffic.mmincident'), metric='ApplicationNetwork', target=str(mcp), threshold=1)))['structuredContent']
            assert scoped_invalid['status'] == 'invalidInput'
            jobs_report = request(63, 'tools/call', dict(name='list_jobs', arguments=dict(limit=200)))['structuredContent']
            native_jobs = [job for job in jobs_report['data']['jobs'] if job['identity'] is not None]
            assert native_jobs, 'No verified caller-context job available for native watch smoke'
            native_jobs.sort(key=lambda job: not any(name in job['label'] for name in ('cfprefsd', 'distnoted', '.lsd')))
            job_file = Path(directory) / 'native-job-memory.mmincident'
            job_capture = request(67, 'tools/call', dict(name='record_incident', arguments=dict(
                filePath=str(job_file), metric='JobMemory', target=native_jobs[0]['label'], threshold=0,
                holdSeconds=6, durationSeconds=12)))['structuredContent']
            assert job_capture['status'] == 'ok' and job_file.exists(), job_capture
            assert job_capture['data']['metric'] == 'JobMemory' and job_capture['data']['unit'] == 'residentMiB'
            assert native_jobs[0]['label'] not in json.dumps(job_capture)
            print('MCP native launchd host capture across inventory refresh: passed')
            job_watch = request(64, 'tools/call', dict(name='start_incident_watch', arguments=dict(
                folder=directory, metric='JobMemory', target=native_jobs[0]['label'], threshold=1048576,
                holdSeconds=1, maximumSeconds=30)))['structuredContent']
            assert job_watch['status'] == 'ok' and job_watch['data']['status'] == 'running'
            # Give asynchronous preparation time to bind the native bootstrap context.
            import time
            time.sleep(2)
            job_status = request(65, 'tools/call', dict(name='get_incident_watch_status', arguments={}))['structuredContent']
            assert job_status['data']['status'] == 'running' and job_status['data']['savedCount'] == 0
            assert directory not in json.dumps(job_status) and native_jobs[0]['label'] not in json.dumps(job_status)
            job_stop = request(66, 'tools/call', dict(name='stop_incident_watch', arguments={}))['structuredContent']
            assert job_stop['data']['status'] == 'stopped' and job_stop['data']['savedCount'] == 0
            print('MCP native launchd job rule, session state, stop and target privacy: passed')
            shutdown_watch = request(59, 'tools/call', dict(name='start_incident_watch', arguments=dict(folder=directory, metric='Cpu', threshold=100, holdSeconds=1, maximumSeconds=30)))['structuredContent']
            assert shutdown_watch['data']['status'] == 'running'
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

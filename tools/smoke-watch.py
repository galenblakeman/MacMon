"""Exercise watch navigation, resize, Q and Ctrl+C in a real macOS PTY."""
import argparse
import json
from datetime import datetime, timedelta, timezone
import subprocess
import tempfile
import errno
import fcntl
import os
import pty
import re
import select
import signal
import struct
import termios
import time
from pathlib import Path


def run(executable, interrupt=False, settings=None, restore=False, recording=None):
    pid, master = pty.fork()
    if pid == 0:
        os.environ['TERM'] = 'xterm-256color'
        os.environ['NO_COLOR'] = '1'
        args = [str(executable), 'watch', '--no-color', '--sensors', '--traffic']
        args += ['--settings', str(settings)] if settings is not None else ['--no-settings']
        if recording is not None:
            args += ['--record-directory', str(recording), '--checkpoint-interval', '1']
        if not restore:
            args += ['--top', '50']
        os.execv(str(executable), args)
    transcript = bytearray()
    reaped = False

    def resize(rows, columns):
        fcntl.ioctl(master, termios.TIOCSWINSZ, struct.pack('HHHH', rows, columns, 0, 0))
        os.kill(pid, signal.SIGWINCH)

    def expect(text, start=0, timeout=20):
        deadline = time.monotonic() + timeout
        while text.encode() not in transcript[start:]:
            if time.monotonic() >= deadline:
                plain = re.sub(r'\x1b\[[0-?]*[ -/]*[@-~]', '', transcript.decode('utf-8', errors='replace'))
                pin_status = re.findall(r'Pins [^\r\n]*', plain)[-2:]
                raise AssertionError(f'Watch did not display {text!r}; recent pin status: {pin_status!r}')
            if select.select([master], [], [], 0.1)[0]:
                try:
                    data = os.read(master, 65536)
                except OSError as error:
                    if error.errno != errno.EIO:
                        raise
                    data = b''
                if not data:
                    raise AssertionError(f'Watch exited before {text!r}')
                transcript.extend(data)

    def key(value, expected):
        start = len(transcript)
        os.write(master, value)
        expect(expected, start)

    try:
        resize(28, 100)
        expect('LIVE')
        if restore:
            expect('Specification')
            key(b'\x1bOP', 'Sort Memory')
            expect('Pins 1')
            key(b'g', 'grouped')
            expect('Pins 1')
            os.write(master, b'q')
        elif not interrupt:
            key(b's', 'Sort Memory')
            key(b'p', 'Pins 1')
            key(b'n', 'pinned only on')
            key(b'n', 'pinned only off')
            key(b'g', 'grouped')
            key(b'p', 'Pins 1')
            key(b'g', 'individual')
            key(b'/dotnet\r', 'Filter: dotnet')
            key(b' ', 'DISPLAY PAUSED')
            if recording is not None:
                def observations():
                    now = datetime.now(timezone.utc)
                    result = subprocess.run([str(executable), 'history', '--file', str(recording / 'cli-history.mmh.gz'),
                                             '--start-utc', (now - timedelta(minutes=5)).isoformat(),
                                             '--end-utc', (now + timedelta(seconds=1)).isoformat(), '--limit', '1', '--format', 'json'],
                                            capture_output=True, text=True, timeout=10, check=True)
                    return json.loads(result.stdout)['data']['matchingObservations']
                before = observations()
                deadline = time.monotonic() + 10
                while observations() <= before:
                    assert time.monotonic() < deadline, 'Recording stopped while display was paused'
                    time.sleep(.2)
            key(b' ', 'LIVE')
            key(b'\r', 'Name:')
            key(b'\x1b', 'Sort Memory')
            key(b'[', 'HISTORY')
            key(b' ', 'LIVE')
            key(b't', 'Top All')
            key(b'\x1b[C', 'more columns')
            key(b'\x1bOR', 'Socket observations')
            key(b'\x1bOS', 'Observed by this watch session')
            key(b'\x1b[17~', 'Traffic · last 5 min')
            key(b'r', 'last 30 min')
            key(b'b', 'Traffic off')
            key(b'b', 'Traffic on')
            key(b'\x1bOQ', "Caller's bootstrap context")
            key(b'\x1b[15~', 'Specification')
            key(b'?', 'keyboard help')
            key(b'?', 'Specification')
            resize(6, 20)
            expect('enlarge', len(transcript) - 1)
            start = len(transcript)
            resize(28, 100)
            expect('Specification', start)
            os.write(master, b'q')
        else:
            os.write(master, b'\x03')
        deadline = time.monotonic() + 10
        status = None
        while time.monotonic() < deadline:
            if select.select([master], [], [], 0.1)[0]:
                try:
                    data = os.read(master, 65536)
                except OSError as error:
                    if error.errno != errno.EIO:
                        raise
                    data = b''
                transcript.extend(data)
            child, status = os.waitpid(pid, os.WNOHANG)
            if child:
                reaped = True
                break
        assert reaped, 'Watch did not exit promptly'
        assert os.waitstatus_to_exitcode(status) == (130 if interrupt else 0), status
        assert b'\x1b[?1049h' in transcript and b'\x1b[?1049l' in transcript, 'Alternate screen not restored'
        assert b'\x1b[?25h' in transcript, 'Cursor not restored'
        print('Watch saved preference/pin restoration: passed' if restore else 'Watch Ctrl+C, saved preferences and restoration: passed' if interrupt else 'Watch views, pins, grouping, search, sort, pause, resize, Q and restoration: passed')
    finally:
        if not reaped:
            os.kill(pid, signal.SIGKILL)
            os.waitpid(pid, 0)
        os.close(master)


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument('--cli', type=Path, required=True)
    args = parser.parse_args()
    with tempfile.TemporaryDirectory(prefix='MacMon CLI preferences smoke ') as directory:
        settings = Path(directory) / 'preferences.json'
        recording = Path(directory) / 'recordings'
        run(args.cli.resolve(), settings=settings, recording=recording)
        assert (recording / 'cli-history.mmh.gz').is_file() and (recording / 'cli-resource-trends.json.gz').is_file()
        def cli_json(*arguments):
            result = subprocess.run([str(args.cli.resolve()), *arguments, '--format', 'json'], capture_output=True, text=True, timeout=20)
            assert result.returncode == 0, (arguments, result.stderr, result.stdout)
            return json.loads(result.stdout)
        inspected = cli_json('history', 'investigate', '--cli', '--record-directory', str(recording), '--peak')
        assert inspected['data']['contributors'] and inspected['data']['resourceUnit'] == 'percentOfMachineCapacity'
        trends = cli_json('history', 'trends', '--cli', '--record-directory', str(recording), '--metric', 'Cpu')
        assert trends['data']['observedSeconds'] > 0
        exported = Path(directory) / 'cli-resources.csv'
        cli_json('export', '--cli', '--record-directory', str(recording), '--kind', 'resources', '--output', str(exported))
        assert exported.stat().st_size > 0
        french = subprocess.run([str(args.cli.resolve()), '--language', 'fr', 'watch', '--help'], capture_output=True, text=True, timeout=10, check=True).stdout
        assert 'Surveillance interactive' in french and 'Disque secondaire' in french
        assert 'Distinct second physical disk' not in french
        print('CLI recording shortcuts, contributor inspection and localized command help: passed')
        saved = json.loads(settings.read_text())
        assert saved['version'] == 1 and saved['identityPolicy'] == 'exact-paths'
        assert saved['tab'] == 'hardware' and saved['processSort'] == 'memory' and saved['views']['processes']['filter'] == 'dotnet'
        assert len(saved['pins']) == 2 and {pin['grouped'] for pin in saved['pins']} == {False, True}
        assert settings.stat().st_mode & 0o777 == 0o600
        run(args.cli.resolve(), settings=settings, restore=True, recording=recording)
        cancellation = Path(directory) / 'cancel.json'
        run(args.cli.resolve(), interrupt=True, settings=cancellation, recording=recording)
        assert json.loads(cancellation.read_text())['top'] == 10
        assert 'recording' not in json.loads(settings.read_text())
        assert (recording / 'cli-history.mmh.gz').stat().st_mode & 0o777 == 0o600
        print('Watch checkpoint/trend recording continues through pause, restart and Ctrl+C: passed')
        show = subprocess.run([str(args.cli.resolve()), 'settings', 'show', '--settings', str(settings), '--format', 'json'],
                              capture_output=True, text=True, timeout=10, check=True)
        public = json.loads(show.stdout)
        assert len(public['data']['pins']) == 2
        assert all('key' not in pin and 'bootScope' not in pin for pin in public['data']['pins'])
        before = settings.read_bytes()
        subprocess.run([str(args.cli.resolve()), 'settings', 'reset', '--settings', str(settings), '--format', 'json'],
                       capture_output=True, text=True, timeout=10, check=True)
        assert json.loads(settings.read_text())['pins'] == []
        backups = list(Path(directory).glob('preferences.json.backup-*'))
        assert len(backups) == 1 and backups[0].read_bytes() == before
        print('CLI settings show/reset, private file modes and backup preservation: passed')


if __name__ == '__main__':
    main()

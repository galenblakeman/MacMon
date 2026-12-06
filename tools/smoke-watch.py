"""Exercise watch navigation, resize, Q and Ctrl+C in a real macOS PTY."""
import argparse
import errno
import fcntl
import os
import pty
import select
import signal
import struct
import termios
import time
from pathlib import Path


def run(executable, interrupt=False):
    pid, master = pty.fork()
    if pid == 0:
        os.environ['TERM'] = 'xterm-256color'
        os.environ['NO_COLOR'] = '1'
        os.execv(str(executable), [str(executable), 'watch', '--top', '50', '--no-color', '--sensors', '--traffic'])
    transcript = bytearray()
    reaped = False

    def resize(rows, columns):
        fcntl.ioctl(master, termios.TIOCSWINSZ, struct.pack('HHHH', rows, columns, 0, 0))
        os.kill(pid, signal.SIGWINCH)

    def expect(text, start=0, timeout=20):
        deadline = time.monotonic() + timeout
        while text.encode() not in transcript[start:]:
            if time.monotonic() >= deadline:
                raise AssertionError(f'Watch did not display {text!r}')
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
        if not interrupt:
            key(b's', 'Sort memory')
            key(b'g', 'grouped')
            key(b'g', 'individual')
            key(b'/dotnet\r', 'Filter dotnet')
            key(b' ', 'DISPLAY PAUSED')
            key(b' ', 'LIVE')
            key(b'3', 'Socket observations')
            key(b'4', 'Observed by this watch session')
            key(b'6', 'Session ')
            key(b'2', "Caller's bootstrap context")
            key(b'5', 'Specification')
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
        print('Watch Ctrl+C and restoration: passed' if interrupt else 'Watch views, grouping, search, sort, pause, resize, Q and restoration: passed')
    finally:
        if not reaped:
            os.kill(pid, signal.SIGKILL)
            os.waitpid(pid, 0)
        os.close(master)


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument('--cli', type=Path, required=True)
    args = parser.parse_args()
    run(args.cli.resolve())
    run(args.cli.resolve(), interrupt=True)


if __name__ == '__main__':
    main()

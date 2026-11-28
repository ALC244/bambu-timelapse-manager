"""Example storage audit: simulation only, never deletes remote videos."""
import hashlib
import os
import re
import subprocess
import time
from pathlib import Path
from urllib.parse import quote

MAX_SIZE = 30_000_000_000
TARGET_SIZE = 10_000_000_000
INTERVAL = 3600


def log(message):
    print(time.strftime('%Y-%m-%d %H:%M:%S'), message, flush=True)


def curl(path):
    host = os.environ['PRINTER_HOST']
    code = os.environ['ACCESS_CODE']
    if not re.fullmatch(r'[A-Za-z0-9.-]+', host) or any(c in code for c in '\r\n\x00'):
        raise RuntimeError('Invalid configuration')
    escaped = code.replace('\\', '\\\\').replace('"', '\\"')
    return subprocess.Popen(['curl', '--disable', '-ksS', '--fail', '--connect-timeout', '15',
        '--max-time', '1800', '--config', '-', 'ftps://' + host + ':990' + quote(path, safe='/')],
        stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=subprocess.DEVNULL), 'user = "bblp:' + escaped + '"\n'


def listing():
    process, config = curl('/timelapse/')
    data, _ = process.communicate(config.encode())
    if process.returncode:
        raise RuntimeError('FTPS listing failed')
    videos = {}
    for line in data.decode('utf-8').splitlines():
        parts = line.split(maxsplit=8)
        if len(parts) != 9 or not parts[0].startswith('-'):
            continue
        if re.fullmatch(r'video_\d{4}-\d{2}-\d{2}_\d{2}-\d{2}-\d{2}[^/]*\.mp4', parts[8]):
            videos[parts[8]] = int(parts[4])
    return videos


def audit():
    videos = listing()
    total = sum(videos.values())
    log(f'Timelapses: {total / 1e9:.2f} GB')
    if total < MAX_SIZE:
        log('Below threshold: nothing to delete')
        return
    time.sleep(60)
    stable = listing()
    remaining = sum(stable.values())
    for name in sorted(videos):
        if remaining <= TARGET_SIZE:
            break
        size = videos[name]
        if stable.get(name) != size or name == max(stable):
            continue
        local = next((p for p in Path('/data').rglob(name) if p.is_file() and p.stat().st_size == size), None)
        if local is None:
            log(f'Skipped: no local copy: {name}')
            continue
        with local.open('rb') as stream:
            local_hash = hashlib.file_digest(stream, 'sha256').hexdigest()
        process, config = curl('/timelapse/' + name)
        process.stdin.write(config.encode())
        process.stdin.close()
        with process.stdout as stream:
            remote_hash = hashlib.file_digest(stream, 'sha256').hexdigest()
        if process.wait() != 0 or local_hash != remote_hash:
            log(f'Skipped: checksum mismatch or download failure: {name}')
            continue
        if listing().get(name) != size:
            continue
        log(f'DRY RUN - would delete: {name}')
        remaining -= size
    log(f'Remaining after simulated cleanup: {remaining / 1e9:.2f} GB')


if __name__ == '__main__':
    log('Simulation only: this example never deletes remote files')
    while True:
        try:
            audit()
        except Exception as error:
            log('Cleanup interrupted: ' + type(error).__name__)
        time.sleep(INTERVAL)

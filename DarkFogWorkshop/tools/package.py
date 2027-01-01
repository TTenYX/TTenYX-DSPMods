"""Local TEST only. After independent Release checks:
python -X utf8 -B tools/package.py --expected-sha256 <approved DLL SHA-256>

No build, legacy post-build hook, tcli or profile selection. Requires Windows,
Python 3.12+ (including pythonw) and PyYAML. Only the unprefixed ZIP is ours.
"""
from contextlib import contextmanager
import argparse
import hashlib
import io
import json
import os
from pathlib import Path
import re
import subprocess
import sys
import tempfile
import time
import uuid
import zipfile

ROOT = Path(__file__).resolve().parents[1]
WORK = ROOT.parents[1] / '.work'
STATE = WORK / 'DarkFogWorkshop-TEST'
LOG = STATE / 'auto-deploy.log'
TICKET = STATE / 'latest.json'
NAME, VERSION = 'DarkFogWorkshop', '1.1.8'
PKG, DLL = f'TTenYX-{NAME}', f'{NAME}.dll'
FILES = (DLL, 'manifest.json', 'icon.png', 'README.md', 'CHANGELOG.md')
ZIP = ROOT / 'dist' / f'{NAME}-{VERSION}.zip'


def require(ok, message):
    if not ok:
        raise RuntimeError(message)


def sha(data):
    return hashlib.sha256(data).hexdigest()


def hashes(files):
    return {name: sha(data) for name, data in files.items()}


def log(message):
    with LOG.open('a', encoding='utf-8') as out:
        print(time.strftime('%Y-%m-%d %H:%M:%S'), os.getpid(), message, file=out)


@contextmanager
def locked(path):
    """Byte zero, shared with the other MOD watchers; close releases the lock."""
    import msvcrt
    with path.open('a+b') as stream:
        stream.seek(0)
        while True:
            try:
                msvcrt.locking(stream.fileno(), msvcrt.LK_NBLCK, 1)
                break
            except PermissionError:
                time.sleep(0.5)
        yield


def atomic(path, data):
    with tempfile.NamedTemporaryFile(dir=path.parent, delete=False) as tmp:
        staging = Path(tmp.name)
    try:
        staging.write_bytes(data)
        staging.replace(path)
    finally:
        staging.unlink(missing_ok=True)


def unpack(blob, expected):
    with zipfile.ZipFile(io.BytesIO(blob)) as z:
        require(sorted(z.namelist()) == sorted(FILES), 'not the flat five-file package')
        files = {name: z.read(name) for name in FILES}
    manifest = json.loads(files['manifest.json'].decode('utf-8'))
    require((manifest['name'], manifest['version_number']) == (NAME, VERSION), 'wrong package/version')
    require(all(files.values()) and files[DLL].startswith(b'MZ'), 'empty input or invalid DLL')
    require(sha(files[DLL]) == expected, 'DLL differs from approved SHA-256')
    return files


def pack(expected):
    require(re.fullmatch('[a-f0-9]{64}', expected), 'expected 64 hex digits for DLL SHA-256')
    sources = {name: ROOT / name for name in FILES}
    sources[DLL] = ROOT / 'bin/Release/netstandard2.1' / DLL
    buf = io.BytesIO()
    with zipfile.ZipFile(buf, 'w') as z:
        for name, path in sources.items():
            z.writestr(zipfile.ZipInfo(name), path.read_bytes(), zipfile.ZIP_DEFLATED)
    blob = buf.getvalue()
    files = unpack(blob, expected)
    require(all(files[k] == p.read_bytes() for k, p in sources.items()), 'inputs changed while packaging')
    return blob


def queue(expected):
    import yaml  # noqa: F401 -- fail in the foreground if the worker dependency is missing
    pythonw = Path(sys.executable).with_name('pythonw.exe')
    worker = ROOT / 'tools/auto_deploy_after_exit.py'
    require(os.name == 'nt' and pythonw.is_file() and worker.is_file(), 'Windows pythonw/worker unavailable')
    STATE.mkdir(parents=True, exist_ok=True)
    ZIP.parent.mkdir(exist_ok=True)
    with locked(STATE / 'queue.lock'):
        blob = pack(expected)
        prior = json.loads(TICKET.read_bytes()) if TICKET.exists() else {}
        ticket = dict(id=uuid.uuid4().hex, dll=expected, zip=sha(blob), installed=prior.get('installed'))
        # Child cannot consume a half-published pair. A launch error leaves the previous pair intact.
        child = subprocess.Popen(
            [str(pythonw), '-X', 'utf8', '-B', str(worker), '--request', ticket['id']],
            cwd=ROOT, stdin=subprocess.DEVNULL, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL,
            close_fds=True, creationflags=subprocess.DETACHED_PROCESS | subprocess.CREATE_NEW_PROCESS_GROUP)
        atomic(ZIP, blob)
        require(sha(ZIP.read_bytes()) == ticket['zip'], 'dist ZIP readback mismatch')
        atomic(TICKET, json.dumps(ticket).encode())
        log(f"QUEUED {ticket['id']} worker={child.pid} zip={ticket['zip']} dll={expected}")
    print(f"TEST queued: {ZIP}\nzip_sha256={ticket['zip']}\ndll_sha256={expected}\n"
          f"worker={child.pid} request={ticket['id']} log={LOG}")
    try:
        require(child.wait(timeout=4) == 0, f'worker failed; see {LOG}')
    except subprocess.TimeoutExpired:
        print('Detached worker running; check log for completion.')


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--expected-sha256', required=True)
    try:
        queue(parser.parse_args().expected_sha256.lower())
    except Exception as exc:
        sys.exit(f'BLOCKED: {exc}')

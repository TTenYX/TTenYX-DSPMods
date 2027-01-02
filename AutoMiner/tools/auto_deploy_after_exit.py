"""One-shot, silent TEST import. Only queue verified local development packages."""
import importlib.util
import json
import os
from pathlib import Path
import subprocess
import sys
import time
from contextlib import contextmanager
from uuid import uuid4

ROOT = Path(__file__).resolve().parents[1]
DIST = ROOT / 'dist'
LOG = DIST / 'auto-deploy.log'
PENDING = DIST / 'pending-test.json'
LOCK = ROOT.parents[1] / '.work' / 'r2-auto-deploy.lock'
SPEC = importlib.util.spec_from_file_location('autominer_r2', ROOT / 'tools' / 'Install-Test-R2.py')
r2 = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(r2)


def log(message):
    with LOG.open('a', encoding='utf-8') as stream:
        print(time.strftime('%Y-%m-%d %H:%M:%S'), os.getpid(), message, file=stream)


@contextmanager
def locked():
    import msvcrt
    LOCK.parent.mkdir(parents=True, exist_ok=True)
    with LOCK.open('a+b') as lock:
        if not lock.tell():
            lock.write(b'\0')
            lock.flush()
        lock.seek(0)
        msvcrt.locking(lock.fileno(), msvcrt.LK_LOCK, 1)
        try:
            yield
        finally:
            lock.seek(0)
            msvcrt.locking(lock.fileno(), msvcrt.LK_UNLCK, 1)


def layout():
    root = Path(os.environ['APPDATA'])
    if not root.is_absolute() or not root.drive.endswith(':'):
        raise ValueError('Expected local APPDATA')
    return r2.Layout(root / 'r2modmanPlus-local' / 'DysonSphereProgram')


def queue(path, digest):
    path = path.resolve(strict=True)
    if path.parent != DIST or path.suffix.lower() != '.zip':
        raise ValueError('Queue only local packages in AutoMiner/dist')
    pythonw = Path(sys.executable).with_name('pythonw.exe').resolve(strict=True)
    report = r2.run(path, digest, layout(), 'plan')
    dll = report['files_sha256'][r2.DLL]
    if dll != r2.file_sha(ROOT / 'bin/Release/netstandard2.1' / r2.DLL):
        raise ValueError('Queued DLL differs from the final build')
    request = dict(name=path.name, sha256=digest, dll=dll, id=uuid4().hex)
    with locked():
        tmp = PENDING.with_suffix('.tmp')
        tmp.write_text(json.dumps(request), encoding='ascii')
        os.replace(tmp, PENDING)
        worker = subprocess.Popen([str(pythonw), '-X', 'utf8', '-B', str(Path(__file__).resolve()), request['id']],
            cwd=ROOT, stdin=subprocess.DEVNULL, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL,
            creationflags=subprocess.CREATE_NO_WINDOW | subprocess.CREATE_NEW_PROCESS_GROUP, close_fds=True)
        log(f'queued pid={worker.pid} {request}')
    return worker.pid


def current(uid):
    try:
        data = json.loads(PENDING.read_text(encoding='ascii'))
    except FileNotFoundError:
        return None
    if data['id'] != uid:
        return None
    path = DIST / data['name']
    if path.parent != DIST or path.suffix.lower() != '.zip':
        raise ValueError('Invalid queue path')
    return data


def install(request, paths):
    source = DIST / request['name']
    digest = request['sha256']
    report = r2.run(source, digest, paths, 'apply')
    verified = r2.run(source, digest, paths, 'verify')
    if not verified['all_files_match_zip'] or verified['files_sha256'][r2.DLL] != request['dll']:
        raise ValueError('Post-import hash check failed')
    log('verified ' + json.dumps(report, ensure_ascii=False))


def watch(uid):
    log('ready ' + uid + '; waiting for natural DSPGAME exit; no game launch')
    quiet = 0
    next_close = 0
    while current(uid):
        names = {name.casefold() for name in r2.process_names()}
        game = 'dspgame.exe' in names
        managers = names.intersection(('r2modman.exe', 'r2modmanplus.exe'))
        quiet = 0 if game or managers else quiet + 1
        if not game and (quiet >= 2 or managers and time.monotonic() >= next_close):
            with locked():
                request = current(uid)
                if not request:
                    break
                names = {name.casefold() for name in r2.process_names()}
                if 'dspgame.exe' in names:
                    quiet = 0
                    continue
                managers = names.intersection(('r2modman.exe', 'r2modmanplus.exe'))
                if managers:
                    # A normal exit request, never /F. Polling itself only uses Toolhelp32.
                    r2.load_package(DIST / request['name'], request['sha256'])
                    for exe in managers:
                        proc = subprocess.run([str(Path(os.environ['SystemRoot']) / 'System32/taskkill.exe'), '/IM', exe],
                            creationflags=subprocess.CREATE_NO_WINDOW, capture_output=True, timeout=15)
                        log(f'requested normal exit: {exe} rc={proc.returncode}')
                    next_close = time.monotonic() + 30
                    quiet = 0
                elif quiet >= 2:
                    paths = layout()
                    try:
                        install(request, paths)
                    except r2.Refusal as exc:
                        if (paths.backups / '.install-lock').exists() or 'Close DSPGAME' not in str(exc):
                            raise
                        quiet = 0
                        log('write window changed; retrying after exit')
                        continue
                    PENDING.unlink()
                    return
        time.sleep(2)
    log('superseded or cancelled: ' + uid)


if __name__ == '__main__':
    try:
        watch(sys.argv[1])
    except Exception as error:
        log(f'FAILED {type(error).__name__}: {error}')
        raise SystemExit(1)

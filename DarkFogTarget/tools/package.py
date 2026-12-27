"""Python 3.11+: package a checked Release build and queue a silent TEST import.

--verify-only reads an existing ZIP. --no-auto-deploy builds it without queuing
an import (and cancels any pending DarkFogTarget request for the previous ZIP).
"""
import argparse
import errno
import hashlib
import io
import json
import os
import re
import subprocess
import sys
import tempfile
import time
import tomllib
import uuid
import zipfile
from contextlib import contextmanager
from dataclasses import dataclass
from pathlib import Path
from xml.etree import ElementTree

ROOT = Path(__file__).resolve().parents[1]
DIST = ROOT / 'dist'
NAME, TEAM = 'DarkFogTarget', 'TTenYX'
PKG, DLL = f'{TEAM}-{NAME}', f'{NAME}.dll'
FILES = (DLL, 'manifest.json', 'icon.png', 'README.md', 'CHANGELOG.md')
WORK = ROOT.parents[1] / '.work'
PACKAGE_LOCK = WORK / 'DarkFogTarget-package.lock'
DEPLOY_LOCK = WORK / 'r2-auto-deploy.lock'  # Shared by the other workspace importers.
LOG = DIST / 'auto-deploy.log'
PENDING = DIST / 'deploy.pending'


def sha(data):
    return hashlib.sha256(data).hexdigest()


def log(message):
    with LOG.open('a', encoding='utf-8') as stream:
        print(time.strftime('[%Y-%m-%d %H:%M:%S]'), os.getpid(), message, file=stream)


@contextmanager
def locked(path):
    """Lock byte zero like the other Windows DSP watchers. Never lock while playing."""
    import msvcrt
    path.parent.mkdir(parents=True, exist_ok=True)
    with path.open('a+b') as stream:
        if not stream.tell():
            stream.write(b'\0')
            stream.flush()
        stream.seek(0)
        try:
            msvcrt.locking(stream.fileno(), msvcrt.LK_LOCK, 1)
        except OSError as exc:
            if exc.errno in (errno.EACCES, errno.EDEADLK, errno.EAGAIN):
                raise BlockingIOError(f'Lock busy: {path}') from exc
            raise
        try:
            yield
        finally:
            stream.seek(0)
            msvcrt.locking(stream.fileno(), msvcrt.LK_UNLCK, 1)


def atomic_write(path, data):
    handle = tempfile.NamedTemporaryFile(dir=path.parent, delete=False)
    tmp = Path(handle.name)
    try:
        with handle:
            handle.write(data)
        tmp.replace(path)
    finally:
        tmp.unlink(missing_ok=True)


@dataclass(frozen=True)
class Bundle:
    path: Path
    manifest: dict
    files: dict[str, bytes]
    digest: str

    @property
    def version(self):
        return self.manifest['version_number']

    def summary(self):
        return f'{self.path} zip_sha256={self.digest} dll_sha256={sha(self.files[DLL])}'


def inputs():
    files = {f: (ROOT / f).read_bytes() for f in FILES[1:]}
    files[DLL] = (ROOT / 'bin' / 'Release' / 'netstandard2.1' / DLL).read_bytes()
    manifest = json.loads(files['manifest.json'].decode('utf-8'))
    meta = tomllib.loads((ROOT / 'thunderstore.toml').read_text('utf-8'))['package']
    version = manifest['version_number']
    changelog = re.search(r'^## +v?(\S+)', files['CHANGELOG.md'].decode('utf-8'), re.M)
    csproj = ElementTree.parse(ROOT / f'{NAME}.csproj')
    if (not re.fullmatch(r'[0-9]+\.[0-9]+\.[0-9]+', version) or not changelog or
            version != changelog[1] or version != csproj.findtext('.//Version') or
            version != meta['versionNumber']):
        raise ValueError('Version mismatch: manifest / changelog / project / thunderstore')
    if (manifest['name'] != NAME or meta['name'] != NAME or meta['namespace'] != TEAM or
            not 0 < len(manifest['description']) <= 256 or meta['description'] != manifest['description'] or
            meta['websiteUrl'] != manifest['website_url'] or
            [f'{key}-{value}' for key, value in meta['dependencies'].items()] != manifest['dependencies']):
        raise ValueError('Invalid or inconsistent package metadata')
    if (not all(files.values()) or not files['README.md'].decode('utf-8').strip() or
            not files['icon.png'].startswith(b'\x89PNG\r\n\x1a\n\0\0\0\rIHDR\0\0\x01\0\0\0\x01\0')):
        raise ValueError('Empty input, invalid README or non-256x256 PNG')
    # BepInPlugin's three short strings are consecutive SerStrings in the custom attribute.
    marker = b''.join(bytes([len(s)]) + s for s in
                      (b'com.ttenyx.darkfogtarget', NAME.encode('ascii'), version.encode('ascii')))
    if not files[DLL].startswith(b'MZ') or marker not in files[DLL]:
        raise ValueError('Release DLL missing DarkFogTarget plugin ID or version')
    return manifest, files


def bundle(*, build=False):
    manifest, sources = inputs()
    path = DIST / f"{NAME}-{manifest['version_number']}.zip"
    if build:
        buf = io.BytesIO()
        with zipfile.ZipFile(buf, 'w') as archive:
            for name in FILES:
                # ZipInfo defaults to the same timestamp for every build.
                archive.writestr(zipfile.ZipInfo(name), sources[name], zipfile.ZIP_DEFLATED)
        DIST.mkdir(exist_ok=True)
        atomic_write(path, buf.getvalue())
    data = path.read_bytes()
    with zipfile.ZipFile(io.BytesIO(data)) as archive:
        if sorted(archive.namelist()) != sorted(FILES):
            raise ValueError('Expected exactly five root entries, with no duplicates')
        for info in archive.infolist():
            source = sources[info.filename]
            if info.file_size != len(source) or archive.read(info) != source:
                raise ValueError(f'Stale or corrupt ZIP member: {info.filename}')
    return Bundle(path, manifest, sources, sha(data))


def queue(package):
    # Each newer request retires old watchers, including same-version rebuilds.
    request = f'{uuid.uuid4().hex} {package.digest}'
    atomic_write(PENDING, request.encode('ascii'))
    try:
        launcher = Path(sys.executable).with_name('pythonw.exe')
        watcher = ROOT / 'tools' / 'auto_deploy_after_exit.py'
        with LOG.open('a', encoding='utf-8') as stream:
            child = subprocess.Popen(
                [launcher, '-X', 'utf8', '-B', watcher, request], cwd=ROOT,
                stdin=subprocess.DEVNULL, stdout=stream, stderr=stream, close_fds=True,
                creationflags=subprocess.DETACHED_PROCESS | subprocess.CREATE_NEW_PROCESS_GROUP)
    except Exception:
        PENDING.unlink(missing_ok=True)
        raise
    print(f'TEST watcher queued: pid={child.pid} log={LOG}')


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    mode = parser.add_mutually_exclusive_group()
    mode.add_argument('--verify-only', action='store_true')
    mode.add_argument('--no-auto-deploy', action='store_true')
    args = parser.parse_args()
    if args.verify_only:
        print('ZIP OK', bundle().summary())
        return
    if not args.no_auto_deploy:
        import yaml  # Require PyYAML before launching the unattended worker.
    with locked(PACKAGE_LOCK):
        package = bundle(build=True)
        print('ZIP OK', package.summary())
        PENDING.unlink(missing_ok=True)
        if not args.no_auto_deploy:
            queue(package)


if __name__ == '__main__':
    try:
        main()
    except Exception as exc:
        raise SystemExit(f'Package failed: {exc}') from None

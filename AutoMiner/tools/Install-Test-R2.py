"""Windows/Python 3.11+ and PyYAML. Refresh the managed AutoMiner TEST package.
Default is read-only. For --apply, close DSP and R2 and keep both closed.
"""
import argparse
import ctypes
import hashlib
import io
import json
import os
from pathlib import Path
import re
import stat
import sys
import tempfile
import time
import zipfile
import zlib

NAME, DLL = 'TTenYX-AutoMiner', 'AutoMiner.dll'
MANIFEST = Path(__file__).resolve().parents[1] / 'manifest.json'
VERSION = json.loads(MANIFEST.read_text(encoding='utf-8'))['version_number']
if not isinstance(VERSION, str) or not re.fullmatch(r'\d{1,6}\.\d{1,6}\.\d{1,6}', VERSION, flags=re.ASCII):
    raise ValueError('Expected a numeric AutoMiner package version.')
RECORD_VERSION = dict(zip(('major', 'minor', 'patch'), map(int, VERSION.split('.'))))
DEP = 'xiaoye97-BepInEx-5.4.17'
GUID = b'TTenYX.dsp.AutoMiner'
# .NET BepInPlugin fixed string arguments, serialized as length-prefixed UTF-8.
PLUGIN_MARKER = bytes([len(GUID)]) + GUID + b'\x09AutoMiner'
REQUIRED = {DLL, 'manifest.json', 'icon.png', 'README.md', 'CHANGELOG.md'}
MIB = 1024 * 1024
RECORD_HELP = (f'Use R2 in TEST to correct or import and enable managed AutoMiner {VERSION}, then exit R2. '
               'This tool never writes mods.yml.')


class Refusal(Exception):
    pass


def sha(data):
    return hashlib.sha256(data).hexdigest()


def file_sha(path):
    with path.open('rb') as stream:
        return hashlib.file_digest(stream, 'sha256').hexdigest()


def has_plugin_marker(path):
    with path.open('rb') as stream:
        if stream.read(2) != b'MZ':
            return False
        tail = b''
        while data := stream.read(MIB):
            data = tail + data
            if PLUGIN_MARKER in data:
                return True
            tail = data[-(len(PLUGIN_MARKER) - 1):]
    return False


def plain(path):
    try:
        st = path.lstat()
    except FileNotFoundError:
        return None
    if (stat.S_ISLNK(st.st_mode)
            or getattr(st, 'st_file_attributes', 0) & stat.FILE_ATTRIBUTE_REPARSE_POINT
            or not (stat.S_ISDIR(st.st_mode) or stat.S_ISREG(st.st_mode))):
        raise Refusal(f'Links, reparse points and special files are not allowed: {path}')
    return st


def directory(path, required=True):
    st = plain(path)
    if st is None and not required:
        return False
    if st is None or not stat.S_ISDIR(st.st_mode):
        raise Refusal(f'Expected a plain directory: {path}')
    return True


def chain(path):
    for item in (*reversed(path.parents), path):
        directory(item)


def read_bounded(path, limit):
    st = plain(path)
    if st is None or not stat.S_ISREG(st.st_mode) or st.st_size > limit:
        raise Refusal(f'Expected a regular file no larger than {limit} bytes: {path}')
    with path.open('rb') as stream:
        data = stream.read(limit + 1)
    if len(data) > limit:
        raise Refusal(f'File exceeded size limit: {path}')
    return data


def safe_component(name):
    return (re.fullmatch(r'[A-Za-z0-9_][A-Za-z0-9_.-]{0,79}', name)
            and not name.endswith('.')
            and not re.fullmatch(r'CON|PRN|AUX|NUL|COM[0-9]|LPT[0-9]', name.split('.')[0], re.I))


def unique_mapping(pairs):
    result = dict(pairs)
    if len(result) != len(pairs):
        raise Refusal('Duplicate manifest key.')
    return result


def load_package(path, expected):
    if not re.fullmatch('[a-fA-F0-9]{64}', expected):
        raise Refusal('Provide the full 64-digit ZIP SHA-256.')
    frozen = read_bounded(path, 64 * MIB)  # Parse the same bytes that passed the pin.
    actual = sha(frozen)
    if actual != expected.lower():
        raise Refusal(f'ZIP SHA-256 mismatch: expected {expected}, got {actual}.')
    files, spelling, seen = {}, {}, set()
    with zipfile.ZipFile(io.BytesIO(frozen)) as archive:
        items = archive.infolist()
        if len(items) > 512 or sum(item.file_size for item in items) > 128 * MIB:
            raise Refusal('ZIP exceeds entry count or uncompressed size limits.')
        for item in items:
            name = item.orig_filename
            is_dir = name.endswith('/')
            key = name[:-1] if is_dir else name
            parts = key.split('/')
            kind = stat.S_IFMT(item.external_attr >> 16)
            if (name != item.filename or not all(map(safe_component, parts)) or len(parts) > 8
                    or item.flag_bits & 1 or item.external_attr & 0x400
                    or kind not in (0, stat.S_IFDIR if is_dir else stat.S_IFREG)
                    or (not is_dir and item.external_attr & 0x10) or (is_dir and item.file_size)):
                raise Refusal(f'Unsafe ZIP entry: {name!r}')
            asset = parts[0] == 'assets' and (is_dir or (len(parts) > 1 and
                    not name.lower().endswith(('.dll', '.dll.old'))))
            if not ((not is_dir and name in REQUIRED) or asset) or key.casefold() in seen:
                raise Refusal(f'Unexpected or duplicate ZIP entry: {name!r}')
            seen.add(key.casefold())
            for i in range(1, len(parts) + 1):
                prefix = '/'.join(parts[:i])
                folder = is_dir or i < len(parts)
                if spelling.setdefault(prefix.casefold(), (prefix, folder)) != (prefix, folder):
                    raise Refusal(f'Conflicting Windows ZIP path: {name!r}')
                if folder:
                    files.setdefault(prefix, None)
            if not is_dir:
                files[key] = archive.read(item)
    if not REQUIRED.issubset(files) or any(not files[key] for key in REQUIRED):
        raise Refusal('ZIP needs nonempty AutoMiner.dll, manifest.json, icon.png, README.md and CHANGELOG.md at its root.')
    manifest = json.loads(files['manifest.json'].decode('utf-8'), object_pairs_hook=unique_mapping)
    if (not isinstance(manifest, dict) or manifest.get('name') != 'AutoMiner'
            or manifest.get('version_number') != VERSION or manifest.get('dependencies') != [DEP]):
        raise Refusal(f'ZIP manifest must identify AutoMiner {VERSION} with dependency {DEP}.')
    png = b'\x89PNG\r\n\x1a\n\x00\x00\x00\x0dIHDR' + (256).to_bytes(4, 'big') * 2
    if not files['icon.png'].startswith(png) or not files[DLL].startswith(b'MZ'):
        raise Refusal('ZIP needs the 256x256 PNG icon and PE AutoMiner.dll.')
    return actual, files


def require_record(raw):
    try:
        import yaml
    except ImportError as error:
        raise Refusal('PyYAML is required; use an existing Python environment with PyYAML.') from error

    class Loader(yaml.SafeLoader):
        def compose_node(self, parent, index):
            if self.check_event(yaml.AliasEvent):
                raise Refusal('Unexpected YAML alias.')
            return super().compose_node(parent, index)

        def construct_mapping(self, node, deep=False):
            result = super().construct_mapping(node, deep)
            if len(result) != len(node.value):
                raise Refusal('Duplicate YAML key.')
            return result

    tag = 'tag:yaml.org,2002:bool'
    Loader.yaml_implicit_resolvers = {
        ch: [(key, rx) for key, rx in values if key != tag]
        for ch, values in yaml.SafeLoader.yaml_implicit_resolvers.items()
    }
    Loader.add_implicit_resolver(tag, re.compile('^(?:true|false)$'), list('tf'))
    try:
        items = yaml.load(raw.decode('utf-8-sig'), Loader=Loader)
    except (Refusal, yaml.YAMLError, ValueError, RecursionError) as error:
        raise Refusal(f'Invalid TEST mods.yml. {RECORD_HELP}') from error
    if not isinstance(items, list) or not all(isinstance(r, dict) for r in items):
        raise Refusal(f'Invalid TEST package list. {RECORD_HELP}')
    matches = [r for r in items if (str(r.get('name', '')).casefold() == NAME.casefold()
               or (r.get('authorName') == 'TTenYX' and r.get('displayName') == 'AutoMiner'))]
    row = matches[0] if len(matches) == 1 else {}
    version, deps = row.get('versionNumber'), row.get('dependencies')
    if (row.get('name') != NAME or row.get('authorName') != 'TTenYX'
            or row.get('displayName') != 'AutoMiner' or row.get('installMode') != 'managed'
            or row.get('enabled') is not True or not isinstance(version, dict)
            or version != RECORD_VERSION
            or any(type(x) is not int for x in version.values()) or not isinstance(deps, list) or DEP not in deps):
        raise Refusal(f'Missing, ambiguous, unmatched or disabled TEST AutoMiner record. {RECORD_HELP}')


def process_names():
    from ctypes import wintypes as wt

    class Entry(ctypes.Structure):
        _fields_ = [('dwSize', wt.DWORD), ('cntUsage', wt.DWORD), ('th32ProcessID', wt.DWORD),
                    ('th32DefaultHeapID', ctypes.c_size_t), ('th32ModuleID', wt.DWORD),
                    ('cntThreads', wt.DWORD), ('th32ParentProcessID', wt.DWORD),
                    ('pcPriClassBase', wt.LONG), ('dwFlags', wt.DWORD), ('szExeFile', wt.WCHAR * 260)]

    api = ctypes.WinDLL('kernel32', use_last_error=True)
    snapshot = api.CreateToolhelp32Snapshot
    snapshot.argtypes, snapshot.restype = (wt.DWORD, wt.DWORD), wt.HANDLE
    first, next_process = api.Process32FirstW, api.Process32NextW
    for method in (first, next_process):
        method.argtypes, method.restype = (wt.HANDLE, ctypes.POINTER(Entry)), wt.BOOL
    api.CloseHandle.argtypes, api.CloseHandle.restype = (wt.HANDLE,), wt.BOOL
    handle = snapshot(2, 0)  # TH32CS_SNAPPROCESS
    if handle in (None, ctypes.c_void_p(-1).value):
        raise ctypes.WinError(ctypes.get_last_error())
    try:
        entry = Entry(dwSize=ctypes.sizeof(Entry))
        if not first(handle, ctypes.byref(entry)):
            raise ctypes.WinError(ctypes.get_last_error())
        names = {entry.szExeFile}
        while next_process(handle, ctypes.byref(entry)):
            names.add(entry.szExeFile)
        if ctypes.get_last_error() != 18:  # ERROR_NO_MORE_FILES
            raise ctypes.WinError(ctypes.get_last_error())
        return names
    finally:
        api.CloseHandle(handle)


def refuse_running(names):
    blocked = []
    for name in names:
        key = re.sub('[^a-z0-9]', '', name.casefold().removesuffix('.exe'))
        if key == 'dspgame' or key.startswith(('r2modman', 'thunderstoremodmanager')):
            blocked.append(name)
    if blocked:
        raise Refusal(f'Close DSPGAME and fully exit R2 before applying: {", ".join(sorted(blocked))}.')


def quiet_windows():
    refuse_running(process_names())


def walk(root):
    for path in root.iterdir():
        st = plain(path)
        if st is None:
            raise Refusal(f'Directory changed during scan: {path}')
        yield path, st
        if stat.S_ISDIR(st.st_mode):
            yield from walk(path)


def inventory(root):
    if not directory(root, required=False):
        return None
    result, folded = {}, set()
    for path, st in walk(root):
        key = path.relative_to(root).as_posix()
        if key.casefold() in folded or (stat.S_ISREG(st.st_mode) and st.st_nlink != 1):
            raise Refusal(f'Case-ambiguous or hard-linked path in AutoMiner tree: {path}')
        folded.add(key.casefold())
        result[key] = None if stat.S_ISDIR(st.st_mode) else file_sha(path)
    return result


class Layout:
    def __init__(self, root):
        self.profile = root / 'profiles' / 'TEST'
        self.plugins = self.profile / 'BepInEx' / 'plugins'
        self.cache = root / 'cache'
        self.owner = self.cache / NAME
        self.targets = {'cache': self.owner / VERSION, 'profile': self.plugins / NAME}
        self.mods = self.profile / 'mods.yml'
        self.backups = self.profile / '_deploy_backups' / NAME

    def snapshot(self, files, expected):
        chain(self.cache)
        chain(self.plugins)
        owner = directory(self.owner, required=False)
        if plain(self.mods) is None:
            raise Refusal(f'TEST mods.yml is missing. {RECORD_HELP}')
        mods = read_bounded(self.mods, 2 * MIB)
        require_record(mods)
        trees = {key: inventory(path) for key, path in self.targets.items()}
        signatures = {(len(files[DLL]), expected[DLL])}
        if old := (trees['profile'] or {}).get(DLL):
            signatures.add(((self.targets['profile'] / DLL).stat().st_size, old))
        sizes = {size for size, _ in signatures}
        for path, st in walk(self.plugins):
            top = path.relative_to(self.plugins).parts[0]
            if top.casefold() == NAME.casefold():
                if top != NAME:
                    raise Refusal(f'Noncanonical AutoMiner directory: {path}')
                continue
            if not stat.S_ISREG(st.st_mode) or path.suffix.casefold() != '.dll':
                continue
            stem = re.sub('[^a-z0-9]', '', path.stem.casefold())
            named = re.match(r'^(?:ttenyx)?autominer(?:[0-9]|copy|bak|old|saved|$)', stem)
            if (named or has_plugin_marker(path)
                    or (st.st_size in sizes and (st.st_size, file_sha(path)) in signatures)):
                raise Refusal(f'Duplicate or unexpected AutoMiner DLL outside the managed directory: {path}')
        return mods, owner, trees


def stage_tree(path, files):
    path.mkdir()
    for key, data in sorted(files.items()):
        target = path / key
        if data is None:
            target.mkdir()
        else:
            with target.open('xb') as stream:
                stream.write(data)


def move_tree(source, destination):
    chain(source)
    chain(destination.parent)
    if plain(destination) is not None:
        raise Refusal(f'Destination already exists: {destination}')
    source.rename(destination)  # Windows will not overwrite a destination that appears.


def replace(layout, files, expected, initial, changes, quiet):
    quiet()
    chain(layout.profile)
    for parent in (layout.backups.parent, layout.backups):
        if not directory(parent, required=False):
            parent.mkdir()
    lock = layout.backups / '.install-lock'
    try:
        lock.mkdir()
    except FileExistsError as error:
        raise Refusal(f'An install or interrupted run holds {lock}; inspect backups before removing it.') from error
    transaction, created_owner, moved, promoted = None, False, [], []
    keep_lock = False
    try:
        transaction = Path(tempfile.mkdtemp(prefix=time.strftime('%Y%m%d-%H%M%S-'), dir=layout.backups))
        for key in changes:
            stage = transaction / f'{key}-stage'
            stage_tree(stage, files)
            if inventory(stage) != expected:
                raise Refusal(f'Staged tree does not match ZIP: {stage}')
        if layout.snapshot(files, expected) != initial:
            raise Refusal('TEST state changed during staging.')
        for key in changes:
            quiet()
            target = layout.targets[key]
            chain(layout.profile)
            chain(layout.cache if key == 'cache' else layout.plugins)
            if key == 'cache' and directory(layout.owner, required=False) != initial[1]:
                raise Refusal('AutoMiner cache parent changed during staging.')
            if read_bounded(layout.mods, 2 * MIB) != initial[0] or inventory(target) != initial[2][key]:
                raise Refusal(f'TEST state changed before replacing {target}.')
            if key == 'cache' and not initial[1]:
                layout.owner.mkdir()
                created_owner = True
            if initial[2][key] is not None:
                quiet()
                move_tree(target, transaction / f'{key}-previous')
                moved.append(key)
            quiet()
            move_tree(transaction / f'{key}-stage', target)
            promoted.append(key)
        final = layout.snapshot(files, expected)
        quiet()
        if final[0] != initial[0] or any(tree != expected for tree in final[2].values()):
            raise Refusal('Post-install check failed: mods.yml or an installed tree changed.')
        return transaction
    except (Exception, KeyboardInterrupt) as error:
        if transaction is None:
            raise
        errors = []
        for key in reversed(changes):
            try:
                if key not in moved and key not in promoted:
                    continue
                quiet()
                target = layout.targets[key]
                chain(target.parent)
                if key in promoted:
                    if inventory(target) != expected:
                        raise Refusal(f'Refusing to move modified rollback target: {target}')
                    move_tree(target, transaction / f'{key}-stage')
                if key in moved:
                    move_tree(transaction / f'{key}-previous', target)
            except (OSError, Refusal) as failure:
                errors.append(str(failure))
        if created_owner:
            try:
                quiet()
                chain(layout.owner)
                layout.owner.rmdir()
            except (OSError, Refusal) as failure:
                errors.append(str(failure))
        keep_lock = bool(errors)
        outcome = ('Rollback incomplete; close DSP/R2 and inspect before retrying: ' + '; '.join(errors)
                   if errors else 'Affected destination trees were left or restored as before.')
        raise Refusal(f'{error or type(error).__name__} {outcome} Transaction: {transaction}') from error
    finally:
        if not keep_lock:
            chain(lock)
            lock.rmdir()


def run(source, expected_sha, layout, mode, quiet=quiet_windows):
    if mode == 'apply':
        quiet()
    zip_sha, files = load_package(source, expected_sha)
    if mode == 'apply':
        chain(layout.profile)
        if (directory(layout.backups.parent, required=False) and directory(layout.backups, required=False)
                and plain(layout.backups / '.install-lock') is not None):
            raise Refusal(f'An install or interrupted run holds {layout.backups / ".install-lock"}; inspect backups.')
    expected = {key: None if data is None else sha(data) for key, data in files.items()}
    initial = layout.snapshot(files, expected)
    changes = {}
    for key, current in initial[2].items():
        if current != expected:
            now = current or {}
            changes[key] = {'missing': sorted(expected.keys() - now.keys()),
                            'extra': sorted(now.keys() - expected.keys()),
                            'different': sorted(x for x in now.keys() & expected.keys() if now[x] != expected[x])}
    backup = replace(layout, files, expected, initial, changes, quiet) if mode == 'apply' and changes else None
    return {'result': ('updated' if backup else 'verified' if not changes else
                       'mismatch' if mode == 'verify' else 'would-update'),
            'package': NAME, 'version': VERSION, 'zip': str(source), 'zip_sha256': zip_sha,
            'cache': str(layout.targets['cache']), 'profile': str(layout.targets['profile']),
            'mods_yml': str(layout.mods), 'mods_yml_sha256': sha(initial[0]), 'mods_yml_written': False,
            'all_files_match_zip': not changes or backup is not None, 'changes_from_preflight': changes,
            'backup_transaction': str(backup) if backup else None,
            'files_sha256': {key: value for key, value in sorted(expected.items()) if value is not None},
            'r2_gui_acceptance': 'Pending: check AutoMiner name/version/icon and disable/re-enable in TEST via R2.'}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('zip', type=Path, help='complete ZIP produced by tools/package.py')
    parser.add_argument('--expected-sha256', required=True, help='ZIP digest printed by package.py, not the DLL digest')
    modes = parser.add_mutually_exclusive_group()
    modes.add_argument('--apply', action='store_true', help='replace only changed AutoMiner package trees')
    modes.add_argument('--verify-only', action='store_true', help='read-only; exit nonzero unless both trees exactly match')
    args = parser.parse_args()
    try:
        if os.name != 'nt':
            raise Refusal('This installer only runs on Windows.')
        appdata = Path(os.environ.get('APPDATA', ''))
        if (not appdata.is_absolute() or not re.fullmatch('[A-Za-z]:', appdata.drive)
                or any(':' in x or x.endswith(('.', ' ')) for x in appdata.parts[1:])):
            raise Refusal('APPDATA must be a normal absolute local Windows path.')
        source = args.zip.absolute()
        if not re.fullmatch('[A-Za-z]:', source.drive) or any(':' in x for x in source.parts[1:]):
            raise Refusal('ZIP must use a normal local Windows path (no alternate streams or device paths).')
        layout = Layout(appdata / 'r2modmanPlus-local' / 'DysonSphereProgram')
        mode = 'apply' if args.apply else 'verify' if args.verify_only else 'plan'
        report = run(source, args.expected_sha256, layout, mode)
        print(json.dumps(report, indent=2))
        return int(report['result'] == 'mismatch')
    except (Refusal, OSError, ValueError, zipfile.BadZipFile, RuntimeError, zlib.error, EOFError, KeyboardInterrupt) as error:
        print(f'AutoMiner TEST R2: {error or type(error).__name__}', file=sys.stderr)
        return 1


if __name__ == '__main__':
    sys.exit(main())

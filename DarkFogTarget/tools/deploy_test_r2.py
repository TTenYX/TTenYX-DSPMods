"""Queue the existing DarkFogTarget ZIP for TEST, or inspect it with --verify-only.

Requires PyYAML. Never serializes other MOD entries or writes game settings.
The worker is the only caller of install(), under both deployment locks.
"""
import argparse
import json
import os
import re
import shutil
import tempfile
import time
import zipfile
from pathlib import Path

import yaml

from package import NAME, PACKAGE_LOCK, PKG, TEAM, bundle, locked, log, queue, sha

LEGACY_PACKAGES = ('TTenYX-HiveTarget',) if PKG == 'TTenYX-DarkFogTarget' else ()


def destinations(package):
    root = Path(os.environ['APPDATA']) / 'r2modmanPlus-local' / 'DysonSphereProgram'
    test = root / 'profiles' / 'TEST'
    cache = root / 'cache' / PKG / package.version
    plugin = test / 'BepInEx' / 'plugins' / PKG
    mods = test / 'mods.yml'
    if not mods.is_file() or not plugin.parent.is_dir() or not (root / 'cache').is_dir():
        raise FileNotFoundError(f'Existing R2 TEST profile required: {test}')
    for path in (cache, plugin, mods):
        if path.resolve() != root.resolve() / path.relative_to(root):
            raise ValueError(f'Redirected R2 destination: {path}')
    return root, cache, plugin, mods


def legacy_paths(root):
    test = root / 'profiles' / 'TEST'
    return tuple([root / 'cache' / name for name in LEGACY_PACKAGES] +
                 [test / 'BepInEx' / 'plugins' / name for name in LEGACY_PACKAGES])


def entries(text):
    rows = yaml.safe_load(text)
    if not isinstance(rows, list) or not all(isinstance(row, dict) and
                                            isinstance(row.get('name'), str) for row in rows):
        raise ValueError('Unexpected mods.yml format')
    matches = [i for i, row in enumerate(rows) if row['name'].casefold() == PKG.casefold()]
    if len(matches) > 1 or (matches and rows[matches[0]]['name'] != PKG):
        raise ValueError('Duplicate or ambiguous DarkFogTarget entry in mods.yml')
    return rows, matches[0] if matches else None


def drop_rows(text, names):
    rows = yaml.safe_load(text)
    if not isinstance(rows, list):
        raise ValueError('Unexpected mods.yml format')
    offsets = [m.start() for m in re.finditer(r'(?m)^- ', text)] + [len(text)]
    if len(offsets) != len(rows) + 1:
        raise ValueError('Cannot isolate legacy rows in mods.yml')
    kept = [text[offsets[i]:offsets[i+1]] for i, row in enumerate(rows)
            if row.get('name') not in names]
    return (text[:offsets[0]] if offsets else text) + ''.join(kept)


def expected(package):
    return dict(manifestVersion=1, name=PKG, authorName=TEAM,
                websiteUrl=package.manifest['website_url'], displayName=NAME,
                description=package.manifest['description'], gameVersion='0',
                networkMode='both', packageType='other', installMode='managed',
                loaders=[], dependencies=package.manifest['dependencies'],
                incompatibilities=[], optionalDependencies=[],
                versionNumber=dict(zip(('major', 'minor', 'patch'), map(int, package.version.split('.')))),
                enabled=True, onlineSource=False, trustedPackage=False)


def update_entry(original, package):
    # Splice exactly one top-level YAML list item; keep all other bytes (incl. CRLF).
    text = original.decode('utf-8-sig')
    rows, index = entries(text)
    if any(row.get('name') in LEGACY_PACKAGES for row in rows):
        text = drop_rows(text, set(LEGACY_PACKAGES))
        rows, index = entries(text)
    entry = expected(package)
    if index is not None and all(rows[index].get(k) == v for k, v in entry.items()):
        return text.encode('utf-8')
    entry['installedAtTime'] = int(time.time() * 1000)
    block = yaml.safe_dump([entry], sort_keys=False, allow_unicode=True, width=1000,
                           line_break='\r\n' if '\r\n' in text else '\n')
    if not rows:
        result, rows = block, [entry]
    elif index is None:
        result = text + ('' if text.endswith('\n') else '\n') + block
        rows.append(entry)
    else:
        offsets = [m.start() for m in re.finditer(r'(?m)^- ', text)] + [len(text)]
        if len(offsets) != len(rows) + 1:
            raise ValueError('Cannot isolate DarkFogTarget row in mods.yml')
        result = text[:offsets[index]] + block + text[offsets[index+1]:]
        rows[index] = entry
    if entries(result)[0] != rows:
        raise ValueError('Updating DarkFogTarget would affect other mods.yml entries')
    return result.encode('utf-8')


def verify(package):
    root, cache, plugin, mods = destinations(package)
    raw = mods.read_bytes()
    rows, index = entries(raw.decode('utf-8-sig'))
    if index is None or not all(rows[index].get(k) == v for k, v in expected(package).items()):
        raise ValueError(f'Missing or incorrect managed entry: {PKG} {package.version}')
    if any(row.get('name') in LEGACY_PACKAGES for row in rows):
        raise ValueError('Legacy HiveTarget entry still present in mods.yml')
    if any(path.exists() for path in legacy_paths(root)):
        raise ValueError('Legacy HiveTarget cache or plugin directory still present')
    hashes = {name: sha(data) for name, data in package.files.items()}
    for folder in (cache, plugin):
        if {f.name for f in folder.iterdir()} != set(hashes):
            raise ValueError(f'Unexpected file set: {folder}')
        for name, digest in hashes.items():
            path = folder / name
            if path.is_symlink() or path.stat().st_nlink != 1 or sha(path.read_bytes()) != digest:
                raise ValueError(f'Not an independent matching copy: {path}')
    if sha(package.path.read_bytes()) != package.digest:
        raise ValueError('ZIP replaced during verification')
    return dict(package=PKG, version=package.version, zip=str(package.path),
                zip_sha256=package.digest, cache=str(cache), profile=str(plugin),
                enabled=True, mods_sha256=sha(raw), matched_sha256=hashes)


def backup(root, folders, mods, original, nested=()):
    directory = mods.parent / '_backups' / PKG
    directory.mkdir(parents=True, exist_ok=True)
    path = directory / f'{PKG}.bak-{time.time_ns()}.zip'
    with zipfile.ZipFile(path, 'x', zipfile.ZIP_DEFLATED) as archive:
        archive.writestr(mods.relative_to(root).as_posix(), original)
        for folder in folders:
            if folder.exists():
                for old in folder.iterdir():
                    if not old.is_file() or old.is_symlink():
                        raise ValueError(f'Refusing to replace non-flat package: {old}')
                    archive.write(old, old.relative_to(root).as_posix())
        for folder in nested:
            if folder.exists():
                for old in folder.rglob('*'):
                    if old.is_symlink():
                        raise ValueError(f'Refusing to archive symlink: {old}')
                    if old.is_file():
                        archive.write(old, old.relative_to(root).as_posix())
    with zipfile.ZipFile(path) as archive:
        if archive.testzip() is not None:
            raise ValueError(f'Broken TEST backup: {path}')
    log(f'backup={path} before_mods_sha256={sha(original)}')
    return directory


def install(package, guard):
    """Stage outside BepInEx, swap directories on one volume, roll back on failure."""
    root, cache, plugin, mods = destinations(package)
    original = mods.read_bytes()
    updated = update_entry(original, package)
    guard()
    stage = Path(tempfile.mkdtemp(prefix=f'.{PKG}-', dir=root))
    swaps = []
    wrote_entry = False
    try:
        fresh_targets = ((cache, 'cache'), (plugin, 'plugin'))
        targets = list(fresh_targets) + [(path, f'legacy-{i}')
                                         for i, path in enumerate(legacy_paths(root))]
        for target, label in fresh_targets:
            fresh = stage / label
            fresh.mkdir()
            for name, data in package.files.items():
                (fresh / name).write_bytes(data)
        (stage / 'new.yml').write_bytes(updated)
        (stage / 'old.yml').write_bytes(original)
        backups = backup(root, tuple(path for path, _ in fresh_targets), mods, original,
                         nested=legacy_paths(root))
        for target, label in targets:
            guard()
            if mods.read_bytes() != original:
                raise RuntimeError('Concurrent mods.yml change; refusing to overwrite')
            target.parent.mkdir(exist_ok=True)
            old = stage / (label + '.old')
            if target.exists():
                target.rename(old)
            swaps.append((target, old))
            if label in ('cache', 'plugin'):
                (stage / label).rename(target)
        guard()
        if mods.read_bytes() != original:
            raise RuntimeError('Concurrent mods.yml change before commit')
        if updated != original:
            (stage / 'new.yml').replace(mods)
            wrote_entry = True
        result = verify(package)
        if result['mods_sha256'] != sha(updated):
            raise RuntimeError('Concurrent mods.yml change during verification')
    except Exception:
        try:
            if wrote_entry and mods.read_bytes() == updated:
                (stage / 'old.yml').replace(mods)
            for target, old in reversed(swaps):
                if target.exists():
                    target.rename(stage / (old.name + '.failed'))
                if old.exists():
                    old.rename(target)
        except Exception as rollback:
            raise RuntimeError(f'Rollback incomplete; preserved recovery files: {stage}') from rollback
        shutil.rmtree(stage)
        raise
    shutil.rmtree(stage)
    for stale in sorted(backups.glob(f'{PKG}.bak-*.zip'))[:-5]:
        stale.unlink()
    return result


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--verify-only', action='store_true')
    if parser.parse_args().verify_only:
        print(json.dumps(verify(bundle()), ensure_ascii=False, indent=2))
    else:
        with locked(PACKAGE_LOCK):
            queue(bundle())


if __name__ == '__main__':
    try:
        main()
    except Exception as exc:
        raise SystemExit(f'TEST import failed: {exc}') from None

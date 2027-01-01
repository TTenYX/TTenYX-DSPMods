"""Private pythonw worker for package.py. Never launch or terminate a game."""
import argparse
import ctypes as c
from ctypes import wintypes as w
import json
import os
from pathlib import Path
import re
import time
import zipfile

import yaml

from package import (DLL, FILES, NAME, PKG, STATE, TICKET, VERSION, WORK, ZIP,
                     atomic, hashes, locked, log, require, sha, unpack)

R2 = Path(os.environ['APPDATA']) / 'r2modmanPlus-local/DysonSphereProgram'
PROFILE = R2 / 'profiles/TEST'
MODS = PROFILE / 'mods.yml'
CACHE = R2 / 'cache' / PKG / VERSION
PLUGIN = PROFILE / 'BepInEx/plugins' / PKG
# Only replace the audited online release or this tool's last verified output.
ONLINE_SHA = '3b19c6ab53de05090894425589b43044bc14b860d1a8ee450e23c721be125c6b'
ONLINE_DLL = '29ba8a504fdc5aa2424217c8e61e0f8fe3e1ab85e6bbfd0cff64f4ea25f5cae6'
GAME = 'dspgame.exe'
MANAGERS = {'r2modman.exe', 'r2modmanplus.exe'}


def blockers():
    """Toolhelp snapshot, including hidden processes. Failed enumeration is NOT idle."""
    class Entry(c.Structure):
        _fields_ = [('size', w.DWORD), ('usage', w.DWORD), ('pid', w.DWORD),
                    ('heap', c.c_void_p), ('module', w.DWORD), ('threads', w.DWORD),
                    ('parent', w.DWORD), ('priority', w.LONG), ('flags', w.DWORD),
                    ('name', w.WCHAR * 260)]

    kernel = c.WinDLL('kernel32', use_last_error=True)
    kernel.CreateToolhelp32Snapshot.restype = w.HANDLE
    handle = w.HANDLE(kernel.CreateToolhelp32Snapshot(2, 0))
    if not handle.value or handle.value == w.HANDLE(-1).value:
        raise c.WinError(c.get_last_error())
    try:
        result = {}
        entry = Entry(c.sizeof(Entry))
        if not kernel.Process32FirstW(handle, c.byref(entry)):
            raise c.WinError(c.get_last_error())
        while True:
            name = entry.name.lower()
            if name == GAME or name in MANAGERS:
                result[entry.pid] = name
            if not kernel.Process32NextW(handle, c.byref(entry)):
                if c.get_last_error() != 18:  # ERROR_NO_MORE_FILES
                    raise c.WinError(c.get_last_error())
                return result
    finally:
        kernel.CloseHandle(handle)


def close_r2(running):
    """Ask only r2modman's own windows to close; no /F, no process tree kill."""
    ui = c.WinDLL('user32', use_last_error=True)
    sent = []

    @c.WINFUNCTYPE(w.BOOL, w.HWND, w.LPARAM)
    def visit(hwnd, _):
        pid = w.DWORD()
        ui.GetWindowThreadProcessId(w.HWND(hwnd), c.byref(pid))
        if running.get(pid.value) in MANAGERS and ui.IsWindowVisible(w.HWND(hwnd)):
            if ui.PostMessageW(w.HWND(hwnd), 0x0010, 0, 0):  # WM_CLOSE
                sent.append(pid.value)
        return True

    if not ui.EnumWindows(visit, 0):
        raise c.WinError(c.get_last_error())
    log(f'R2 close requested: {sent}; waiting for complete exit')


def patch_entry(raw):
    """Patch just two boolean scalars, preserving all other bytes (including CRLF)."""
    text = raw.decode('utf-8')
    entries = yaml.safe_load(text)
    matches = [i for i, e in enumerate(entries) if e['name'].casefold() == PKG.casefold()]
    require(len(matches) == 1, 'missing/ambiguous TEST entry')
    index = matches[0]
    entry = entries[index]
    require(entry['name'] == PKG and entry['authorName'] == 'TTenYX' and entry['displayName'] == NAME
            and entry['installMode'] == 'managed' and entry['versionNumber'] == dict(major=1, minor=1, patch=8),
            'unexpected managed TEST entry or version')
    starts = [m.start() for m in re.finditer(r'(?m)^- manifestVersion: ', text)]
    require(len(starts) == len(entries), 'unexpected mods.yml layout')
    starts.append(len(text))
    start, end = starts[index:index + 2]
    block = text[start:end]
    require(len(re.findall(r'(?m)^  name:', block)) == 1, 'ambiguous package name')
    enabled = entry['enabled']
    for key, value in [('enabled', True), ('onlineSource', False)]:
        pattern = rf'(?m)^  {key}: (true|false)(?=\r?$)'
        require(re.findall(pattern, block) == [str(entry[key]).lower()], f'ambiguous {key}')
        entry[key] = value
        block = re.sub(pattern, f'  {key}: {str(value).lower()}', block)
    new = text[:start] + block + text[end:]
    require(yaml.safe_load(new) == entries, 'unexpected YAML changes')
    return new.encode('utf-8'), enabled


def read_file(path):
    require(path.resolve(strict=True) == path and path.is_file() and path.stat().st_nlink == 1,
            f'non-regular or linked file: {path}')
    return path.read_bytes()


def snapshot():
    raw = read_file(MODS)
    updated, enabled = patch_entry(raw)
    before = {MODS: raw}
    for folder, suffix in [(CACHE, ''), (PLUGIN, '' if enabled else '.old')]:
        require(folder.resolve(strict=True) == folder, f'linked directory: {folder}')
        require({p.name for p in folder.iterdir()} == {f + suffix for f in FILES},
                f'unknown files or inconsistent enabled state: {folder}')
        for f in FILES:
            p = folder / (f + suffix)
            before[p] = read_file(p)
            require(before[p] == before[CACHE / f], f'cache/profile divergence: {p}')
    return before, updated


def backup(before, request):
    folder = STATE / 'backups'
    folder.mkdir(exist_ok=True)
    path = folder / f'{time.strftime("%Y%m%d-%H%M%S")}-{request}.zip'
    saved = {p.relative_to(R2).as_posix(): b for p, b in before.items()}
    saved['manifest.json'] = json.dumps(hashes(saved), indent=2).encode()
    with zipfile.ZipFile(path, 'x', zipfile.ZIP_DEFLATED) as z:
        for name, blob in saved.items():
            z.writestr(name, blob)
    with zipfile.ZipFile(path) as z:
        require(all(z.read(k) == v for k, v in saved.items()), 'backup readback failed')
    log(f'BACKUP {path} sha256={sha(path.read_bytes())}')


def candidate(ticket):
    blob = read_file(ZIP)
    require(sha(blob) == ticket['zip'], 'unapproved dist ZIP')
    return unpack(blob, ticket['dll'])


def preflight(ticket, files):
    before, updated = snapshot()
    current = {f: before[CACHE / f] for f in FILES}
    if hashes(current) != ticket['installed'] and current != files:
        online = read_file(ZIP.with_name('TTenYX-' + ZIP.name))
        require(sha(online) == ONLINE_SHA and current == unpack(online, ONLINE_DLL),
                'not the known online release or last verified local install')
    after = {folder / f: b for folder in (CACHE, PLUGIN) for f, b in files.items()}
    after[MODS] = updated
    return before, after


def change(path, old, new):
    """Compare first, never delete an unrecognized file (including during rollback)."""
    if old is None:
        require(not os.path.lexists(path), f'file appeared: {path}')
    else:
        require(read_file(path) == old, f'concurrent edit: {path}')
    if new is None:
        path.unlink()
    else:
        atomic(path, new)


def install(ticket, files, before, after):
    if before != after:
        backup(before, ticket['id'])
    require(snapshot()[0] == before, 'TEST changed after preflight')
    require(candidate(ticket) == files, 'package changed after preflight')
    if blockers():
        return False
    changed = []
    try:
        # Cache, plugin files, disabled counterparts, and only then the YAML entry.
        paths = [p for p in after if p != MODS] + list(before.keys() - after.keys()) + [MODS]
        for path in paths:
            old, new = before.get(path), after.get(path)
            if old != new:
                require(not blockers(), 'write window lost during import')
                change(path, old, new)
                changed.append(path)
        actual, _ = snapshot()
        require(hashes(actual) == hashes(after) and candidate(ticket) == files, 'readback mismatch')
        require(not blockers(), 'write window lost during verification')
        ticket['installed'] = hashes(files)
        ticket['done'] = True
        atomic(TICKET, json.dumps(ticket).encode())
    except BaseException:
        conflicts = []
        for path in reversed(changed):
            try:
                change(path, after.get(path), before.get(path))
            except Exception as exc:
                conflicts.append(str(exc))
        require(not conflicts, f'rollback conflicts: {conflicts}; see backup')
        require(snapshot()[0] == before, 'rollback mismatch; see backup')
        log('ROLLBACK verified')
        raise
    log(f"OK TEST {PKG} {VERSION} {ticket['id']} zip={ticket['zip']} "
        f"zip=cache=plugins {ticket['installed']} mods.yml={sha(actual[MODS])} enabled=true onlineSource=false")
    return True


def watch(request):
    log(f'WAIT {request}; never closes DSPGAME')
    quiet = 0
    closing = None
    while True:
        # Never hold the workspace lock while waiting for the game. Each new approved
        # package has its own worker; superseded workers must not close R2 or install.
        with locked(WORK / 'r2-auto-deploy.lock'), locked(STATE / 'queue.lock'):
            ticket = json.loads(TICKET.read_bytes())
            if ticket['id'] != request or ticket.get('done'):
                log(f'SKIP {request} superseded or complete')
                return
            running = blockers()
            quiet = 0 if running else quiet + 1
            if GAME in running.values():
                closing = None
            elif running and closing != running:
                files = candidate(ticket)
                before, after = preflight(ticket, files)
                if GAME not in blockers().values() and before != after:
                    close_r2(running)
                closing = running
            elif quiet >= 3:
                files = candidate(ticket)
                if install(ticket, files, *preflight(ticket, files)):
                    return
                quiet = 0
        time.sleep(1)


if __name__ == '__main__':
    parser = argparse.ArgumentParser()
    parser.add_argument('--request', required=True)
    try:
        watch(parser.parse_args().request)
    except Exception as exc:
        log(f'ERROR {type(exc).__name__}: {exc}')
        raise SystemExit(1)

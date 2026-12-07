#!/usr/bin/env python3
"""Test a possible local save barrier using only new, synthetic objects.

By default uses only synthetic objects. --host-read-only also checks the
existing protected paths and their mandatory labels without locking them,
writing bytes, or modifying ACLs. Neither action runs the game,
changes Steam or alters the production launcher/token. Not a game receipt.
"""
import argparse
from contextlib import contextmanager
import ctypes as C
from ctypes import wintypes as W
import hashlib
import json
import os
from pathlib import Path
import runpy
import sys
import tempfile
import uuid

API = runpy.run_path(str(Path(__file__).resolve().with_name('run-isolated-test.py')))
need, check = API['need'], API['callcheck']
FILE_READ_DATA, FILE_WRITE_DATA, FILE_APPEND_DATA, DELETE = 1, 2, 4, 0x10000
SHARE_READ, SHARE_ALL, OPEN_EXISTING, OPEN_REPARSE_POINT = 1, 7, 3, 0x00200000
SHARING_VIOLATION = 32


def require_denial(description, mutation):
    try:
        mutation()
    except PermissionError:
        return
    raise API['Blocked'](f'Synthetic {description} was not denied')


@contextmanager
def low_sample_token(win):
    source, child = W.HANDLE(), W.HANDLE()
    label = C.c_void_p()
    try:
        check(win.OpenProcessToken(win.GetCurrentProcess(), API['TOKEN_FOR_RESTRICT'], C.byref(source)), 'query the host token')
        # This token is exclusively for the no-game sample. Keep the game launcher unchanged.
        check(win.CreateRestrictedToken(source, 1, 0, None, 0, None, 0, None, C.byref(child)), 'prepare a diagnostic token')
        check(win.ConvertStringSidToSidW(API['LOW_IL'], C.byref(label)), 'convert Low integrity SID')
        integrity = API['SID_AND_ATTRIBUTES'](label, 0x20)
        check(win.SetTokenInformation(child, 25, C.byref(integrity), C.sizeof(integrity) + win.GetLengthSid(label)),
              'label the sample token')
        verify_low(win, child)
        yield child
    finally:
        if label.value:
            win.LocalFree(label)
        for h in (child, source):
            if h.value:
                win.CloseHandle(h)


def verify_low(win, token):
    integrity = API['SID_AND_ATTRIBUTES'].from_buffer(win.token_info(token, 25))
    need(win.sid_text(integrity.Sid) == API['LOW_IL'], 'Sample is not Low integrity')
    policy = W.DWORD.from_buffer(win.token_info(token, 27)).value  # TOKEN_MANDATORY_POLICY
    need(policy & 1, 'Sample token lacks NO_WRITE_UP')
    need(not W.DWORD.from_buffer(win.token_info(token, 26)).value, 'Sample must not have UIAccess')
    need(not W.DWORD.from_buffer(win.token_info(token, 20)).value, 'Sample must not be elevated')
    need(not W.DWORD.from_buffer(win.token_info(token, 24)).value, 'Sample must not virtualize writes')
    privileges = win.token_info(token, 3)  # TOKEN_PRIVILEGES
    count = W.DWORD.from_buffer(privileges).value
    need(C.sizeof(privileges) >= 4 + 12 * count, 'Invalid sample privilege table')
    for i in range(count):
        low_part, high_part, attrs = (W.DWORD.from_buffer(privileges, 4 + 12 * i + 4 * field).value for field in range(3))
        need((low_part, high_part) == (23, 0) or attrs & 0x2 == 0, 'Sample retained an enabled privilege beyond bypass-traverse checking')


def open_test(win, path, access, share=SHARE_ALL):
    h = win.CreateFileW(str(path), access, share, None, OPEN_EXISTING, OPEN_REPARSE_POINT, None)
    if h == API['BAD_HANDLE']:
        return C.get_last_error()
    win.CloseHandle(h)
    return 0


@contextmanager
def read_fence(win, path):
    # Purely an OPEN_EXISTING read handle, excluding new write/delete shares.
    # The experiment deliberately uses a disposable file, never a player's save.
    h = win.CreateFileW(str(path), FILE_READ_DATA, SHARE_READ, None, OPEN_EXISTING, OPEN_REPARSE_POINT, None)
    if h == API['BAD_HANDLE']:
        raise API['winerr']('open synthetic fence')
    try:
        yield
    finally:
        win.CloseHandle(h)


def probe_low_gui(win, token, scratch):
    interpreter = API['disk_path'](sys.executable)
    API['no_reparse_ancestors'](interpreter)
    API['regular'](interpreter)
    need(interpreter.name.casefold() == 'python.exe', 'Unexpected probe executable')
    nonce = uuid.uuid4().hex
    marker = scratch / 'window-result.txt'
    argv = [str(interpreter), '-I', '-B', '-S', '-c', API['GUI_PROBE_SOURCE'], str(marker), nonce]
    child = win.suspended_child(token, interpreter, scratch, argv, dict(os.environ))
    try:
        need(API['same'](win.image(child.hProcess), interpreter), 'Child is not the exact probe interpreter')
        actual = W.HANDLE()
        check(win.OpenProcessToken(child.hProcess, 8, C.byref(actual)), 'verify the suspended probe token')
        try:
            verify_low(win, actual)
        finally:
            win.CloseHandle(actual)
        need(win.ResumeThread(child.hThread) == 1, 'Cannot resume the non-game probe')
        need(win.WaitForSingleObject(child.hProcess, 5000) == 0 and win.child_exit(child.hProcess) == 0,
             'The non-game hidden window did not initialize')
        need(marker.read_bytes() == f'entry\ngui-ready:{nonce}\n'.encode('ascii'), 'Probe did not create and destroy its window')
    finally:
        if win.child_exit(child.hProcess) is None:
            win.TerminateProcess(child.hProcess, 2)  # Our synthetic probe only.
            win.WaitForSingleObject(child.hProcess, 5000)
        win.CloseHandle(child.hThread)
        win.CloseHandle(child.hProcess)


def run(win, root):
    win.no_game()
    with tempfile.TemporaryDirectory(prefix='save-fence-canary-', dir=root) as directory:
        factory = Path(directory)
        protected, scratch = factory / 'synthetic-protected', factory / 'synthetic-run'
        protected.mkdir()
        scratch.mkdir()
        win.grant(scratch, API['random_sid']())  # Low label on this new directory only.
        observed = mandatory_labels(win, {'canary': (protected, API['PROBE_DIR'])})
        need(observed['directories'] == {'implicit-medium': 1}, 'Synthetic protected directory is not implicitly Medium')
        try:
            mandatory_labels(win, {'canary': (scratch, API['PROBE_DIR'])})
        except API['Blocked'] as error:
            need('below Medium' in str(error), f'Unexpected error querying the explicitly Low directory: {error}')
        else:
            raise API['Blocked']('Mandatory label verifier accepted a Low directory as protected')
        saved = protected / '_lastexit_.dsv'
        unfenced = protected / 'unlocked-control.dsv'
        pending = scratch / 'synthetic-new.dsv'
        alias = scratch / 'synthetic-hard-link.dsv'
        missing = protected / 'synthetic-new.dsv'
        source_bytes = b'SYNTHETIC FILE --- not a DSP save\n'
        for path in (saved, unfenced):
            API['exclusive_bytes'](path, source_bytes)
        API['exclusive_bytes'](pending, b'synthetic replacement\n')
        os.link(saved, alias)
        need(API['save_stamp'](saved.stat()) == API['save_stamp'](alias.stat()), 'Hard-link control does not link the same object')
        rights = (FILE_WRITE_DATA, FILE_APPEND_DATA, DELETE)
        for access in rights:
            need(open_test(win, saved, access) == 0, 'The ordinary control was already blocked')
        with read_fence(win, saved):
            sharing = {}
            for path in (saved, alias):
                need(open_test(win, path, FILE_READ_DATA) == 0, 'A read-only consumer was blocked')
                sharing[path.name] = {hex(access): open_test(win, path, access) for access in rights}
        need(all(open_test(win, saved, access) == 0 for access in rights), 'The scoped fence was not released')
        # Keep the failing hard-link control visible; a share fence is not a
        # general write/delete boundary. Test the independent Low sample without it.
        with low_sample_token(win) as token:
            with win.impersonate(token):
                for name, access in API['PROBE_DIR'].items():
                    need(win.probe_denied(protected, access), f'Low sample can {name} on a protected directory')
                for path in (saved, unfenced):
                    for name, access in API['PROBE_FILE'].items():
                        need(win.probe_denied(path, access), f'Low sample can {name} on a protected file')
                require_denial('create in protected directory', lambda: API['exclusive_bytes'](missing, b'denial control only'))
                require_denial('replace protected file', lambda: os.replace(pending, saved))
                require_denial('delete original protected file', saved.unlink)
                def open_alias_for_append():
                    with alias.open('ab'):
                        pass

                require_denial('open protected file for append via a hard link', open_alias_for_append)
            probe_low_gui(win, token, scratch)
        need(saved.read_bytes() == source_bytes and not missing.exists() and pending.is_file(), 'Synthetic protected save changed')
    win.no_game()
    return {'state': 'SYNTHETIC_COMPARISON_NO_GAME', 'game_started': False, 'real_save_files_touched': False,
            'hidden_window_created_and_destroyed': True, 'low_sample_checked_create_replace_delete_and_alias_append': True,
            'read_fence_results_win32': sharing, 'read_fence_denied_all_tested_rights': all(
                outcome == SHARING_VIOLATION for row in sharing.values() for outcome in row.values()), 'fence_released': True}


class AclHeader(C.Structure):
    _fields_ = [('revision', C.c_ubyte), ('reserved', C.c_ubyte), ('size', W.WORD), ('count', W.WORD), ('reserved2', W.WORD)]


class AceHeader(C.Structure):
    _fields_ = [('type', C.c_ubyte), ('flags', C.c_ubyte), ('size', W.WORD), ('policy', W.DWORD)]


def mandatory_labels(win, paths):
    get_ace = C.WinDLL('advapi32.dll', use_last_error=True, winmode=0x800).GetAce
    get_ace.restype, get_ace.argtypes = W.BOOL, [C.c_void_p, W.DWORD, C.POINTER(C.c_void_p)]
    counts = {'directories': {}, 'files': {}}
    for path, rights in paths.values():
        # Do not follow or alter a terminal link here. The production access
        # probe covers both ends; this label diagnostic accepts only plain paths.
        need(not (path.lstat().st_file_attributes & 0x400), f'No MIC conclusion for a reparse point: {path}')
        sacl, descriptor = C.c_void_p(), C.c_void_p()
        try:
            status = win.GetNamedSecurityInfoW(str(path), 1, 0x10, None, None, None, C.byref(sacl), C.byref(descriptor))
            need(status == 0 and descriptor.value, f'Cannot read the mandatory label (Win32 {status}): {path}')
            labels = []
            if sacl.value:
                for index in range(AclHeader.from_address(sacl.value).count):
                    addr = C.c_void_p()
                    check(get_ace(sacl, index, C.byref(addr)), 'read a label ACE')
                    ace = AceHeader.from_address(addr.value)
                    if ace.type == 0x11 and ace.flags & 8 == 0:  # SYSTEM_MANDATORY_LABEL_ACE, not inherit-only.
                        need(ace.size >= 20, 'Malformed mandatory label ACE')
                        labels.append((win.sid_text(addr.value + C.sizeof(AceHeader)), ace.policy))
            need(len(labels) <= 1, f'Ambiguous mandatory labels on {path}')
            if labels:
                sid, mask = labels[0]
                need(sid.startswith('S-1-16-') and int(sid.rsplit('-', 1)[1]) >= 8192 and mask & 1,
                     f'An explicit label permits Low write-up or is below Medium: {path}')
                key = f'{sid};mask={mask}'
            else:
                key = 'implicit-medium'
            row = counts['directories' if rights is API['PROBE_DIR'] else 'files']
            row[key] = row.get(key, 0) + 1
        finally:
            if descriptor.value:
                win.LocalFree(descriptor)
    return counts


def host_read_only(win, root):
    # Derive the live paths using the production parser (no relabel or ACL edits).
    _, game, source_test = API['decide_inputs'](win, argparse.Namespace(workspace=root, game=API['DEFAULT_GAME']))
    before = API['save_inventory'](win, game)
    dirs, files, *_ = API['protection_paths'](win, game, source_test)
    paths = API['protected_access_paths'](dirs, files)
    labels = mandatory_labels(win, paths)
    with low_sample_token(win) as token:
        protected = API['prove_denials'](win, token, game, source_test)
    need(protected['paths_sha256'] == hashlib.sha256(API['json_bytes'](sorted(paths))).hexdigest(),
         'Mandatory label and direct access path sets differ')
    after = API['save_inventory'](win, game)
    comparison = API['compare_save_inventory'](before, after)
    need(comparison['unchanged'], 'Host inventory changed during the read-only diagnostic')
    return {'state': 'LOW_SAMPLE_DIRECT_ACCESS_CHECKS_PASS_NO_GAME', 'game_started': False,
            'protected_directories': protected['checked_directories'], 'protected_files': protected['checked_files'],
            'protected_paths_sha256': protected['paths_sha256'], 'mandatory_labels': labels, 'save_inventory': comparison,
            'note': 'Snapshot of tested OPEN_EXISTING rights only; no game acceptance or launcher mode.'}


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--host-read-only', action='store_true')
    args = parser.parse_args()
    try:
        host = API['Win']()
        with host.mutex():
            host.no_game()
            isolated = API['workspace_path'](host, r'X:\SorterReverser-Isolated')
            need(isolated.is_dir(), 'Existing private workspace is required')
            result = host_read_only(host, isolated) if args.host_read_only else run(host, isolated)
            host.no_game()
            print(json.dumps(result, indent=2))
    except (API['Blocked'], OSError, ValueError) as exc:
        print(json.dumps({'state': 'BLOCKED', 'game_started': False, 'error': str(exc)}), file=sys.stderr)
        sys.exit(2)

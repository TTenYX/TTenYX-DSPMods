#!/usr/bin/env python3
"""SorterReverser one-shot Windows test harness. Only `launch` can start DSP.

Run `preflight` first (no file writes or game start), then `prepare` (fresh copy).
`status --request ID` reads the receipt; `diagnose-gui --request ID` tests only a
hidden-window probe without starting a game or using up the request. `launch`
never signals a pre-existing game and never retries. This is local document/save
isolation, not OS or Steam virtualization.
"""

import argparse
import base64
from contextlib import contextmanager
import ctypes as C
from ctypes import wintypes as W
from datetime import datetime, timedelta, timezone
import hashlib
import json
import msvcrt
import os
from pathlib import Path
import re
import secrets
import shutil
import stat
import struct
import subprocess
import sys
import time
import uuid

PROJECT = Path(__file__).resolve().parent.parent
DEFAULT_GAME = r'D:\Program Files (x86)\Steam\steamapps\common\Dyson Sphere Program'
GAME_NAME = 'Dyson Sphere Program'
GAME_EXE = 'DSPGAME.exe'
GAME_BUILD = '0.10.35.29642'
MANAGED = 'DSPGAME_Data/Managed/Assembly-CSharp.dll'
STEAM_MODULE = 'DSPGAME_Data/Plugins/x86_64/steam_api64.dll'
MONO_MODULE = 'MonoBleedingEdge/EmbedRuntime/mono-2.0-bdwgc.dll'
PINNED = {
    GAME_EXE: 'a4b0ab1ec431f1b3c48334784a7a461f3b0dc58693fc5e5577345aa413416065',
    'UnityPlayer.dll': 'b07814a510eea3f8b66a25117ab602237037d74668e6ce1f8de92f60c0ef28c4',
    'winhttp.dll': 'cf9dd372ca0ddbe01153502c49f8f756197bb260001792fe766f6c0242dc7fc0',
    'steam_appid.txt': '4e06bec4fa1f0f8812138a50cb2384d27b0cf86b5c5c570cab05c915ef07c937',
    MANAGED: '4b7be590d837495f24e1fb15cc4be5363ba9d23bd2b2b396187cf42a47b2c099',
    STEAM_MODULE: '473f5a312b56519f347741b63f3dea590946b96ea40ef3803d5f452c39af2f1e',
}
# Current installed game layout, as used by DSPBlueprintStudio/gamecheck. Copy
# every file of the runtime/resources in these trees, not the r2modman profile,
# backups, disabled plug-ins, launch shortcuts, or the real Configs/path.txt.
GAME_DIRS = ('DSPGAME_Data', 'MonoBleedingEdge', 'Locale', 'Updates', 'Icarus', 'Verta', 'Wiki')
GAME_FILES = (GAME_EXE, 'UnityPlayer.dll', 'winhttp.dll', 'steam_appid.txt')
CORE_DLLS = ('0Harmony.dll', '0Harmony20.dll', 'BepInEx.dll', 'BepInEx.Harmony.dll',
             'BepInEx.Preloader.dll', 'HarmonyXInterop.dll', 'Mono.Cecil.dll', 'Mono.Cecil.Mdb.dll',
             'Mono.Cecil.Pdb.dll', 'Mono.Cecil.Rocks.dll', 'MonoMod.RuntimeDetour.dll', 'MonoMod.Utils.dll')
MAIN_DLL = 'SorterReverser.dll'
SELF_DLL = 'SorterReverser.SelfTest.dll'
MAIN_REL = 'TEST/BepInEx/plugins/TTenYX-SorterReverser/' + MAIN_DLL
SELF_REL = 'TEST/BepInEx/plugins/SorterReverser.SelfTest/' + SELF_DLL
INI = (b'[UnityDoorstop]\r\nenabled=true\r\ntargetAssembly=BepInEx\\core\\BepInEx.Preloader.dll\r\n'
       b'redirectOutputLog=false\r\nignoreDisableSwitch=false\r\ndllSearchPathOverride=\r\n')
# The command-line --doorstop-target overrides the stock relative INI value.
# It selects the quarantined external TEST (the same mechanism as r2modman).
BAD_HANDLE = C.c_void_p(-1).value
TOKEN_FOR_RESTRICT = 0x0001 | 0x0002 | 0x0004 | 0x0008 | 0x0080
PROBE_SECURITY = {'delete': 0x10000, 'change_acl': 0x40000, 'take_ownership': 0x80000,
                  'write_attributes': 0x100, 'write_extended_attributes': 0x10}
PROBE_DIR = {'add_file': 0x2, 'add_directory': 0x4, 'delete_child': 0x40, **PROBE_SECURITY}
PROBE_FILE = {'write_data': 0x2, 'append_data': 0x4, **PROBE_SECURITY}
LOW_IL = 'S-1-16-4096'
ISOLATION_MODES = ('original', 'low-mic')

GUI_PREFLIGHT_PASS = {'state': 'GUI_PREFLIGHT_PASS_NO_GAME', 'spawned': False, 'probe_exit_code': 0}

# Use the game's token policy, working directory and desktop request with a
# known interpreter and a hidden window, never Unity or Steam code.
GUI_PROBE_SOURCE = r'''
import sys
with open(sys.argv[1], 'xb') as marker:
    marker.write(b'entry\n')
    marker.flush()
    import ctypes as c
    from ctypes import wintypes as w
    library = c.WinDLL('user32.dll', use_last_error=True, winmode=0x800)  # LOAD_LIBRARY_SEARCH_SYSTEM32
    create = library.CreateWindowExW
    create.restype = w.HWND
    create.argtypes = [w.DWORD, w.LPCWSTR, w.LPCWSTR, w.DWORD, c.c_int, c.c_int, c.c_int, c.c_int,
                       w.HWND, w.HMENU, w.HINSTANCE, c.c_void_p]
    destroy = library.DestroyWindow
    destroy.restype, destroy.argtypes = w.BOOL, [w.HWND]
    window = create(0, 'STATIC', 'SorterReverser compatibility probe', 0, 0, 0, 1, 1,
                    None, None, None, None)
    error = c.get_last_error()
    if not window:
        marker.write(('CreateWindowExW failed: ' + str(error) + '\n').encode('ascii'))
        sys.exit(3)
    if not destroy(window):
        sys.exit(4)
    marker.write(('gui-ready:' + sys.argv[2] + '\n').encode('ascii'))
'''


class Blocked(RuntimeError):
    pass


def need(condition, reason):
    if not condition:
        raise Blocked(reason)


def utc():
    return datetime.now(timezone.utc).isoformat(timespec='milliseconds')


def filetime_utc(ticks):
    return (datetime(1601, 1, 1, tzinfo=timezone.utc) + timedelta(microseconds=ticks // 10)).isoformat()


def winerr(api):
    return OSError(f'{api}: {C.WinError(C.get_last_error())}')


def callcheck(value, api):
    if not value:
        raise winerr(api)
    return value


def sha(path):
    with path.open('rb') as f:
        return hashlib.file_digest(f, 'sha256').hexdigest()


def same(a, b):
    return os.path.normcase(os.path.normpath(a)) == os.path.normcase(os.path.normpath(b))


def below(path, root):
    return same(path, root) or any(same(p, root) for p in Path(path).parents)


def disjoint(a, b):
    return not below(a, b) and not below(b, a)


def request_id(s):
    if not re.fullmatch(r'[0-9a-f]{32}', s):
        raise argparse.ArgumentTypeError('request must be a lower-case UUID in N format')
    return s


def lexists(path):
    return os.path.lexists(path)


def regular(path, directory=False, *, single_link=False):
    info = path.lstat()
    need(not (info.st_file_attributes & 0x400) and not stat.S_ISLNK(info.st_mode), f'Reparse point refused: {path}')
    need(stat.S_ISDIR(info.st_mode) if directory else stat.S_ISREG(info.st_mode), f'Unexpected file type: {path}')
    need(not single_link or info.st_nlink == 1, f'Hard link refused: {path}')
    return info


def no_reparse_ancestors(path):
    for p in reversed(path.parents):
        regular(p, directory=True)


def under_root(path, root):
    need(below(path, root), f'Not inside the test workspace: {path}')
    no_reparse_ancestors(path)


def disk_path(p):
    whole = os.fspath(p)
    need(re.match(r'^[A-Za-z]:[\\/]', whole, re.ASCII) and ':' not in whole[2:],
         f'Use a local absolute drive pathname (no UNC, device path, or ADS): {p}')
    return Path(os.path.abspath(whole))


def tree_entries(root, *, single_links=False):
    regular(root, directory=True)
    for entry in sorted(root.iterdir(), key=lambda p: p.name.lower()):
        st = entry.lstat()
        need(not (st.st_file_attributes & 0x400), f'Reparse point refused: {entry}')
        if stat.S_ISDIR(st.st_mode):
            yield entry, True
            yield from tree_entries(entry, single_links=single_links)
        else:
            regular(entry, single_link=single_links)
            yield entry, False


def all_files(root, *, single_links=False):
    return (entry for entry, is_dir in tree_entries(root, single_links=single_links) if not is_dir)


def exclusive_bytes(path, data):
    no_reparse_ancestors(path)
    with path.open('xb') as out:
        out.write(data)
        out.flush()
        os.fsync(out.fileno())


def json_bytes(value):
    return (json.dumps(value, ensure_ascii=True, sort_keys=True, indent=2) + '\n').encode('utf-8')


def new_json(path, value):
    exclusive_bytes(path, json_bytes(value))


def set_json(path, value):
    part = path.with_name('.' + path.name + '-' + uuid.uuid4().hex + '.part')
    exclusive_bytes(part, json_bytes(value))
    if lexists(path):
        regular(path, single_link=True)
    os.replace(part, path)


def load_json(path):
    regular(path, single_link=True)
    with path.open('r', encoding='utf-8') as reader:
        return json.load(reader)


class SID_AND_ATTRIBUTES(C.Structure):
    _fields_ = [('Sid', C.c_void_p), ('Attributes', W.DWORD)]


class TRUSTEE(C.Structure):
    _fields_ = [('pMultipleTrustee', C.c_void_p), ('MultipleTrusteeOperation', C.c_int),
                ('TrusteeForm', C.c_int), ('TrusteeType', C.c_int), ('ptstrName', C.c_void_p)]


class EXPLICIT_ACCESS(C.Structure):
    _fields_ = [('grfAccessPermissions', W.DWORD), ('grfAccessMode', C.c_int),
                ('grfInheritance', W.DWORD), ('Trustee', TRUSTEE)]


class STARTUPINFO(C.Structure):
    _fields_ = [('cb', W.DWORD), ('lpReserved', W.LPWSTR), ('lpDesktop', W.LPWSTR), ('lpTitle', W.LPWSTR),
                ('dwX', W.DWORD), ('dwY', W.DWORD), ('dwXSize', W.DWORD), ('dwYSize', W.DWORD),
                ('dwXCountChars', W.DWORD), ('dwYCountChars', W.DWORD), ('dwFillAttribute', W.DWORD),
                ('dwFlags', W.DWORD), ('wShowWindow', W.WORD), ('cbReserved2', W.WORD),
                ('lpReserved2', C.c_void_p), ('hStdInput', W.HANDLE), ('hStdOutput', W.HANDLE), ('hStdError', W.HANDLE)]


class PROCESS_INFORMATION(C.Structure):
    _fields_ = [('hProcess', W.HANDLE), ('hThread', W.HANDLE), ('dwProcessId', W.DWORD), ('dwThreadId', W.DWORD)]


class PROCESSENTRY32(C.Structure):
    _fields_ = [('dwSize', W.DWORD), ('cntUsage', W.DWORD), ('th32ProcessID', W.DWORD),
                ('th32DefaultHeapID', C.c_size_t), ('th32ModuleID', W.DWORD), ('cntThreads', W.DWORD),
                ('th32ParentProcessID', W.DWORD), ('pcPriClassBase', W.LONG), ('dwFlags', W.DWORD),
                ('szExeFile', W.WCHAR * 260)]


class Win:
    def __init__(self):
        K = C.WinDLL('kernel32', use_last_error=True)
        A = C.WinDLL('advapi32', use_last_error=True)
        S = C.WinDLL('shell32', use_last_error=True)
        B, D, H, L, V, U, P = W.BOOL, W.DWORD, W.HANDLE, W.LPCWSTR, C.c_void_p, W.UINT, C.POINTER
        for lib, name, result, args in (
            (K, 'GetCurrentProcess', H, []), (K, 'CloseHandle', B, [H]), (K, 'LocalFree', V, [V]),
            (K, 'GetSystemDirectoryW', U, [W.LPWSTR, U]),
            (K, 'QueryDosDeviceW', D, [L, W.LPWSTR, D]), (K, 'GetDriveTypeW', U, [L]),
            (K, 'GetVolumeInformationW', B, [L, W.LPWSTR, D, P(D), P(D), P(D), W.LPWSTR, D]),
            (K, 'CreateFileW', H, [L, D, D, V, D, D, H]),
            (K, 'CreateToolhelp32Snapshot', H, [D, D]),
            (K, 'Process32FirstW', B, [H, P(PROCESSENTRY32)]), (K, 'Process32NextW', B, [H, P(PROCESSENTRY32)]),
            (K, 'CreateMutexW', H, [V, B, L]), (K, 'ReleaseMutex', B, [H]),
            (K, 'WaitForSingleObject', D, [H, D]), (K, 'OpenProcess', H, [D, B, D]),
            (K, 'QueryFullProcessImageNameW', B, [H, D, W.LPWSTR, P(D)]),
            (K, 'GetProcessTimes', B, [H, P(W.FILETIME), P(W.FILETIME), P(W.FILETIME), P(W.FILETIME)]),
            (K, 'ProcessIdToSessionId', B, [D, P(D)]),
            (K, 'K32EnumProcessModulesEx', B, [H, P(H), D, P(D), D]),
            (K, 'K32GetModuleFileNameExW', D, [H, H, W.LPWSTR, D]),
            (K, 'GetExitCodeProcess', B, [H, P(D)]), (K, 'ResumeThread', D, [H]),
            (K, 'TerminateProcess', B, [H, U]),
            (A, 'OpenProcessToken', B, [H, D, P(H)]), (A, 'ConvertStringSidToSidW', B, [L, P(V)]),
            (A, 'CreateRestrictedToken', B, [H, D, D, V, D, V, D, P(SID_AND_ATTRIBUTES), P(H)]),
            (A, 'IsTokenRestricted', B, [H]), (A, 'ImpersonateLoggedOnUser', B, [H]),
            (A, 'SetTokenInformation', B, [H, C.c_int, V, D]), (A, 'GetLengthSid', D, [V]),
            (A, 'GetTokenInformation', B, [H, C.c_int, V, D, P(D)]), (A, 'ConvertSidToStringSidW', B, [V, P(V)]),
            (A, 'GetNamedSecurityInfoW', D, [L, C.c_int, D, P(V), P(V), P(V), P(V), P(V)]),
            (A, 'SetNamedSecurityInfoW', D, [L, C.c_int, D, V, V, V, V]),
            (A, 'SetEntriesInAclW', D, [D, P(EXPLICIT_ACCESS), V, P(V)]),
            (A, 'ConvertStringSecurityDescriptorToSecurityDescriptorW', B, [L, D, P(V), P(D)]),
            (A, 'GetSecurityDescriptorSacl', B, [V, P(B), P(V), P(B)]),
            (A, 'RevertToSelf', B, []),
            (A, 'CreateProcessAsUserW', B, [H, L, W.LPWSTR, V, V, B, D, V, L, P(STARTUPINFO), P(PROCESS_INFORMATION)]),
            (S, 'SHGetFolderPathW', C.c_long, [H, C.c_int, H, D, W.LPWSTR]),
        ):
            api = getattr(lib, name)
            api.restype, api.argtypes = result, args
            setattr(self, name, api)
        buf = C.create_unicode_buffer(32768)
        size = callcheck(self.GetSystemDirectoryW(buf, len(buf)), 'GetSystemDirectoryW')
        need(size < len(buf), 'System directory buffer truncated')
        self.system = Path(buf.value)

    def fixed_ntfs(self, path):
        buf = C.create_unicode_buffer(32768)
        callcheck(self.QueryDosDeviceW(path.drive, buf, len(buf)), 'QueryDosDeviceW')
        need(buf.value.lower().startswith('\\device\\harddiskvolume') and self.GetDriveTypeW(path.anchor) == 3,
             f'An actual fixed storage volume is required (no SUBST or network drive): {path}')
        fs = C.create_unicode_buffer(32)
        callcheck(self.GetVolumeInformationW(path.anchor, None, 0, None, None, None, fs, len(fs)), 'GetVolumeInformationW')
        need(fs.value == 'NTFS', f'NTFS is required for isolation ACLs: {path}')

    @contextmanager
    def mutex(self):
        handle = callcheck(self.CreateMutexW(None, False, r'Global\TTenYX.SorterReverser.IsolatedTest'), 'CreateMutexW')
        owned = False
        try:
            result = self.WaitForSingleObject(handle, 0)
            owned = result in (0, 0x80)
            need(owned, 'Another isolated harness holds the run mutex (or mutex acquisition failed)')
            yield
        finally:
            if owned:
                self.ReleaseMutex(handle)
            self.CloseHandle(handle)

    def processes(self):
        snapshot = self.CreateToolhelp32Snapshot(2, 0)
        if snapshot == BAD_HANDLE:
            raise winerr('CreateToolhelp32Snapshot')
        try:
            item = PROCESSENTRY32()
            item.dwSize = C.sizeof(item)
            callcheck(self.Process32FirstW(snapshot, C.byref(item)), 'Process32FirstW')
            found = {}
            while True:
                found[item.th32ProcessID] = item.szExeFile.lower()
                if not self.Process32NextW(snapshot, C.byref(item)):
                    if C.get_last_error() != 18:  # ERROR_NO_MORE_FILES
                        raise winerr('Process32NextW')
                    return found
        finally:
            self.CloseHandle(snapshot)

    def no_game(self):
        pids = [pid for pid, name in self.processes().items() if name == GAME_EXE.lower()]
        need(not pids, f'Existing DSPGAME PID(s) {pids}; refusing, without signalling them')

    def system_documents(self):
        b = C.create_unicode_buffer(260)
        # CSIDL_PERSONAL | CSIDL_FLAG_DONT_VERIFY: only resolves the known folder, creates nothing.
        need(self.SHGetFolderPathW(None, 0x4005, None, 0, b) == 0 and b.value, 'Cannot resolve Windows Documents')
        return disk_path(b.value)

    @contextmanager
    def token(self, sid, mode='original'):
        need(mode in ISOLATION_MODES, f'Unknown isolation mode: {mode}')
        primary, restricted, ptr, low = W.HANDLE(), W.HANDLE(), C.c_void_p(), C.c_void_p()
        try:
            callcheck(self.OpenProcessToken(self.GetCurrentProcess(), TOKEN_FOR_RESTRICT, C.byref(primary)), 'OpenProcessToken')
            if mode == 'original':
                callcheck(self.ConvertStringSidToSidW(sid, C.byref(ptr)), 'ConvertStringSidToSidW')
                entry = SID_AND_ATTRIBUTES(ptr, 0)
                # DISABLE_MAX_PRIVILEGE | WRITE_RESTRICTED. With a unique restricting
                # SID, a write must pass the normal DACL and the SID pass; reads
                # preserve desktop/Steam access. Never fall back to the normal token.
                callcheck(self.CreateRestrictedToken(primary, 0x1 | 0x8, 0, None, 0, None, 1,
                                                     C.byref(entry), C.byref(restricted)), 'CreateRestrictedToken')
            else:
                # Low-integrity fallback: the loader rejects WRITE_RESTRICTED on this
                # host. Writes stay denied by NTFS mandatory labels (NO_WRITE_UP) on
                # the protected trees, which is asserted in prove_denials.
                callcheck(self.CreateRestrictedToken(primary, 0x1, 0, None, 0, None, 0, None, C.byref(restricted)),
                          'CreateRestrictedToken(Low integrity)')
            callcheck(self.ConvertStringSidToSidW(LOW_IL, C.byref(low)), 'ConvertStringSidToSidW(Low IL)')
            label = SID_AND_ATTRIBUTES(low, 0x20)
            callcheck(self.SetTokenInformation(restricted, 25, C.byref(label), C.sizeof(label) + self.GetLengthSid(low)),
                      'SetTokenInformation(TokenIntegrityLevel)')
            self.verify_token(restricted, sid, mode)
            yield restricted
        finally:
            if ptr.value:
                self.LocalFree(ptr)
            if low.value:
                self.LocalFree(low)
            if restricted.value:
                self.CloseHandle(restricted)
            if primary.value:
                self.CloseHandle(primary)

    def token_info(self, token, info_class):
        size = W.DWORD()
        self.GetTokenInformation(token, info_class, None, 0, C.byref(size))
        need(size.value and size.value < 65536, f'Invalid token information size: {info_class}')
        data = C.create_string_buffer(size.value)
        callcheck(self.GetTokenInformation(token, info_class, data, size, C.byref(size)), 'GetTokenInformation')
        return data

    def sid_text(self, sid):
        value = C.c_void_p()
        callcheck(self.ConvertSidToStringSidW(sid, C.byref(value)), 'ConvertSidToStringSidW')
        try:
            return C.wstring_at(value)
        finally:
            self.LocalFree(value)

    def verify_token(self, token, sid, mode='original'):
        integrity = self.token_info(token, 25)  # TokenIntegrityLevel
        need(self.sid_text(SID_AND_ATTRIBUTES.from_buffer(integrity).Sid) == LOW_IL, 'Child is not Low integrity')
        policy = W.DWORD.from_buffer(self.token_info(token, 27)).value  # TokenMandatoryPolicy
        need(policy & 1, 'Child token lacks SYSTEM_MANDATORY_LABEL_NO_WRITE_UP')
        need(not W.DWORD.from_buffer(self.token_info(token, 20)).value, 'Child token is elevated')
        need(not W.DWORD.from_buffer(self.token_info(token, 26)).value, 'Child token has UIAccess')
        need(not W.DWORD.from_buffer(self.token_info(token, 24)).value, 'Child token virtualizes writes')
        privileged = self.token_info(token, 3)  # TokenPrivileges
        count = W.DWORD.from_buffer(privileged).value
        need(C.sizeof(privileged) >= 4 + 12 * count, 'Invalid token privilege table')
        for i in range(count):
            low, high, attributes = (W.DWORD.from_buffer(privileged, 4 + 12 * i + 4 * field).value for field in range(3))
            # SeChangeNotifyPrivilege traversal is never a write permission.
            need(attributes & 0x2 == 0 or (low, high) == (23, 0), 'Child token kept an enabled privilege')
        if mode == 'original':
            callcheck(self.IsTokenRestricted(token), 'IsTokenRestricted')
            sids = self.token_info(token, 11)  # TokenRestrictedSids (TOKEN_GROUPS)
            count = W.DWORD.from_buffer(sids).value
            offset = C.alignment(SID_AND_ATTRIBUTES)
            need(count == 1 and self.sid_text(SID_AND_ATTRIBUTES.from_buffer(sids, offset).Sid) == sid,
                 'The unique write-isolation SID is missing or unexpected')
        else:
            need(mode == 'low-mic', 'Unknown isolation mode')
            sids = self.token_info(token, 11)
            need(W.DWORD.from_buffer(sids).value == 0, 'Low-integrity mode must not add restricting SIDs')

    @contextmanager
    def impersonate(self, token):
        callcheck(self.ImpersonateLoggedOnUser(token), 'ImpersonateLoggedOnUser')
        try:
            yield
        finally:
            if not self.RevertToSelf():
                # Never continue filesystem operations with the wrong identity.
                sys.stderr.write('Fatal: could not revert token impersonation\n')
                os._exit(2)

    @contextmanager
    def read_shared(self, path):
        # Share DELETE as well as READ/WRITE: the self-test publishes its state
        # with File.Replace; reading must not itself make that transition fail.
        h = self.CreateFileW(str(path), 0x80000000, 7, None, 3, 0x00200000, None)
        if h == BAD_HANDLE:
            code = C.get_last_error()
            if code in (2, 3):
                raise FileNotFoundError(str(path))
            if code in (32, 33):
                raise BlockingIOError(str(path))
            raise winerr('CreateFileW(read-only evidence)')
        try:
            fd = msvcrt.open_osfhandle(h, os.O_RDONLY | os.O_BINARY)
        except OSError:
            self.CloseHandle(h)
            raise
        with os.fdopen(fd, 'rb') as f:
            st = os.fstat(f.fileno())
            need(stat.S_ISREG(st.st_mode) and st.st_nlink == 1 and not (getattr(st, 'st_file_attributes', 0) & 0x400),
                 f'Non-regular evidence handle: {path}')
            yield f

    def probe_denied(self, path, access):
        # OPEN_EXISTING: no content or metadata mutation. Probe a terminal
        # reparse point itself; protected_access_paths also lists the target.
        flags = 0x02000000 | 0x00200000  # BACKUP_SEMANTICS | OPEN_REPARSE_POINT
        h = self.CreateFileW(str(path), access, 7, None, 3, flags, None)
        if h != BAD_HANDLE:
            self.CloseHandle(h)
            return False
        code = C.get_last_error()
        need(code == 5, f'Permission test inconclusive at {path} (Win32 {code}, access 0x{access:x})')
        return True

    def grant(self, folder, sid):
        # Install the randomly generated restricting SID as raw SID bytes; it is
        # deliberately not a Windows account, so no username lookup is valid.
        regular(folder, directory=True)
        ptr, owner, old_dacl, new_dacl, descriptor, label, sacl = (C.c_void_p() for _ in range(7))
        try:
            callcheck(self.ConvertStringSidToSidW(sid, C.byref(ptr)), 'ConvertStringSidToSidW')
            code = self.GetNamedSecurityInfoW(str(folder), 1, 1 | 4, C.byref(owner), None, C.byref(old_dacl), None,
                                              C.byref(descriptor))
            need(code == 0 and owner.value and old_dacl.value, f'Could not read private directory DACL: Win32 {code}')
            # The owner can edit its DACL without elevation, but setting even a
            # lower mandatory label also requires explicit WRITE_OWNER access.
            # Grant the owner that right on *this new directory* only.
            entries = (EXPLICIT_ACCESS * 2)(EXPLICIT_ACCESS(0x1301BF, 1, 3, TRUSTEE(None, 0, 0, 0, ptr)),
                                            EXPLICIT_ACCESS(0x80000, 1, 0, TRUSTEE(None, 0, 0, 0, owner)))
            code = self.SetEntriesInAclW(2, entries, old_dacl, C.byref(new_dacl))
            need(code == 0, f'Could not construct private restricting-SID DACL: Win32 {code}')
            code = self.SetNamedSecurityInfoW(str(folder), 1, 4, None, None, new_dacl, None)
            need(code == 0, f'Could not write private directory DACL: Win32 {code}')
            callcheck(self.ConvertStringSecurityDescriptorToSecurityDescriptorW('S:(ML;OICI;NW;;;LW)', 1, C.byref(label), None),
                      'ConvertStringSecurityDescriptorToSecurityDescriptorW')
            present, defaulted = W.BOOL(), W.BOOL()
            callcheck(self.GetSecurityDescriptorSacl(label, C.byref(present), C.byref(sacl), C.byref(defaulted)),
                      'GetSecurityDescriptorSacl')
            need(present.value and sacl.value, 'Low-integrity label is missing')
            code = self.SetNamedSecurityInfoW(str(folder), 1, 0x10, None, None, None, sacl)
            need(code == 0, f'Could not set private Low integrity label: Win32 {code}')
        finally:
            for allocation in (ptr, new_dacl, descriptor, label):
                if allocation.value:
                    self.LocalFree(allocation)

    def image(self, handle):
        b = C.create_unicode_buffer(32768)
        size = W.DWORD(len(b))
        callcheck(self.QueryFullProcessImageNameW(handle, 0, b, C.byref(size)), 'QueryFullProcessImageNameW')
        return b.value

    def start_ticks(self, handle):
        created, exited, kernel, user = (W.FILETIME() for _ in range(4))
        callcheck(self.GetProcessTimes(handle, C.byref(created), C.byref(exited), C.byref(kernel), C.byref(user)), 'GetProcessTimes')
        return (created.dwHighDateTime << 32) | created.dwLowDateTime

    def steam(self):
        import winreg
        with winreg.OpenKey(winreg.HKEY_CURRENT_USER, r'Software\Valve\Steam\ActiveProcess') as key:
            pid = winreg.QueryValueEx(key, 'pid')[0]
        need(pid > 0 and self.processes().get(pid) == 'steam.exe', 'Start/verify Steam manually first; no Steam fallback')
        host, steam = W.DWORD(), W.DWORD()
        callcheck(self.ProcessIdToSessionId(os.getpid(), C.byref(host)), 'ProcessIdToSessionId(host)')
        callcheck(self.ProcessIdToSessionId(pid, C.byref(steam)), 'ProcessIdToSessionId(Steam)')
        need(steam.value != 0 and steam.value == host.value, 'Steam and harness must be in the same interactive session')
        handle = callcheck(self.OpenProcess(0x1000, False, pid), 'OpenProcess(Steam query only)')
        try:
            image = self.image(handle)
            need(Path(image).name.lower() == 'steam.exe', 'Steam PID image mismatch')
            return {'pid': pid, 'image': image, 'started_filetime': self.start_ticks(handle)}
        finally:
            self.CloseHandle(handle)

    def suspended_child(self, token, exe, cwd, argv, env):
        startup, child = STARTUPINFO(), PROCESS_INFORMATION()
        startup.cb = C.sizeof(startup)
        startup.lpDesktop = r'winsta0\default'
        command = C.create_unicode_buffer(subprocess.list2cmdline(argv))
        block = C.create_unicode_buffer('\0'.join(f'{k}={v}' for k, v in sorted(env.items(), key=lambda kv: kv[0].upper())) + '\0\0')
        flags = 0x4 | 0x200 | 0x400  # SUSPENDED | NEW_PROCESS_GROUP | UNICODE_ENVIRONMENT
        callcheck(self.CreateProcessAsUserW(token, str(exe), command, None, None, False, flags, block, str(cwd),
                                            C.byref(startup), C.byref(child)), 'CreateProcessAsUserW (no fallback)')
        return child

    def modules(self, handle):
        entries, size = (W.HMODULE * 2048)(), W.DWORD()
        callcheck(self.K32EnumProcessModulesEx(handle, entries, C.sizeof(entries), C.byref(size), 3), 'K32EnumProcessModulesEx')
        need(size.value <= C.sizeof(entries), 'Process module list truncated')
        names = []
        for entry in entries[:size.value // C.sizeof(W.HMODULE)]:
            buf = C.create_unicode_buffer(32768)
            n = self.K32GetModuleFileNameExW(handle, entry, buf, len(buf))
            if not n or n >= len(buf) - 1:
                raise winerr('K32GetModuleFileNameExW')
            names.append(buf.value)
        return sorted(names, key=str.lower)

    def close_unity_window(self, child):
        # Enumerate top-level windows, then address only the one verified Unity
        # window. Never send WM_CLOSE by title or kill a PID when no match exists.
        ui = C.WinDLL('user32', use_last_error=True)
        callback = C.WINFUNCTYPE(W.BOOL, W.HWND, W.LPARAM)
        for name, result, args in (
            ('EnumWindows', W.BOOL, [callback, W.LPARAM]),
            ('IsWindowVisible', W.BOOL, [W.HWND]),
            ('GetWindowThreadProcessId', W.DWORD, [W.HWND, C.POINTER(W.DWORD)]),
            ('GetClassNameW', C.c_int, [W.HWND, W.LPWSTR, C.c_int]),
            ('PostMessageW', W.BOOL, [W.HWND, W.UINT, W.WPARAM, W.LPARAM]),
        ):
            api = getattr(ui, name)
            api.restype, api.argtypes = result, args
        matches = []

        def matches_child(window):
            pid = W.DWORD()
            name = C.create_unicode_buffer(128)
            return (ui.GetWindowThreadProcessId(window, C.byref(pid)) and pid.value == child.dwProcessId and
                    ui.IsWindowVisible(window) and ui.GetClassNameW(window, name, len(name)) and name.value == 'UnityWndClass')

        @callback
        def visit(window, _):
            if matches_child(window):
                matches.append(window)
            return True

        callcheck(ui.EnumWindows(visit, 0), 'EnumWindows')
        need(len(matches) == 1 and self.child_exit(child.hProcess) is None and matches_child(matches[0]),
             'No single verified owned Unity window to close; no signal sent')
        callcheck(ui.PostMessageW(matches[0], 0x10, 0, 0), 'PostMessageW(WM_CLOSE to original child)')

    def child_exit(self, handle):
        wait = self.WaitForSingleObject(handle, 0)
        if wait == 0x102:
            return None
        need(wait == 0, f'WaitForSingleObject returned {wait}')
        code = W.DWORD()
        callcheck(self.GetExitCodeProcess(handle, C.byref(code)), 'GetExitCodeProcess')
        return code.value


def random_sid():
    domain = '-'.join(str(secrets.randbits(31) + 1000) for _ in range(3))
    return f'S-1-5-21-{domain}-4001'


def document_roots(win, game):
    config = game / 'Configs' / 'path.txt'
    no_reparse_ancestors(config)
    regular(config)
    raw = config.read_text(encoding='utf-8-sig').strip().replace('\\', '/')
    # Same trimming and slash normalization as installed GameConfig.InitOverrideDocumentFolder.
    raw = raw.replace('//', '/').replace('//', '/')
    win_docs = win.system_documents()
    if not raw:
        configured = win_docs
    else:
        p = Path(raw)
        need(not p.drive or p.is_absolute(), 'Unsupported drive-relative real path.txt; no game will start')
        configured = disk_path(p if p.is_absolute() else game / p)
    return win_docs, configured


def protection_paths(win, game, source_test):
    win_docs, configured = document_roots(win, game)
    config = game / 'Configs' / 'path.txt'
    directories = [win_docs, configured, game, game / 'Configs', source_test,
                   source_test / 'BepInEx', source_test / 'BepInEx' / 'plugins', source_test / 'BepInEx' / 'core']
    files = [config, game / GAME_EXE, *(game / file for file in PINNED if file != GAME_EXE)]
    for base in (win_docs, configured):
        document = base / GAME_NAME
        directories += [document, document / 'Save']
        # Resolve existing junctions to check the effective data location, too.
        save_path = (document / 'Save').resolve()
        if save_path.is_dir():
            for path, is_dir in tree_entries(save_path):
                (directories if is_dir else files).append(path)
        for opt in ('options.dso', 'options.xml'):
            if lexists(document / opt):
                files.append((document / opt).resolve())
    files.extend(source_test / 'BepInEx/core' / dll for dll in CORE_DLLS)
    return directories, files, win_docs, configured


def save_stamp(info):
    need(info.st_ino != 0, 'Cannot prove the identity of a protected save file')
    return {'size': info.st_size, 'mtime_ns': info.st_mtime_ns, 'device': info.st_dev, 'file_id': info.st_ino}


def save_inventory(win, game):
    # Independent evidence against writes by a process outside the restricted token.
    # All saves get path/size/mtime and file-identity checks; the root automatic
    # saves implicated in the earlier incident also receive content hashes. Do not copy or restore them.
    roots = sorted({(base / GAME_NAME / 'Save').resolve() for base in document_roots(win, game)}, key=lambda p: str(p).casefold())
    inventory = {'roots': {}, 'files': {}}
    for root in roots:
        present = lexists(root)
        inventory['roots'][str(root)] = present
        if not present:
            continue
        no_reparse_ancestors(root)
        regular(root, directory=True)
        for path in all_files(root):
            if path.suffix.casefold() not in ('.dsv', '.moddsv'):
                continue
            entry = save_stamp(regular(path))
            if path.parent == root and path.name.casefold().startswith(('_lastexit', '_autosave')):
                with win.read_shared(path) as file:
                    need(save_stamp(os.fstat(file.fileno())) == entry, f'Opened a different automatic save: {path}')
                    digest = hashlib.file_digest(file, 'sha256').hexdigest()
                    need(save_stamp(os.fstat(file.fileno())) == entry, f'An automatic save changed during hashing: {path}')
                need(save_stamp(regular(path)) == entry, f'An automatic save changed while reading it: {path}')
                entry['sha256'] = digest
            inventory['files'][str(path)] = entry
    return inventory


def compare_save_inventory(before, after):
    left, right = before['files'], after['files']
    changed = sorted(path for path in set(left) | set(right) if left.get(path) != right.get(path))
    before_hash = hashlib.sha256(json_bytes(before)).hexdigest()
    after_hash = hashlib.sha256(json_bytes(after)).hexdigest()
    return {'unchanged': before_hash == after_hash, 'before_sha256': before_hash, 'after_sha256': after_hash,
            'save_count_before': len(left), 'save_count_after': len(right), 'changed_files': changed,
            'roots_unchanged': before['roots'] == after['roots']}


def protected_access_paths(directories, files):
    paths = {}
    pending = list(directories)
    for path in files:
        regular(path)
        for current in (path, path.resolve()):
            paths[os.path.normcase(str(current))] = (current, PROBE_FILE)
            pending.append(current.parent)

    # Check both the directory entry and its effective target, including the
    # ancestors of both. The parent may grant DELETE_CHILD independently.
    while pending:
        path = pending.pop()
        while not lexists(path) and path != path.parent:
            path = path.parent
        key = os.path.normcase(str(path))
        if key in paths:
            need(paths[key][1] is PROBE_DIR, f'Protected directory conflicts with a file: {path}')
            continue
        need(path.is_dir(), f'Protected directory is not resolvable: {path}')
        paths[key] = (path, PROBE_DIR)
        pending.extend((path.parent, path.resolve()))
    return paths


def prove_denials(win, token, game, source_test):
    directories, files, windows_docs, configured = protection_paths(win, game, source_test)
    paths = protected_access_paths(directories, files)
    with win.impersonate(token):
        for path, rights in paths.values():
            for name, access in rights.items():
                need(win.probe_denied(path, access), f'Restricted token could {name}: {path}. No game will start.')
    return {'checked_directories': sum(rights is PROBE_DIR for _, rights in paths.values()),
            'checked_files': sum(rights is PROBE_FILE for _, rights in paths.values()),
            'windows_documents': str(windows_docs), 'configured_documents': str(configured),
            'paths_sha256': hashlib.sha256(json_bytes(sorted(paths))).hexdigest(),
            'result': 'direct writes denied (OPEN_EXISTING, no bytes changed)'}


def workspace_path(win, arg):
    root = disk_path(arg)
    need(root.name == 'SorterReverser-Isolated' and re.fullmatch(r'[A-Za-z]:\\[A-Za-z0-9_\\-]+', str(root)),
         'Use an ASCII physical test workspace named SorterReverser-Isolated')
    need(len(str(root)) <= 55, 'Use a short ASCII test workspace path')
    win.fixed_ntfs(root)
    no_reparse_ancestors(root)
    if lexists(root):
        regular(root, directory=True)
    return root


def decide_inputs(win, args):
    root = workspace_path(win, args.workspace)
    game = disk_path(args.game)
    appdata = os.environ.get('APPDATA')
    need(appdata, 'Windows APPDATA is not defined')
    source_test = disk_path(Path(appdata) / 'r2modmanPlus-local/DysonSphereProgram/profiles/TEST')
    for source in (game, source_test):
        no_reparse_ancestors(source)
        regular(source, directory=True)
    _, _, windows_docs, configured = protection_paths(win, game, source_test)
    for protected in (game, source_test, windows_docs, configured, PROJECT):
        need(disjoint(root.resolve(), protected.resolve()), f'Test workspace intersects a protected path: {protected}')
    return root, game, source_test


def local_prerequisites(win, game, test):
    evidence = {}
    for rel, expected in PINNED.items():
        p = game / rel
        no_reparse_ancestors(p)
        regular(p)
        actual = sha(p)
        need(actual == expected, f'Unreviewed installed game/loader hash at {p}: {actual}; no new build is implicit')
        evidence[rel] = actual
    need((game / 'steam_appid.txt').read_text(encoding='ascii').strip() == '1366540', 'Unexpected Steam app id')
    for path in [*(game / subdir for subdir in GAME_DIRS), test / 'BepInEx/core']:
        no_reparse_ancestors(path)
        regular(path, directory=True)
    for name in CORE_DLLS:
        regular(test / 'BepInEx/core' / name)
    return evidence


def preflight(win, game, test, sid, mode='original'):
    win.no_game()
    source_hashes = local_prerequisites(win, game, test)
    steam = win.steam()
    cloud = cloud_evidence(steam)
    with win.token(sid, mode) as token:
        protection = prove_denials(win, token, game, test)
        # Drill the *same* Win32 create/suspended/token path using only an inert
        # Microsoft cmd.exe (AutoRun disabled). Its sole command is `exit 0`.
        # This is not DSP, Steam, a build, or a test marker.
        cmd = win.system / 'cmd.exe'
        argv = [str(cmd), '/d', '/q', '/c', 'exit', '0']
        win.no_game()
        child = win.suspended_child(token, cmd, win.system, argv, dict(os.environ))
        try:
            verify_suspended(win, child, cmd, sid, mode)
            need(win.ResumeThread(child.hThread) == 1, 'Inert token test could not resume')
            need(win.WaitForSingleObject(child.hProcess, 5000) == 0 and win.child_exit(child.hProcess) == 0,
                 'Inert token test did not exit normally')
        finally:
            # Original, known inert child only. No game handle is opened here.
            if win.child_exit(child.hProcess) is None:
                win.TerminateProcess(child.hProcess, 2)
            win.CloseHandle(child.hThread)
            win.CloseHandle(child.hProcess)
    return {'sha256': source_hashes, 'steam': steam, 'steam_cloud_log': cloud, 'steam_network_not_a_gate': True,
            'isolation_mode': mode, 'protection': protection, 'inert_child': 'verified'}


def gui_preflight(win, token, sid, cwd, scratch, environment, mode='original'):
    """Test the exact launcher/desktop without starting the game or consuming a request."""
    win.no_game()
    exe = disk_path(sys.executable)
    need(exe.name.lower() == 'python.exe', 'The hidden-window probe requires the same explicit Python interpreter')
    no_reparse_ancestors(exe)
    regular(exe)
    for directory in (cwd, scratch):
        no_reparse_ancestors(directory)
        regular(directory, directory=True)
    nonce = uuid.uuid4().hex
    probe = scratch / f'gui-probe-{nonce}.txt'
    # Use a token-writable temp path, but no game or test plugin directory marker.
    argv = [str(exe), '-I', '-B', '-S', '-c', GUI_PROBE_SOURCE, str(probe), nonce]
    child = win.suspended_child(token, exe, cwd, argv, environment)
    code = None
    try:
        verify_suspended(win, child, exe, sid, mode)
        need(win.ResumeThread(child.hThread) == 1, 'The hidden-window probe could not resume')
        need(win.WaitForSingleObject(child.hProcess, 5000) == 0, 'The hidden-window probe timed out')
        code = win.child_exit(child.hProcess)
        observed = read_current(win, probe, 4096)
        expected = b'entry\n' + f'gui-ready:{nonce}\n'.encode('ascii')
        need(code == 0 and observed == expected,
             f'Restricted GUI probe did not create the hidden window (exit={code if code is None else hex(code)}, '
             f'entry_recorded={bool(observed)}). DSP was not started.')
    finally:
        # This handle belongs to our Python probe, never a game or Steam process.
        if win.child_exit(child.hProcess) is None:
            win.TerminateProcess(child.hProcess, 2)
            win.WaitForSingleObject(child.hProcess, 5000)
        win.CloseHandle(child.hThread)
        win.CloseHandle(child.hProcess)
    win.no_game()
    return dict(GUI_PREFLIGHT_PASS)


def probe_prepared_gui(win, run, receipt):
    win.no_game()
    sid = receipt['write_sid']
    need(re.fullmatch(r'S-1-5-21-\d+-\d+-\d+-4001', sid), 'Invalid private write SID')
    # Probe output stays outside the request inventory. A failure leaves even
    # an already-consumed request and all of its evidence untouched.
    scratch = run.root.parent / ('graphics-diagnostic-' + uuid.uuid4().hex)
    no_reparse_ancestors(scratch)
    scratch.mkdir()
    win.grant(scratch, sid)
    with win.token(sid, receipt.get('isolation_mode', 'original')) as token:
        return gui_preflight(win, token, sid, run.game, scratch, run.env(receipt, False),
                             receipt.get('isolation_mode', 'original'))


def verify_suspended(win, child, exe, sid, mode='original'):
    need(same(win.image(child.hProcess), exe), 'New child image path is not the exact requested copy')
    token = W.HANDLE()
    callcheck(win.OpenProcessToken(child.hProcess, 0x8, C.byref(token)), 'OpenProcessToken(child, query only)')
    try:
        win.verify_token(token, sid, mode)
    finally:
        win.CloseHandle(token)


class Run:
    def __init__(self, workspace, request):
        self.request = request
        self.root = workspace / request
        self.game = self.root / 'game'
        self.profile = self.root / 'TEST'
        self.docs = self.root / 'documents'
        self.temp = self.root / 'temp'
        self.evidence = self.root / 'evidence'
        self.bep = self.profile / 'BepInEx'
        self.main = self.root / MAIN_REL
        self.selftest = self.root / SELF_REL
        self.marker = self.selftest.parent / 'RUN_TESTS'
        self.plugin_state = self.selftest.parent / f'state-{request}.txt'
        self.report = self.selftest.parent / f'selftest-{request}.log'
        self.playerlog = self.evidence / 'Player.log'
        self.beplog = self.bep / 'LogOutput.log'
        self.preloader = self.bep / 'core' / 'BepInEx.Preloader.dll'
        self.exe = self.game / GAME_EXE
        self.prepared = self.root / 'prepared.json'
        self.claim = self.root / 'launch-once.json'
        self.receipt = self.root / 'status.json'
        self.writable_dirs = (self.game, self.profile, self.docs, self.temp, self.evidence)

    def env(self, receipt, fixture_save):
        private_app = self.temp / 'AppData'
        env = {k: v for k, v in os.environ.items()
               if not k.upper().startswith(('DOORSTOP', 'BEPINEX', 'SORTER_REVERSER_TEST_', 'STEAM'))}
        env.update(TEMP=str(self.temp), TMP=str(self.temp), APPDATA=str(private_app / 'Roaming'),
                   LOCALAPPDATA=str(private_app / 'Local'), SORTER_REVERSER_TEST_ROOT=str(self.docs),
                   SORTER_REVERSER_TEST_REQUEST=self.request, SORTER_REVERSER_TEST_GAME=str(self.game),
                   SORTER_REVERSER_TEST_PROFILE=str(self.profile), SORTER_REVERSER_TEST_PLAYER_LOG=str(self.playerlog),
                   SORTER_REVERSER_TEST_MAIN_SHA256=receipt['files'][MAIN_REL],
                   SORTER_REVERSER_TEST_SELF_SHA256=receipt['files'][SELF_REL])
        if fixture_save:
            env['SORTER_REVERSER_TEST_FIXTURE_SAVE'] = '1'
        return env

    def path_config(self):
        # Stock SlashDirectory normalizes separators and adds '/'; supply the
        # absolute ASCII root with '/' already present. Never copy fallback config.
        return (self.docs.as_posix() + '/').encode('ascii')

    def doorstop_config(self):
        # Both the pinned winhttp INI and the CLI point at the very same loader.
        return INI.replace(b'BepInEx\\core\\BepInEx.Preloader.dll', str(self.preloader).encode('ascii'))


def artifacts(args):
    outputs = (disk_path(args.main_dll), disk_path(args.selftest_dll))
    for path, name in zip(outputs, (MAIN_DLL, SELF_DLL)):
        need(path.name == name and below(path, PROJECT), f'Use workspace build output named {name}')
        no_reparse_ancestors(path)
        regular(path)
    # No legacy TEST-only self-test or arbitrary DLL can accidentally count as
    # this protocol. This is a stale-build check, not a substitute for review.
    plugin = outputs[1].read_bytes()
    # Compilers may fold `Prefix + "REQUEST"` at some call sites but retain a
    # prefix and per-field strings at others. `isolation=PASS` is unique to the
    # bound contract; require that release marker, not legacy TEST-only DLLs.
    for literal in ('SORTER_REVERSER_TEST_REQUEST', 'isolation=PASS'):
        need(literal.encode('utf-16le') in plugin, f'Self-test binary lacks {literal}; rebuild the isolated test first')
    return outputs


def copy_plan(game, test, outputs):
    mapping = {f'game/{n}': game / n for n in GAME_FILES}
    for name in ('changelog.txt', 'DSP_DigitalArtBook_English.pdf', 'DSP_DigitalArtBook_Simplified Chinese.pdf'):
        item = game / name
        if lexists(item):
            mapping[f'game/{name}'] = item
    for tree in (*GAME_DIRS, 'Configs'):
        for item in all_files(game / tree):
            rel = item.relative_to(game).as_posix()
            if rel.lower() != 'configs/path.txt':
                mapping['game/' + rel] = item
    core = test / 'BepInEx/core'
    for item in all_files(core):
        need(item.parent == core and (item.name in CORE_DLLS or item.suffix.lower() == '.xml'),
             f'Unexpected TEST core payload (requires review): {item}')
        mapping['TEST/BepInEx/core/' + item.name] = item
    mapping[MAIN_REL], mapping[SELF_REL] = outputs
    return mapping


def copy_bytes(source, target):
    before = regular(source)
    no_reparse_ancestors(target)
    with source.open('rb') as src, target.open('xb') as dst:
        shutil.copyfileobj(src, dst, 4 * 1024**2)
    after = regular(source)
    need((before.st_ino, before.st_size, before.st_mtime_ns) == (after.st_ino, after.st_size, after.st_mtime_ns),
         f'Source changed during private copy: {source}')
    installed = regular(target, single_link=True)
    need(installed.st_size == before.st_size and (installed.st_dev, installed.st_ino) != (before.st_dev, before.st_ino),
         f'Private copy is incomplete or aliases the source: {target}')
    expected = sha(source)
    need(sha(target) == expected, f'Byte-for-byte verification failed: {target}')
    return expected


def prove_private_writes(win, token, run):
    # Exercise new-file creation and a disposable byte roundtrip in *private*
    # locations. Never create a probe file under a protected path.
    for path in (run.game / 'Configs', run.profile, run.selftest.parent, run.docs, run.temp, run.evidence):
        under_root(path, run.root)
        regular(path, directory=True)
        probe = path / ('.probe-' + uuid.uuid4().hex)
        with win.impersonate(token):
            exclusive_bytes(probe, b'isolated-write-probe\n')
            regular(probe, single_link=True)
            need(probe.read_bytes() == b'isolated-write-probe\n', f'Private token readback failed: {probe}')
            probe.unlink()
    with win.impersonate(token):
        need(win.probe_denied(run.root, 0x2), 'Child can create files beside the owner/claim receipts')


def prepare(win, root, game, test, args):
    outputs = artifacts(args)
    sid = random_sid()
    mode = args.isolation
    proof = preflight(win, game, test, sid, mode)
    plan = copy_plan(game, test, outputs)
    bytes_needed = sum(regular(path).st_size for path in plan.values())
    need(shutil.disk_usage(root.anchor).free > bytes_needed + 1024**3, 'Need sufficient space for full copy plus 1 GiB')
    root.mkdir(exist_ok=True)
    run = Run(root, uuid.uuid4().hex)
    run.root.mkdir()  # cannot reuse even an empty run directory
    print(json.dumps({'state': 'PREPARING', 'request': run.request, 'evidence': str(run.root), 'bytes_to_copy': bytes_needed}), flush=True)
    for path in run.writable_dirs:
        path.mkdir()
        win.grant(path, sid)
    for tree in (*GAME_DIRS, 'Configs'):
        (run.game / tree).mkdir()
    for path in (run.bep / 'patchers', run.temp / 'AppData/Roaming', run.temp / 'AppData/Local'):
        path.mkdir(parents=True)
    hashes = {}
    scratch = run.root / 'owner.json'
    new_json(scratch, {'project': str(PROJECT), 'request': run.request, 'root': str(run.root), 'owner': 'SorterReverser'})
    for rel, source in plan.items():
        dest = run.root / rel
        need(below(dest, run.root), f'Copy path escaped the private run: {rel}')
        dest.parent.mkdir(parents=True, exist_ok=True)
        hashes[rel] = copy_bytes(source, dest)
    for rel, data in (('game/Configs/path.txt', run.path_config()), ('game/doorstop_config.ini', run.doorstop_config())):
        exclusive_bytes(run.root / rel, data)
        hashes[rel] = sha(run.root / rel)
    for rel, expected in PINNED.items():
        need(hashes[f'game/{rel}'] == expected, f'Pinned input changed during copy: {rel}')
    with win.token(sid, mode) as token:
        prove_private_writes(win, token, run)
    win.no_game()
    new_json(run.prepared, {'schema': 1, 'request': run.request, 'root': str(run.root), 'game_source': str(game),
                            'test_source': str(test), 'isolation_mode': mode, 'write_sid': sid,
                            'inputs': [str(p) for p in outputs], 'files': hashes,
                            'preflight': proof, 'created_utc': utc()})
    new_json(run.receipt, {'state': 'PREPARED', 'request': run.request, 'isolation_mode': mode, 'utc': utc(), 'spawned': False})
    return {'state': 'PREPARED', 'request': run.request, 'run_root': str(run.root), 'source_hashes': proof['sha256'],
            'isolation_mode': mode, 'main_sha256': hashes[MAIN_REL], 'self_sha256': hashes[SELF_REL],
            'protection': proof['protection'], 'spawned': False}


def owner(run):
    no_reparse_ancestors(run.root)
    regular(run.root, directory=True)
    identity = load_json(run.root / 'owner.json')
    need(identity == {'project': str(PROJECT), 'request': run.request, 'root': str(run.root), 'owner': 'SorterReverser'},
         'No matching ownership receipt; refusing')
    receipt = load_json(run.prepared)
    need(receipt['schema'] == 1 and receipt['request'] == run.request and receipt['root'] == str(run.root),
         'Preparation receipt is not for this exact run')
    return receipt


def check_ready(win, run, receipt, game, test, outputs, mode):
    need(not lexists(run.claim), 'One-shot claim already exists; inspect evidence, no retry')
    need(receipt.get('isolation_mode') == mode, f'Isolation mode changed: {receipt.get("isolation_mode")} != {mode}')
    need(same(game, receipt['game_source']) and same(test, receipt['test_source']) and
         list(map(str, outputs)) == receipt['inputs'], 'Inputs differ from this run preparation')
    inventory = {}
    for path in run.writable_dirs:
        for file in all_files(path, single_links=True):
            inventory[file.relative_to(run.root).as_posix()] = file
    need(set(inventory) == set(receipt['files']), 'Private tree has missing or unexpected files (logs/markers/assets included)')
    need(not any(run.docs.iterdir()) and not any(run.evidence.iterdir()), 'Private documents and evidence must begin empty')
    need(set(p.relative_to(run.bep).as_posix() for p in (run.bep / 'plugins').rglob('*') if p.is_file()) ==
         {run.main.relative_to(run.bep).as_posix(), run.selftest.relative_to(run.bep).as_posix()}, 'Unexpected private plug-ins')
    need(not any((run.bep / 'patchers').iterdir()) and set(p.name for p in run.bep.iterdir()) == {'core', 'plugins', 'patchers'},
         'Unexpected BepInEx preloader configuration/patchers')
    need((run.game / 'Configs/path.txt').read_bytes() == run.path_config() and
         (run.game / 'doorstop_config.ini').read_bytes() == run.doorstop_config(), 'Private config/loader path mismatch')
    for name, expected in PINNED.items():
        need(receipt['files'][f'game/{name}'] == expected, f'Unreviewed hash in receipt: {name}')
    for src, key in zip(outputs, (MAIN_REL, SELF_REL)):
        need(sha(src) == receipt['files'][key], f'Build changed since private copy: {src}')
    for rel, file in inventory.items():
        need(sha(file) == receipt['files'][rel], f'Private file changed since preparation: {rel}')
    win.no_game()


def read_current(win, path, maximum=4 * 1024 * 1024):
    no_reparse_ancestors(path)
    try:
        with win.read_shared(path) as stream:
            result = stream.read(maximum + 1)
    except (FileNotFoundError, BlockingIOError):
        return None  # wait for the existing writer to publish/close this file
    need(len(result) <= maximum, f'Unexpected evidence size: {path}')
    return result


def fields(data, keys):
    found = {}
    for line in data.decode('utf-8-sig').splitlines():
        key, sep, value = line.partition('=')
        if sep and key in keys:
            need(key not in found, f'Duplicate field in self-test output: {key}')
            found[key] = value
    return found


def read_fixture_state(win, run):
    data = read_current(win, run.plugin_state)
    if data is None:
        return None
    state = fields(data, {'request', 'state'})
    need(state.get('request') == run.request and state.get('state') in {'RUNNING', 'PASS', 'FAIL', 'BLOCKED'},
         'Malformed/foreign structured self-test state')
    return state['state']


def bind_report(win, run, receipt, identity, outcome):
    data = read_current(win, run.report)
    if data is None:
        return None
    expected = {'request': run.request, 'build': GAME_BUILD, 'pid': str(identity['pid']),
                'Assembly-CSharp SHA256': PINNED[MANAGED], 'outcome': outcome, 'isolation': 'PASS',
                'main_sha256': receipt['files'][MAIN_REL], 'self_sha256': receipt['files'][SELF_REL]}
    decoded = fields(data, set(expected) | {'data_path', 'save_folder', 'live_pass'})
    for key, value in expected.items():
        need(decoded.get(key) == value, f'Bound self-test report differs at {key}')
    for key, value in (('data_path', run.game / 'DSPGAME_Data'), ('save_folder', run.docs / GAME_NAME / 'Save')):
        need(key in decoded and same(disk_path(decoded[key]), value), f'Self-test did not prove private {key}')
    return data, decoded


def parse_result(win, run, receipt, identity, expected_cases):
    state = read_fixture_state(win, run)
    need(state not in ('BLOCKED', 'FAIL'), f'Self-test returned {state}')
    if state != 'PASS':
        return None
    bound = bind_report(win, run, receipt, identity, 'PASS')
    if bound is None:
        return None
    data, decoded = bound
    summaries = re.findall(r'^SUMMARY PASS=(\d{1,3}) FAIL=(\d{1,3})\r?$', data.decode('utf-8-sig'), re.MULTILINE)
    live = decoded.get('live_pass', '')
    need(re.fullmatch(r'[0-9]{1,3}', live) and int(live) >= 8, 'Detached-only/insufficient live assertions cannot pass')
    need(len(summaries) == 1 and int(summaries[0][0]) >= expected_cases and summaries[0][1] == '0' and
         int(live) <= int(summaries[0][0]), 'No complete passing SUMMARY for this case count')
    return {'sha256': hashlib.sha256(data).hexdigest(), 'cases': int(summaries[0][0]), **decoded}


def managed_failure_report(win, run, receipt, identity):
    # BLOCKED covers isolation/provenance failures. Neither it nor an unreported
    # timeout authorizes sending a normal quit to an unproven game world.
    if read_fixture_state(win, run) != 'FAIL':
        return None
    bound = bind_report(win, run, receipt, identity, 'FAIL')
    if bound is None:
        return None
    data, _ = bound
    summaries = re.findall(r'^SUMMARY PASS=(\d{1,3}) FAIL=(\d{1,3})\r?$', data.decode('utf-8-sig'), re.MULTILINE)
    need(len(summaries) == 1 and int(summaries[0][1]) > 0, 'Malformed managed failure summary')
    return {'path': str(run.report), 'sha256': hashlib.sha256(data).hexdigest(), 'passed': int(summaries[0][0]),
            'failed': int(summaries[0][1])}


# The player TEST profile is a second stage, not part of the isolated run. Require the
# complete current production suite and a native save/reload before touching that profile.
PLAYER_TEST_ASSERTIONS = {
    'NATIVE_BUILD', 'NATIVE_FORWARD_FLOW', 'UI_CANCEL_UNCHANGED', 'UI_REVERSED',
    'REVERSE_BATCH_1', 'REVERSE_BATCH_2_FILTER', 'UI_TWO_REVERSALS_RESTORE', 'RESTORED_FORWARD_FLOW',
    'DEFAULT_WAIT_CANCEL', 'LIVE_ROLLBACK_AFTER_DISCARD', 'LIVE_DISCARD_COMMIT', 'LIVE_DISCARD_REVERSED_FLOW',
    'BELT_NATIVE_FIXTURE', 'BELT_BOX_TO_BELT_1', 'BELT_BOX_TO_BELT_2', 'BELT_BELT_TO_BOX_1',
    'BELT_BELT_TO_BOX_2', 'BELT_TWO_REVERSALS', 'PRIVATE_SAVE_RELOAD_FLOW',
}


def verify_private_save(win, run):
    path = run.docs / GAME_NAME / 'Save' / f'sorter-reverser-{run.request}.dsv'
    no_reparse_ancestors(path)
    need(regular(path, single_link=True).st_size > 32, 'Private fixture save is missing or empty')
    with win.read_shared(path) as f:
        need(f.read(6) == b'VFSAVE', 'Private fixture save is not in native DSP format')
        f.seek(0)
        digest = hashlib.file_digest(f, 'sha256').hexdigest()
    return {'path': str(path), 'sha256': digest}


def verify_player_build(win, run, game, test, outputs):
    win.no_game()
    prepared = owner(run)
    state = load_json(run.receipt)
    need(state.get('request') == run.request and state.get('state') == 'PASS' and
         state.get('spawned') is True and state.get('exit_code') == 0 and state.get('close_requested') is True and
         state.get('fixture_save') is True,
         'Player TEST requires a closed, passing isolated run with explicit private save/reload enabled')
    need(isinstance(state.get('pid'), int) and state['pid'] > 0 and isinstance(state.get('started_filetime'), int) and
         state['started_filetime'] > 0 and same(state.get('image', ''), run.exe), 'Missing/external isolated process identity')
    need(state.get('graphics_preflight') == GUI_PREFLIGHT_PASS,
         'The finished receipt lacks a passing restricted GUI preflight')
    cloud = state.get('steam_cloud_log_before_spawn')
    need(isinstance(cloud, str) and '[AppID 1366540] Starting sync' in cloud and 'Sync Disabled' in cloud,
         'The finished receipt lacks the app-specific disabled Cloud check from immediately before launch')
    claim = load_json(run.claim)
    need(claim.get('state') == 'STARTING' and claim.get('request') == run.request and
         claim.get('isolation_mode') == prepared.get('isolation_mode') and
         state.get('isolation_mode') == prepared.get('isolation_mode') and
         all(claim.get(key) == state.get(key) for key in ('attempt_utc', 'main_sha256', 'self_sha256', 'game', 'profile',
                                                          'documents', 'fixture_save', 'steam', 'steam_cloud_log',
                                                          'graphics_preflight', 'isolation_mode')),
         'The isolated one-shot claim does not match its finished receipt')
    need(same(game, prepared['game_source']) and same(test, prepared['test_source']) and
         same(state['game'], run.game) and same(state['profile'], run.profile) and same(state['documents'], run.docs) and
         list(map(str, outputs)) == prepared['inputs'], 'RUN/build/profile binding changed; verify the exact current release candidate')
    for source, private, rel, key in zip(outputs, (run.main, run.selftest), (MAIN_REL, SELF_REL), ('main_sha256', 'self_sha256')):
        no_reparse_ancestors(private)
        regular(private, single_link=True)
        need(sha(source) == sha(private) == prepared['files'][rel] == state.get(key), f'Unverified deployment binary: {source}')
    need(sha(game / MANAGED) == PINNED[MANAGED] and sha(run.game / MANAGED) == PINNED[MANAGED],
         'Installed/isolated Assembly-CSharp no longer matches the tested build')
    original_save_check = compare_save_inventory(load_json(run.evidence / 'protected-saves-before.json'),
                                                 load_json(run.evidence / 'protected-saves-after.json'))
    need(original_save_check == state.get('protected_saves') and original_save_check['unchanged'],
         'The isolated run has no unchanged protected-save evidence')
    result = parse_result(win, run, prepared, state, len(PLAYER_TEST_ASSERTIONS) + 18)
    need(result is not None and result == state.get('report'), 'Passing report is missing, stale or changed after exit')
    report = read_current(win, run.report)
    need(report is not None and hashlib.sha256(report).hexdigest() == result['sha256'], 'Regression report changed during verification')
    text = report.decode('utf-8-sig')
    labels = re.findall(r'^PASS ([A-Z][A-Z0-9_]+) :: ', text, re.MULTILINE)
    need(len(labels) == len(set(labels)) and int(result['live_pass']) == len(labels) and PLAYER_TEST_ASSERTIONS.issubset(labels),
         'Missing current live assertions (including private save/reload): ' + ', '.join(sorted(PLAYER_TEST_ASSERTIONS.difference(labels))))
    detached = re.findall(r'^DETACHED SUMMARY PASS=(\d{1,3}) FAIL=0\r?$', text, re.MULTILINE)
    need(len(detached) == 1 and int(detached[0]) >= 18 and int(detached[0]) + len(labels) == result['cases'],
         'The detached and live case counts did not reconcile')
    fixture_save = verify_private_save(win, run)
    need(fixture_save == state.get('private_save'), 'Private fixture save changed after the verified exit')
    win.no_game()
    return {'state': 'VERIFIED_FOR_PLAYER_TEST', 'request': run.request, 'isolation_mode': prepared.get('isolation_mode'),
            'main_sha256': state['main_sha256'],
            'self_sha256': state['self_sha256'], 'report_sha256': result['sha256'], 'live_pass': len(labels),
            'private_save': fixture_save}


def inspect_player_log(win, run):
    no_reparse_ancestors(run.playerlog)
    try:
        with win.read_shared(run.playerlog) as f:
            prefix = f.read(8192)
            f.seek(max(0, f.seek(0, os.SEEK_END) - 4 * 1024 * 1024))
            recent = f.read(4 * 1024 * 1024)
    except (FileNotFoundError, BlockingIOError):
        return None
    for indicator in (b'Crash!!!', b'SteamAPI_Init() failed', b'Could not load [lib]steam_api'):
        need(indicator not in recent, f'Unity/Steam failure marker: {indicator.decode()}')
    return prefix


def owned_identity(win, run, child, identity):
    need(child.dwProcessId == identity.get('pid') and win.child_exit(child.hProcess) is None and
         win.start_ticks(child.hProcess) == identity['started_filetime'] and same(win.image(child.hProcess), run.exe),
         'Original process no longer matches PID/start/image; no signal sent')


def no_reroute(win, child):
    other = [pid for pid, name in win.processes().items() if name == GAME_EXE.lower() and pid != child.dwProcessId]
    need(not other, f'Foreign DSPGAME PID(s) {other}; possible Steam reroute; no signal or relaunch')


def match_modules(win, run, child, state):
    try:
        modules = win.modules(child.hProcess)
    except OSError as exc:
        state['last_module_query_error'] = str(exc)
        return False
    state['modules'] = modules
    needed = {Path(name).name.lower(): run.game / name for name in (GAME_EXE, 'winhttp.dll', 'UnityPlayer.dll', MONO_MODULE, STEAM_MODULE)}
    for name in needed:
        matches = [path for path in modules if Path(path).name.lower() == name]
        # System winhttp can legitimately coexist with the local proxy.
        if name != 'winhttp.dll':
            need(all(same(path, needed[name]) for path in matches), f'Non-isolated loaded module: {name} {matches}')
        if not any(same(path, needed[name]) for path in matches):
            return False
    return True


def has_private_mono_path(run, prefix):
    if prefix is None:
        return False
    expected = (run.game / 'DSPGAME_Data/Managed').as_posix().encode('utf-8').lower()
    paths = re.findall(rb"^Mono path\[0\]\s*=\s*'([^'\r\n]+)'[ \t]*\r?$", prefix, re.MULTILINE)
    return len(paths) == 1 and paths[0].replace(b'\\', b'/').rstrip(b'/').lower() == expected


def wait_pass(win, run, receipt, child, state, args):
    deadline = time.monotonic() + args.timeout
    have_modules = False
    while time.monotonic() < deadline:
        no_reroute(win, child)
        prefix = inspect_player_log(win, run)
        exit_code = win.child_exit(child.hProcess)
        need(exit_code is None, f'Original DSP process exited {exit_code} before validation; Steam reroute/startup/crash not a pass')
        owned_identity(win, run, child, state)
        have_modules = match_modules(win, run, child, state)
        result = parse_result(win, run, receipt, state, args.minimum_cases)
        log = read_current(win, run.beplog) if result and have_modules and prefix else None
        if log:
            need(has_private_mono_path(run, prefix), 'Unity Mono path does not point into the private Data directory')
            for marker in (b'Loading [SorterReverser ', b'Loading [SorterReverser.SelfTest '):
                need(marker in log, f'The private BepInEx log lacks {marker.decode()}')
            for rel in (GAME_EXE, 'winhttp.dll', 'UnityPlayer.dll', MONO_MODULE, STEAM_MODULE, MANAGED):
                need(sha(run.game / rel) == receipt['files']['game/' + rel], f'Runtime image changed: {rel}')
            state['report'] = result
            return
        time.sleep(0.40)
    raise Blocked(f'Timed out waiting for this request/owned process/module evidence (modules_matched={have_modules}); no retry')


def close_owned_run(win, run, child, state):
    need(not state.get('close_attempted'), 'A close was already attempted for this request')
    no_reroute(win, child)
    owned_identity(win, run, child, state)
    state['close_attempted'] = True
    win.close_unity_window(child)
    state['close_requested'] = True
    close_deadline = time.monotonic() + 25
    while time.monotonic() < close_deadline:
        no_reroute(win, child)
        inspect_player_log(win, run)
        exit_code = win.child_exit(child.hProcess)
        if exit_code is not None:
            state['exit_code'] = exit_code
            break
        time.sleep(0.3)
    need(state.get('exit_code') == 0, 'Owned game did not exit cleanly after its single WM_CLOSE; no force kill')
    need(inspect_player_log(win, run), 'Private Player.log no longer readable after exit')
    no_reroute(win, child)


def close_after_managed_failure(win, run, receipt, child, state):
    # This is cleanup of a proven private test that has already returned a normal
    # managed failure, not a retry, a crash-dialog handler, or an acceptance path.
    if state.get('exit_code') is not None or state.get('close_attempted'):
        return
    failure = managed_failure_report(win, run, receipt, state)
    if failure is None:
        return
    no_reroute(win, child)
    owned_identity(win, run, child, state)
    prefix = inspect_player_log(win, run)  # Raises for native/startup failure evidence.
    need(has_private_mono_path(run, prefix), 'Failed run did not prove private Unity paths')
    need(match_modules(win, run, child, state), 'Failed run did not prove private runtime modules')
    state['managed_failure'] = failure
    close_owned_run(win, run, child, state)


def cloud_evidence(steam):
    # Corroborate app-specific disabled Cloud from the most recent DSP log entry.
    # This is not an assertion about Steam's network state; online Steam is fine.
    log = Path(steam['image']).parent / 'logs/cloud_log.txt'
    no_reparse_ancestors(log)
    regular(log)
    with log.open('rb') as f:
        f.seek(max(0, f.seek(0, os.SEEK_END) - 8 * 1024**2))
        raw = f.read()
    lines = [line for line in raw.decode('utf-8', 'replace').splitlines()
             if '[AppID 1366540] Starting sync' in line]
    need(lines and 'Sync Disabled' in lines[-1], 'Recent Steam cloud log has no disabled-sync corroboration for DSP; no launch')
    return lines[-1]


def archive_events(win, run, state):
    # Only on failure; read narrowly from this launch start and the DSP name.
    # PowerShell is never sent a start/stop/control command.
    iso = datetime.fromisoformat(state['attempt_utc']).isoformat()
    ps = f"""$start = [DateTimeOffset]::Parse('{iso}').LocalDateTime
$event = @(
 Get-WinEvent -FilterHashtable @{{LogName='System'; ProviderName='Application Popup'; StartTime=$start}} -ErrorAction SilentlyContinue
 Get-WinEvent -FilterHashtable @{{LogName='Application'; Id=1000,1001; StartTime=$start}} -ErrorAction SilentlyContinue
 ) | Where-Object {{ $_.Message -match 'DSPGAME|Dyson Sphere Program' }} |
 Select-Object -First 50 Id,RecordId,TimeCreated,ProviderName,Message
@($event) | ConvertTo-Json -Depth 4
"""
    code = base64.b64encode(ps.encode('utf-16le')).decode('ascii')
    shell = win.system / 'WindowsPowerShell/v1.0/powershell.exe'
    result = subprocess.run([str(shell), '-NoProfile', '-NonInteractive', '-EncodedCommand', code],
                            capture_output=True, timeout=15, check=False)
    # Keep framed output/diagnostics, not locale-dependent JSON decoding here.
    exclusive_bytes(run.evidence / 'windows-events.txt', result.stdout + b'\n' + result.stderr)
    state['event_query_exit'] = result.returncode


def launch(win, run, game, test, args):
    need(args.confirm_single_launch, 'Launch requires an explicitly approved single launch')
    win.no_game()
    steam = win.steam()
    cloud = cloud_evidence(steam)
    receipt = owner(run)
    check_ready(win, run, receipt, game, test, artifacts(args), args.isolation)
    graphics = probe_prepared_gui(win, run, receipt)
    report_state = {'state': 'STARTING', 'request': run.request, 'spawned': False, 'attempt_utc': utc(),
                    'game': str(run.game), 'profile': str(run.profile), 'documents': str(run.docs),
                    'isolation_mode': args.isolation,
                    'steam': steam, 'steam_cloud_log': cloud, 'fixture_save': args.fixture_save, 'graphics_preflight': graphics,
                    'main_sha256': receipt['files'][MAIN_REL], 'self_sha256': receipt['files'][SELF_REL]}
    new_json(run.claim, report_state)  # durable exclusive consumption; no restore/reset
    argv = [str(run.exe), '--doorstop-enable', 'true', '--doorstop-target', str(run.preloader),
            '-screen-fullscreen', '0', '-logFile', str(run.playerlog)]
    report_state['argv'] = argv
    child = None
    resume_attempted = False
    save_baseline = None
    try:
        sid = receipt['write_sid']
        need(re.fullmatch(r'S-1-5-21-\d+-\d+-\d+-4001', sid), 'Invalid private write SID')
        with win.token(sid, args.isolation) as token:
            report_state['protection'] = prove_denials(win, token, game, test)
            prove_private_writes(win, token, run)
            win.no_game()
            save_baseline = save_inventory(win, game)
            new_json(run.evidence / 'protected-saves-before.json', save_baseline)
            need(win.steam() == steam, 'Steam restarted or changed since preflight; no launch')
            report_state['steam_cloud_log_before_spawn'] = cloud_evidence(steam)
            win.no_game()
            exclusive_bytes(run.marker, run.request.encode('ascii'))
            win.no_game()
            child = win.suspended_child(token, run.exe, run.game, argv, run.env(receipt, args.fixture_save))
            ticks = win.start_ticks(child.hProcess)
            report_state.update(spawned=True, pid=child.dwProcessId, image=win.image(child.hProcess),
                                started_filetime=ticks, started_utc=filetime_utc(ticks))
            verify_suspended(win, child, run.exe, sid, args.isolation)
            no_reroute(win, child)
            report_state['state'] = 'RUNNING'
            set_json(run.receipt, report_state)
            # Past this edge the child may be running even if the host gets
            # interrupted mid-call. Never use forced suspended disposal then.
            resume_attempted = True
            need(win.ResumeThread(child.hThread) == 1, 'Private suspended DSP process did not resume as expected')
        print(json.dumps({'state': 'RUNNING', 'request': run.request, 'pid': child.dwProcessId,
                          'evidence': str(run.root)}, ensure_ascii=True), flush=True)
        wait_pass(win, run, receipt, child, report_state, args)
        close_owned_run(win, run, child, report_state)
        need(parse_result(win, run, receipt, report_state, args.minimum_cases) == report_state['report'],
             'Report changed after acceptance; no pass')
        if args.fixture_save:
            report_state['private_save'] = verify_private_save(win, run)
        report_state['state'] = 'PASS'
    except (Blocked, OSError, ValueError, KeyError, KeyboardInterrupt, subprocess.SubprocessError) as error:
        report_state.update(state='BLOCKED', error=str(error) or type(error).__name__)
        if child is not None and resume_attempted:
            try:
                report_state['exit_code'] = win.child_exit(child.hProcess)
            except OSError as exc:
                report_state['exit_query_error'] = str(exc)
            try:
                archive_events(win, run, report_state)
            except (Blocked, OSError, subprocess.SubprocessError) as exc:
                report_state['event_query_error'] = str(exc)
            # A regular FAIL from the bound private fixture is safe to close. No
            # control signal for crashes, unproven isolation or missing reports.
            if isinstance(error, Blocked) and str(error) == 'Self-test returned FAIL' and 'exit_query_error' not in report_state:
                try:
                    close_after_managed_failure(win, run, receipt, child, report_state)
                except (Blocked, OSError, ValueError) as exc:
                    report_state['cleanup_error'] = str(exc)
    finally:
        if save_baseline is not None:
            try:
                after = save_inventory(win, game)
                new_json(run.evidence / 'protected-saves-after.json', after)
                report_state['protected_saves'] = compare_save_inventory(save_baseline, after)
                if not report_state['protected_saves']['unchanged']:
                    report_state.update(state='BLOCKED', save_error='A protected save changed; no rollback or retry is automatic')
            except (Blocked, OSError, ValueError) as exc:
                report_state.update(state='BLOCKED', save_error=str(exc))
        if child is not None:
            if not resume_attempted and win.child_exit(child.hProcess) is None:
                # This exact owned CREATE_SUSPENDED child has never run a
                # game instruction. Dispose it; do not leak a suspended child.
                if win.TerminateProcess(child.hProcess, 2):
                    win.WaitForSingleObject(child.hProcess, 5000)
                else:
                    report_state['suspended_disposal_error'] = str(winerr('TerminateProcess(suspended own child)'))
            win.CloseHandle(child.hThread)
            win.CloseHandle(child.hProcess)
        report_state['finished_utc'] = utc()
        set_json(run.receipt, report_state)
    return report_state


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('action', choices=('preflight', 'prepare', 'status', 'launch', 'verify-player-build',
                                           'snapshot-protected-saves', 'diagnose-gui'))
    parser.add_argument('--workspace', default=r'X:\SorterReverser-Isolated', help='private physical ASCII test workspace')
    parser.add_argument('--game', default=DEFAULT_GAME, help='read-only installed game source (pinned build)')
    parser.add_argument('--main-dll', default=PROJECT / 'bin/Release/netstandard2.1' / MAIN_DLL)
    parser.add_argument('--selftest-dll', default=PROJECT / 'tests/SelfTest/bin/Release/netstandard2.1' / SELF_DLL)
    parser.add_argument('--request', type=request_id, help='request printed by prepare; required for run-specific actions')
    parser.add_argument('--confirm-single-launch', action='store_true')
    parser.add_argument('--timeout', type=int, default=300, help='launch observation timeout (seconds)')
    parser.add_argument('--minimum-cases', type=int, default=23, help='minimum combined detached and live successes (always require 8 live)')
    parser.add_argument('--fixture-save', action='store_true', help='opt into a private fixture save; defaults off')
    parser.add_argument('--isolation', choices=ISOLATION_MODES, default='original',
                        help='original = restricting SID + WRITE_RESTRICTED; low-mic = Low integrity only (host fallback)')
    args = parser.parse_args()
    need(os.name == 'nt' and struct.calcsize('P') == 8 and sys.version_info >= (3, 11), 'Require 64-bit Python 3.11+ on Windows')
    need(30 <= args.timeout <= 900 and 1 <= args.minimum_cases <= 999, 'Invalid timeout or minimum case count')
    request_actions = ('status', 'launch', 'verify-player-build', 'diagnose-gui')
    need(bool(args.request) == (args.action in request_actions), 'Use --request only and always for ' + '/'.join(request_actions))
    win = Win()
    if args.action == 'status':
        run = Run(workspace_path(win, args.workspace), args.request)
        owner(run)
        state = load_json(run.receipt)
        need(state.get('request') == args.request, 'Foreign status receipt')
        print(json.dumps(state, ensure_ascii=True, indent=2))
        return 2 if state.get('state') == 'BLOCKED' else 0
    with win.mutex():
        root, game, test = decide_inputs(win, args)
        if args.action == 'preflight':
            result = {'state': 'PREFLIGHT_PASS_NO_GAME', **preflight(win, game, test, random_sid(), args.isolation), 'spawned': False}
        elif args.action == 'prepare':
            result = prepare(win, root, game, test, args)
        elif args.action == 'verify-player-build':
            result = verify_player_build(win, Run(root, args.request), game, test, artifacts(args))
        elif args.action == 'diagnose-gui':
            run = Run(root, args.request)
            result = {**probe_prepared_gui(win, run, owner(run)), 'request': run.request}
        elif args.action == 'snapshot-protected-saves':
            win.no_game()
            snapshot = save_inventory(win, game)
            win.no_game()
            result = {'state': 'READ_ONLY_SNAPSHOT', 'spawned': False, 'save_count': len(snapshot['files']),
                      'root_auto_hash_count': sum('sha256' in entry for entry in snapshot['files'].values()),
                      'inventory_sha256': hashlib.sha256(json_bytes(snapshot)).hexdigest()}
        else:
            result = launch(win, Run(root, args.request), game, test, args)
        print(json.dumps(result, ensure_ascii=True, indent=2))
        return 2 if result['state'] == 'BLOCKED' else 0


if __name__ == '__main__':
    try:
        sys.exit(main())
    except (Blocked, OSError, ValueError, KeyError, TypeError, KeyboardInterrupt, subprocess.SubprocessError) as exc:
        print(json.dumps({'state': 'BLOCKED', 'error': str(exc) or type(exc).__name__}, ensure_ascii=True), file=sys.stderr)
        sys.exit(2)

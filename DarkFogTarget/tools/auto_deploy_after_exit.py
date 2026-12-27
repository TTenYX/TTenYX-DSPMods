"""One-shot pythonw worker. Queue via package.py or deploy_test_r2.py only."""
import ctypes as c
import json
import sys
import time
from ctypes import wintypes as w

from deploy_test_r2 import destinations, install, update_entry, verify
from package import DEPLOY_LOCK, PACKAGE_LOCK, PENDING, bundle, locked, log

GAME = 'dspgame.exe'
R2 = {'r2modman.exe', 'r2modmanplus.exe'}


class Process(c.Structure):
    _fields_ = [('size', w.DWORD), ('usage', w.DWORD), ('pid', w.DWORD),
                ('heap', c.c_void_p), ('module', w.DWORD), ('threads', w.DWORD),
                ('parent', w.DWORD), ('priority', w.LONG), ('flags', w.DWORD),
                ('name', w.WCHAR * 260)]


def running():
    """No shell or console process. Failed or partial snapshots never mean idle."""
    kernel = c.WinDLL('kernel32', use_last_error=True)
    kernel.CreateToolhelp32Snapshot.restype = w.HANDLE
    handle = kernel.CreateToolhelp32Snapshot(2, 0)  # TH32CS_SNAPPROCESS
    if not handle or handle == w.HANDLE(-1).value:
        raise c.WinError(c.get_last_error())
    found = {}
    try:
        item = Process(size=c.sizeof(Process))
        if not kernel.Process32FirstW(w.HANDLE(handle), c.byref(item)):
            raise c.WinError(c.get_last_error())
        while True:
            name = item.name.casefold()
            if name == GAME or name in R2:
                found[item.pid] = name
            if not kernel.Process32NextW(w.HANDLE(handle), c.byref(item)):
                if c.get_last_error() != 18:  # ERROR_NO_MORE_FILES
                    raise c.WinError(c.get_last_error())
                return found
    finally:
        kernel.CloseHandle(w.HANDLE(handle))


def close_r2():
    """Request a normal close only for top-level windows owned by R2, never DSPGAME."""
    user = c.WinDLL('user32', use_last_error=True)
    windows = []

    @c.WINFUNCTYPE(w.BOOL, w.HWND, w.LPARAM)
    def collect(hwnd, _):
        pid = w.DWORD()
        user.GetWindowThreadProcessId(w.HWND(hwnd), c.byref(pid))
        windows.append((hwnd, pid.value))
        return True

    if not user.EnumWindows(collect, 0):
        raise c.WinError(c.get_last_error())
    active = running()
    if GAME in active.values():
        return
    for hwnd, pid in windows:
        if active.get(pid) not in R2:
            continue
        owner = w.DWORD()
        user.GetWindowThreadProcessId(w.HWND(hwnd), c.byref(owner))
        if owner.value == pid and user.PostMessageW(w.HWND(hwnd), 0x0010, 0, 0):
            log(f'Requested normal close: {active[pid]} pid={pid}')


class Busy(Exception):
    pass


def guard():
    if running():
        raise Busy('DSPGAME or R2 restarted')


def current(request):
    try:
        return PENDING.read_text('ascii') == request
    except FileNotFoundError:
        return False


def run(request):
    log(f'Pending TEST request={request}; waiting for natural DSPGAME exit')
    quiet, retry_close = 0, 0
    while current(request):
        active = running()
        quiet = 0 if active else quiet + 1
        if GAME in active.values() or (not active and quiet < 3):
            time.sleep(2)
            continue
        if active and time.monotonic() < retry_close:
            time.sleep(2)
            continue
        try:
            # Other MODs use the same byte lock. Recheck the latest ZIP and both
            # processes *after* acquiring it, never hold either lock while waiting.
            with locked(DEPLOY_LOCK), locked(PACKAGE_LOCK):
                if not current(request):
                    break
                package = bundle()
                if package.digest != request.split()[1]:
                    raise ValueError('Queued ZIP has been replaced; repackage before deployment')
                try:
                    result = verify(package)
                except (FileNotFoundError, ValueError):
                    if active:
                        # Don't disturb R2 when the profile itself is missing or malformed.
                        _, _, _, mods = destinations(package)
                        update_entry(mods.read_bytes(), package)
                        close_r2()
                        retry_close = time.monotonic() + 20
                        continue
                    result = install(package, guard)
                log('AUTO-DEPLOY OK ' + json.dumps(result, ensure_ascii=False))
                PENDING.unlink()
                return
        except (Busy, BlockingIOError) as exc:
            log(f'Retrying after change in write window: {exc}')
            quiet = 0
            time.sleep(2)
    log('Superseded or cancelled; no import')


if __name__ == '__main__':
    try:
        run(sys.argv[1])
    except Exception as exc:
        log(f'AUTO-DEPLOY FAILED: {type(exc).__name__}: {exc}')
        raise SystemExit(1)

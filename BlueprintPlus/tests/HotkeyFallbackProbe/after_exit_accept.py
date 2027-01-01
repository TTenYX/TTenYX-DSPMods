"""Silent pythonw orchestrator for BlueprintPlus hotkey fallback + select-unbuilt acceptance.

Waits until every DSPGAME process has exited naturally (in-process Win32 Toolhelp32 snapshots only),
runs three HotkeyFallbackProbe scenarios plus InspectorFooter, and ONLY when all four pass:
gracefully closes r2modman via WM_CLOSE and runs tools/sync_dist_r2.py to package the six-file
Thunderstore layout and write cache + TEST profile with SHA-256 verification.

Never closes/signals any DSPGAME process. Never uploads to GitHub or Thunderstore. Never bumps version.
Restores TEST's original BlueprintPlus.dll on failure when safe (no DSPGAME running and not externally replaced).
"""
from __future__ import annotations

import ctypes
import datetime
import hashlib
import json
import os
from pathlib import Path
import subprocess
import sys
import time
import traceback
from ctypes import wintypes

HERE = Path(__file__).resolve().parent
MOD = HERE.parents[1]
R2_ROOT = Path(os.environ.get('APPDATA', r'C:\Users\Administrator\AppData\Roaming')) / 'r2modmanPlus-local' / 'DysonSphereProgram'
TEST_PROFILE = R2_ROOT / 'profiles' / 'TEST'
TEST_PKG_DIR = TEST_PROFILE / 'BepInEx' / 'plugins' / 'TTenYX-BlueprintPlus'
TEST_MAIN_DLL = TEST_PKG_DIR / 'BlueprintPlus.dll'
CANDIDATE_DLL = MOD / 'bin' / 'Release' / 'netstandard2.1' / 'BlueprintPlus.dll'
PROBE_DLL = HERE / 'bin' / 'Release' / 'netstandard2.1' / 'BlueprintPlus.HotkeyFallbackProbe.dll'
EXPECTED_CANDIDATE_SHA256 = '43acb090840755f12daf68152d680be9cd970dca2e2af5f0e7dadaa2ffc892f7'
EXPECTED_VERSION = '0.1.2'
PKG_DIR_NAME = 'TTenYX-BlueprintPlus'

HOTKEY_RUNNER = HERE / 'run_isolated.py'
FOOTER_RUNNER = MOD / 'tests' / 'InspectorFooter' / 'run_isolated.py'
HOTKEY_OUT_ROOT = HERE / 'out'
FOOTER_OUT_ROOT = MOD / 'tests' / 'InspectorFooter' / 'out'
SYNC_TOOL = MOD / 'tools' / 'sync_dist_r2.py'
EXPORT_DIST = Path(r'K:\戴森球计划\【MOD】修改仓库\2.导出的MOD\TEST-R2')
ACCEPTANCE_MD = MOD / 'docs' / '验收记录-0.1.2-热键回退与全选未建建筑-20261231.md'

LATEST_JSON = HOTKEY_OUT_ROOT / 'after-exit-latest.json'
POINTER_TXT = HOTKEY_OUT_ROOT / 'after-exit-latest-pointer.txt'
MUTEX_NAME = r'Local\BlueprintPlusHotkeyAfterExitOrchestrator'

CREATE_NO_WINDOW = 0x08000000
STARTF_USESHOWWINDOW = 0x00000001
SW_HIDE = 0
WM_CLOSE = 0x0010
ERROR_ALREADY_EXISTS = 183
TH32CS_SNAPPROCESS = 0x00000002
SYNCHRONIZE = 0x00100000
STILL_ACTIVE = 259

k32 = ctypes.WinDLL('kernel32', use_last_error=True)
u32 = ctypes.WinDLL('user32', use_last_error=True)


class PROCESSENTRY32W(ctypes.Structure):
    _fields_ = [
        ('dwSize', wintypes.DWORD),
        ('cntUsage', wintypes.DWORD),
        ('th32ProcessID', wintypes.DWORD),
        ('th32DefaultHeapID', ctypes.c_size_t),
        ('th32ModuleID', wintypes.DWORD),
        ('cntThreads', wintypes.DWORD),
        ('th32ParentProcessID', wintypes.DWORD),
        ('pcPriClassBase', ctypes.c_long),
        ('dwFlags', wintypes.DWORD),
        ('szExeFile', wintypes.WCHAR * 260),
    ]


k32.CreateToolhelp32Snapshot.argtypes = [wintypes.DWORD, wintypes.DWORD]
k32.CreateToolhelp32Snapshot.restype = wintypes.HANDLE
k32.Process32FirstW.argtypes = [wintypes.HANDLE, ctypes.POINTER(PROCESSENTRY32W)]
k32.Process32FirstW.restype = wintypes.BOOL
k32.Process32NextW.argtypes = [wintypes.HANDLE, ctypes.POINTER(PROCESSENTRY32W)]
k32.Process32NextW.restype = wintypes.BOOL
k32.CloseHandle.argtypes = [wintypes.HANDLE]
k32.CloseHandle.restype = wintypes.BOOL
k32.OpenProcess.argtypes = [wintypes.DWORD, wintypes.BOOL, wintypes.DWORD]
k32.OpenProcess.restype = wintypes.HANDLE
k32.GetExitCodeProcess.argtypes = [wintypes.HANDLE, ctypes.POINTER(wintypes.DWORD)]
k32.GetExitCodeProcess.restype = wintypes.BOOL
k32.CreateMutexW.argtypes = [ctypes.c_void_p, wintypes.BOOL, wintypes.LPCWSTR]
k32.CreateMutexW.restype = wintypes.HANDLE

WNDENUMPROC = ctypes.WINFUNCTYPE(ctypes.c_bool, wintypes.HWND, wintypes.LPARAM)
u32.EnumWindows.argtypes = [WNDENUMPROC, wintypes.LPARAM]
u32.EnumWindows.restype = wintypes.BOOL
u32.IsWindowVisible.argtypes = [wintypes.HWND]
u32.IsWindowVisible.restype = wintypes.BOOL
u32.GetWindowThreadProcessId.argtypes = [wintypes.HWND, ctypes.POINTER(wintypes.DWORD)]
u32.GetWindowThreadProcessId.restype = wintypes.DWORD
u32.PostMessageW.argtypes = [wintypes.HWND, wintypes.UINT, wintypes.WPARAM, wintypes.LPARAM]
u32.PostMessageW.restype = wintypes.BOOL


class Runtime:
    def __init__(self):
        self.mutex = None
        self.run_dir: Path | None = None
        self.log_path: Path | None = None
        self.data: dict = {}


R = Runtime()


def now_iso() -> str:
    return datetime.datetime.now().astimezone().isoformat(timespec='seconds')


def log(msg: str) -> None:
    line = f'[{now_iso()}] {msg}'
    try:
        if R.log_path is not None:
            with R.log_path.open('a', encoding='utf-8') as f:
                f.write(line + '\n')
    except Exception:
        pass


def persist_state(state: str | None = None, **fields) -> None:
    if state is not None:
        R.data['state'] = state
    R.data.update(fields)
    R.data['updated_at'] = now_iso()
    try:
        HOTKEY_OUT_ROOT.mkdir(parents=True, exist_ok=True)
        tmp = LATEST_JSON.with_name('after-exit-latest.json.tmp')
        tmp.write_text(json.dumps(R.data, ensure_ascii=False, indent=2), encoding='utf-8')
        os.replace(tmp, LATEST_JSON)
    except Exception as exc:
        log(f'persist_state failed: {exc!r}')
    scalars = ' '.join(
        f'{k}={v}' for k, v in fields.items()
        if isinstance(v, (str, int, float, bool, type(None))) and k not in ('note',)
    )
    log(f"state={R.data.get('state')} stage={R.data.get('current_stage')} {scalars}")


def sha256_bytes(b: bytes) -> str:
    return hashlib.sha256(b).hexdigest()


def sha256_file(p: Path) -> str | None:
    try:
        return sha256_bytes(p.read_bytes())
    except OSError:
        return None


def snapshot_processes() -> list[tuple[int, str]]:
    result = []
    snap = k32.CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0)
    invalid = ctypes.c_void_p(-1).value
    if not snap or snap == invalid:
        raise RuntimeError(f'CreateToolhelp32Snapshot failed err={ctypes.get_last_error()}')
    try:
        pe = PROCESSENTRY32W()
        pe.dwSize = ctypes.sizeof(PROCESSENTRY32W)
        ok = k32.Process32FirstW(snap, ctypes.byref(pe))
        while ok:
            result.append((int(pe.th32ProcessID), str(pe.szExeFile).lower()))
            ok = k32.Process32NextW(snap, ctypes.byref(pe))
    finally:
        k32.CloseHandle(snap)
    return result


def pids_named(name_lower: str) -> list[int]:
    try:
        return sorted(pid for pid, name in snapshot_processes() if name == name_lower)
    except Exception as exc:
        log(f'snapshot_processes failed for {name_lower}: {exc!r}; assuming present for safety')
        return [-1]


def acquire_single_instance() -> bool:
    h = k32.CreateMutexW(None, True, MUTEX_NAME)
    if not h:
        return False
    R.mutex = h
    return ctypes.get_last_error() != ERROR_ALREADY_EXISTS


def find_python_exe() -> Path:
    if sys.executable:
        cand = Path(sys.executable).with_name('python.exe')
        if cand.is_file():
            return cand
    fallback = Path(r'C:\Users\Administrator\AppData\Local\Programs\Python\Python313\python.exe')
    if fallback.is_file():
        return fallback
    raise RuntimeError(f'python.exe not found (sys.executable={sys.executable})')


def hidden_run(cmd: list[str], cwd: Path, timeout_sec: int, env: dict | None = None) -> tuple[int, str, str]:
    si = subprocess.STARTUPINFO()
    si.dwFlags |= STARTF_USESHOWWINDOW
    si.wShowWindow = SW_HIDE
    p = subprocess.run(
        cmd, cwd=str(cwd), stdin=subprocess.DEVNULL,
        stdout=subprocess.PIPE, stderr=subprocess.PIPE,
        text=True, encoding='utf-8', errors='replace',
        timeout=timeout_sec, creationflags=CREATE_NO_WINDOW,
        startupinfo=si, env=env,
    )
    return p.returncode, p.stdout or '', p.stderr or ''


def extract_receipt_from_stdout(stdout: str) -> dict | None:
    dec = json.JSONDecoder()
    positions = [i for i, ch in enumerate(stdout) if ch == '{']
    for pos in reversed(positions):
        try:
            obj, _ = dec.raw_decode(stdout[pos:])
        except ValueError:
            continue
        if isinstance(obj, dict) and 'accepted' in obj and 'out' in obj:
            return obj
    return None


def load_full_run_info(stdout: str, out_root: Path, known_before: set[str], since_ts: float) -> tuple[dict, str | None]:
    quick = extract_receipt_from_stdout(stdout) or {}
    candidates: list[Path] = []
    if quick.get('out'):
        candidates.append(Path(str(quick['out'])) / 'run-info.json')
    if out_root.is_dir():
        for p in out_root.glob('*/run-info.json'):
            try:
                if str(p.resolve()) not in known_before or p.stat().st_mtime >= since_ts - 2:
                    candidates.append(p)
            except OSError:
                continue
    seen = set()
    for p in candidates:
        key = str(p)
        if key in seen:
            continue
        seen.add(key)
        try:
            rp = Path(p).resolve()
            rp.relative_to(out_root.resolve())
            obj = json.loads(rp.read_text(encoding='utf-8'))
            if isinstance(obj, dict) and ('accepted' in obj or 'request' in obj):
                return obj, str(rp)
        except Exception:
            continue
    if quick:
        out_p = Path(str(quick.get('out', ''))) / 'run-info.json'
        return quick, str(out_p)
    return {}, None


def collect_fail_lines(out_dir: Path | None) -> list[str]:
    if not out_dir:
        return []
    lp = out_dir / 'liveprobe.log'
    if not lp.is_file():
        return []
    try:
        lines = lp.read_text(encoding='utf-8', errors='replace').splitlines()
        return [l for l in lines if l.startswith('FAIL ') or 'TIMED OUT' in l or l.startswith('EXCEPTION')][-20:]
    except OSError:
        return []


def run_one_suite(step_name: str, script: Path, args: list[str], out_root: Path, timeout_sec: int) -> tuple[str, dict]:
    py = find_python_exe()
    known_before = {str(p.resolve()) for p in (out_root.glob('*/run-info.json') if out_root.is_dir() else [])}
    t0 = time.monotonic()
    ts0 = time.time()
    cmd = [str(py), '-X', 'utf8', str(script), *args]
    env = dict(os.environ)
    env['PYTHONIOENCODING'] = 'utf-8'
    timed_out = False
    try:
        rc, out, err = hidden_run(cmd, MOD, timeout_sec, env=env)
    except subprocess.TimeoutExpired as exc:
        timed_out = True
        rc = -999
        raw_o, raw_e = exc.stdout, exc.stderr
        out = raw_o.decode('utf-8', 'replace') if isinstance(raw_o, (bytes, bytearray)) else str(raw_o or '')
        err = (raw_e.decode('utf-8', 'replace') if isinstance(raw_e, (bytes, bytearray)) else str(raw_e or '')) + '\nORCHESTRATOR_SUBPROCESS_TIMEOUT'
    except Exception as exc:
        rc = -998
        out, err = '', f'ORCHESTRATOR_SUBPROCESS_EXCEPTION: {exc!r}'
    dur = round(time.monotonic() - t0, 1)

    try:
        (R.run_dir / f'{step_name}.stdout.log').write_text(out, encoding='utf-8')
        (R.run_dir / f'{step_name}.stderr.log').write_text(err, encoding='utf-8')
    except Exception:
        pass

    receipt, info_path = load_full_run_info(out, out_root, known_before, ts0)
    out_dir = Path(info_path).parent if info_path else (Path(str(receipt['out'])) if receipt.get('out') else None)
    combined = out + '\n' + err + '\n' + str(receipt.get('error', ''))
    spawned_flag = receipt.get('spawned')

    step_rec = {
        'name': step_name,
        'command': cmd,
        'returncode': rc,
        'duration_sec': dur,
        'timed_out': timed_out,
        'accepted': bool(receipt.get('accepted')) if 'accepted' in receipt else False,
        'probe_summary': receipt.get('probe_summary'),
        'probe_pass': receipt.get('probe_pass'),
        'probe_fail': receipt.get('probe_fail'),
        'build': receipt.get('build'),
        'saves_unchanged': receipt.get('saves_unchanged'),
        'spawned': spawned_flag,
        'run_info_path': info_path,
        'out_dir': str(out_dir) if out_dir else None,
        'error': receipt.get('error'),
        'stdout_tail': out[-1800:],
        'stderr_tail': err[-1500:],
        'fail_lines': collect_fail_lines(out_dir),
    }
    R.data.setdefault('steps', []).append(step_rec)

    if rc != 0 and 'Existing DSPGAME' in combined and not bool(spawned_flag):
        log(f'{step_name}: pre-spawn blocked by concurrent DSPGAME (never spawned); returning to waiting-game')
        return 'interference', step_rec

    ok = (rc == 0 and step_rec['accepted'] is True and not timed_out)
    log(f"{step_name}: rc={rc} accepted={step_rec['accepted']} summary={step_rec['probe_summary']} "
        f"build={step_rec['build']} dur={dur}s info={info_path}")
    return ('ok' if ok else 'failed'), step_rec


def restore_test_dll(reason: str) -> bool:
    backup = R.data.get('test_dll_backup_path')
    orig_sha = R.data.get('test_dll_original_sha256')
    cand_sha = R.data.get('candidate_sha256')
    if not backup or not orig_sha or not Path(backup).is_file():
        R.data['test_dll_restored'] = False
        R.data['restore_note'] = f'{reason}: no backup recorded, nothing to restore'
        return False
    if pids_named('dspgame.exe'):
        R.data['test_dll_restored'] = False
        R.data['restore_note'] = f'{reason}: DSPGAME currently running, did not touch TEST DLL'
        log(R.data['restore_note'])
        return False
    cur_sha = sha256_file(TEST_MAIN_DLL)
    if cur_sha != cand_sha and cur_sha != orig_sha:
        R.data['test_dll_restored'] = False
        R.data['restore_note'] = f'{reason}: TEST DLL sha {cur_sha} differs from both candidate and original; left untouched'
        log(R.data['restore_note'])
        return False
    try:
        tmp = TEST_MAIN_DLL.with_name('BlueprintPlus.dll.restore-tmp')
        tmp.write_bytes(Path(backup).read_bytes())
        os.replace(tmp, TEST_MAIN_DLL)
        after = sha256_file(TEST_MAIN_DLL)
        ok = after == orig_sha
        R.data['test_dll_restored'] = ok
        R.data['test_dll_current_sha256'] = after
        R.data['restore_note'] = f'{reason}: restored={ok} sha={after}'
        log(R.data['restore_note'])
        return ok
    except Exception as exc:
        R.data['test_dll_restored'] = False
        R.data['restore_note'] = f'{reason}: restore exception {exc!r}'
        log(R.data['restore_note'])
        return False


def place_candidate_into_test() -> bool:
    if pids_named('dspgame.exe'):
        return False
    if sha256_file(CANDIDATE_DLL) != EXPECTED_CANDIDATE_SHA256:
        return False
    TEST_PKG_DIR.mkdir(parents=True, exist_ok=True)
    tmp = TEST_MAIN_DLL.with_name('BlueprintPlus.dll.candidate-tmp')
    tmp.write_bytes(CANDIDATE_DLL.read_bytes())
    os.replace(tmp, TEST_MAIN_DLL)
    after = sha256_file(TEST_MAIN_DLL)
    R.data['test_dll_current_sha256'] = after
    log(f'placed candidate into TEST temporarily: sha={after}')
    return after == EXPECTED_CANDIDATE_SHA256


def wait_for_game_exit(reason: str, timeout_sec: float = 8 * 3600) -> bool:
    deadline = time.monotonic() + timeout_sec
    zero_streak = 0
    last_beat = 0.0
    persist_state('waiting-game', current_stage=reason, dspgame_pids=pids_named('dspgame.exe'),
                  r2modman_pids=pids_named('r2modman.exe'))
    log(f'waiting for natural DSPGAME exit ({reason}), timeout={int(timeout_sec)}s')
    while time.monotonic() < deadline:
        d_pids = pids_named('dspgame.exe')
        r_pids = pids_named('r2modman.exe')
        if d_pids:
            if zero_streak > 0:
                log(f'DSPGAME reappeared during stability count: {d_pids}; resetting streak')
            zero_streak = 0
        else:
            zero_streak += 1
        now_m = time.monotonic()
        if zero_streak >= 3:
            log(f'DSPGAME absent across {zero_streak} polls (~{zero_streak * 5}s); game exit confirmed')
            persist_state('waiting-game', current_stage=reason + ':satisfied', dspgame_pids=[], r2modman_pids=r_pids)
            return True
        if now_m - last_beat >= 20.0:
            last_beat = now_m
            persist_state('waiting-game', current_stage=reason, dspgame_pids=d_pids,
                          r2modman_pids=r_pids, zero_streak=zero_streak,
                          remaining_wait_sec=max(0, int(deadline - now_m)))
        time.sleep(5.0)
    persist_state('timeout-waiting-game', current_stage=reason,
                  failure_reason=f'DSPGAME still running after {int(timeout_sec)}s wait')
    log('timeout-waiting-game reached; exiting without side effects')
    write_acceptance_md()
    return False


def post_wm_close_to_r2() -> int:
    r2_pids = set(pids_named('r2modman.exe'))
    if not r2_pids:
        return 0
    sent = 0

    def cb(hwnd, lparam):
        nonlocal sent
        try:
            if u32.IsWindowVisible(hwnd):
                pid = wintypes.DWORD()
                u32.GetWindowThreadProcessId(hwnd, ctypes.byref(pid))
                if int(pid.value) in r2_pids:
                    u32.PostMessageW(hwnd, WM_CLOSE, 0, 0)
                    sent += 1
        except Exception:
            pass
        return True

    u32.EnumWindows(WNDENUMPROC(cb), 0)
    return sent


def close_r2modman_gracefully(max_wait_sec: float = 30.0) -> bool:
    if pids_named('dspgame.exe'):
        log('refusing to close r2modman while DSPGAME is running')
        return False
    if not pids_named('r2modman.exe'):
        return True
    sent = post_wm_close_to_r2()
    log(f'sent WM_CLOSE to {sent} r2modman windows; waiting up to {max_wait_sec}s')
    deadline = time.monotonic() + max_wait_sec
    while time.monotonic() < deadline:
        if not pids_named('r2modman.exe'):
            log('r2modman exited gracefully')
            time.sleep(1.0)
            return True
        time.sleep(1.0)
    log('r2modman still running after WM_CLOSE timeout; NOT force-killing it')
    return False


def test_phase_once() -> str:
    R.data['steps'] = []
    cand_sha = sha256_file(CANDIDATE_DLL)
    if cand_sha != EXPECTED_CANDIDATE_SHA256:
        log(f'candidate SHA changed ({cand_sha}); aborting before tests')
        return 'aborted-build-changed'
    R.data['candidate_sha256'] = cand_sha
    R.data['probe_sha256'] = sha256_file(PROBE_DLL)

    persist_state('tests-running', current_stage='backup-test-dll', candidate_sha256=cand_sha)
    if pids_named('dspgame.exe'):
        return 'interference'
    orig_bytes = TEST_MAIN_DLL.read_bytes()
    orig_sha = sha256_bytes(orig_bytes)
    backup_path = R.run_dir / 'test-dll-backup.dll'
    backup_path.write_bytes(orig_bytes)
    R.data['test_dll_original_sha256'] = orig_sha
    R.data['test_dll_backup_path'] = str(backup_path)
    log(f'backed up TEST BlueprintPlus.dll sha={orig_sha} -> {backup_path}')

    if not place_candidate_into_test():
        return 'interference'

    pin = EXPECTED_CANDIDATE_SHA256
    suites = [
        ('hotkey-no-dspcore', HOTKEY_RUNNER,
         ['--scenario', 'no-dspcore', '--confirm-single-launch', '--expected-dll-sha256', pin], HOTKEY_OUT_ROOT, 900),
        ('hotkey-no-dspcore-uxa', HOTKEY_RUNNER,
         ['--scenario', 'no-dspcore-uxa', '--confirm-single-launch', '--expected-dll-sha256', pin], HOTKEY_OUT_ROOT, 900),
        ('hotkey-with-dspcore', HOTKEY_RUNNER,
         ['--scenario', 'with-dspcore', '--confirm-single-launch', '--expected-dll-sha256', pin], HOTKEY_OUT_ROOT, 900),
        ('inspector-footer-dspcore', FOOTER_RUNNER,
         ['--confirm-single-launch', '--expected-dll-sha256', pin], FOOTER_OUT_ROOT, 1200),
    ]
    for name, script, args, out_root, tmo in suites:
        if pids_named('dspgame.exe'):
            log(f'DSPGAME appeared before {name}; restoring TEST DLL and retreating to waiting-game')
            restore_test_dll(f'before {name} due to new DSPGAME')
            return 'interference'
        persist_state('tests-running', current_stage=name, candidate_sha256=cand_sha)
        outcome, _rec = run_one_suite(name, script, args, out_root, tmo)
        if outcome == 'interference':
            restore_test_dll(f'after pre-spawn interference at {name}')
            return 'interference'
        if outcome != 'ok':
            return 'failed'
    return 'all-pass'


def verify_and_run_sync() -> tuple[bool, dict]:
    if pids_named('dspgame.exe') or pids_named('r2modman.exe'):
        return False, {'reason': 'DSPGAME or r2modman still present before sync'}
    py = find_python_exe()
    try:
        rc, out, err = hidden_run([str(py), '-X', 'utf8', str(SYNC_TOOL)], MOD, 180)
    except Exception as exc:
        return False, {'reason': f'sync subprocess exception: {exc!r}'}
    (R.run_dir / 'sync-dist-r2.stdout.log').write_text(out, encoding='utf-8')
    (R.run_dir / 'sync-dist-r2.stderr.log').write_text(err, encoding='utf-8')

    zip_export = EXPORT_DIST / f'TTenYX-BlueprintPlus-{EXPECTED_VERSION}.zip'
    zip_local = MOD / 'dist' / f'BlueprintPlus-{EXPECTED_VERSION}.zip'
    report_json = EXPORT_DIST / f'sync-TTenYX-BlueprintPlus-{EXPECTED_VERSION}-report.json'
    cache_dir = R2_ROOT / 'cache' / PKG_DIR_NAME / EXPECTED_VERSION
    profile_plugin_dir = TEST_PKG_DIR

    info = {
        'sync_returncode': rc,
        'sync_stdout_tail': out[-1500:],
        'sync_stderr_tail': err[-1000:],
        'sync_match_seen': ('FILES-ONLY SYNC MATCH' in out and 'FILES-ONLY SYNC MISMATCH' not in out),
        'zip_path': str(zip_export),
        'zip_local_dist_path': str(zip_local),
        'cache_dir': str(cache_dir),
        'profile_plugin_dir': str(profile_plugin_dir),
        'report_json': str(report_json),
    }
    ok = rc == 0 and info['sync_match_seen'] and zip_export.is_file() and zip_local.is_file()

    zip_sha = sha256_file(zip_export)
    info['zip_sha256'] = zip_sha
    info['zip_local_sha256'] = sha256_file(zip_local)
    if zip_sha != info['zip_local_sha256']:
        ok = False
        info['zip_local_mismatch'] = True

    rep = {}
    if report_json.is_file():
        try:
            rep = json.loads(report_json.read_text(encoding='utf-8'))
        except Exception as exc:
            info['report_parse_error'] = repr(exc)
            ok = False
    info['sync_report_match'] = rep.get('match')
    if rep.get('match') is not True or rep.get('zip_sha256') != zip_sha:
        ok = False

    files_check = {}
    six = ['BlueprintPlus.dll', 'manifest.json', 'icon.png', 'README.md', 'CHANGELOG.md', 'THIRD_PARTY_NOTICES.md']
    for fn in six:
        hz = None
        hp = sha256_file(profile_plugin_dir / fn)
        hc = sha256_file(cache_dir / fn)
        try:
            import zipfile
            with zipfile.ZipFile(zip_export) as z:
                hz = sha256_bytes(z.read(fn))
        except Exception:
            hz = None
        match = hz is not None and hz == hp == hc
        files_check[fn] = {'zip': hz, 'cache': hc, 'profile': hp, 'match': match}
        if not match:
            ok = False
    info['files'] = files_check
    info['dll_sha256_in_pkg'] = files_check['BlueprintPlus.dll']['profile']
    if info['dll_sha256_in_pkg'] != EXPECTED_CANDIDATE_SHA256:
        ok = False
        info['dll_hash_differs_from_reviewed_candidate'] = True

    return ok, info


def write_acceptance_md() -> None:
    p = ACCEPTANCE_MD
    if not p.is_file():
        return
    lines = [
        f'- 编排器最终状态：**`{R.data.get("state")}`**',
        f'- 编排器 PID：{R.data.get("pid")}；启动时间：{R.data.get("started_at")}；最后更新时间：{R.data.get("updated_at")}',
        f'- 候选 DLL SHA-256：`{R.data.get("candidate_sha256")}`；探针 DLL SHA-256：`{R.data.get("probe_sha256")}`',
        f'- TEST 原 DLL SHA-256：`{R.data.get("test_dll_original_sha256")}`',
        f'- 当前 TEST 插件目录内 `BlueprintPlus.dll` SHA-256：`{sha256_file(TEST_MAIN_DLL)}`（失败恢复结果 `{R.data.get("test_dll_restored")}`；备注：{R.data.get("restore_note") or "已打包同步或尚未改写"}）',
        f'- 并发 `Existing DSPGAME` 未启动即拦截并退回等待的次数：{len(R.data.get("interference_events") or [])}',
        '',
        '| 测试步骤 | 退出码 | accepted | 断言摘要 | build 戳 | 耗时(s) |',
        '|---|---:|---|---|---|---:|',
    ]
    steps = R.data.get('steps') or []
    if not steps:
        lines.append('| （尚未进入测试步骤） | - | - | - | - | - |')
    for st in steps:
        lines.append(
            f"| `{st.get('name')}` | {st.get('returncode')} | `{st.get('accepted')}` | {st.get('probe_summary') or '无'} | {st.get('build') or '-'} | {st.get('duration_sec')} |"
        )
    lines.append('')
    lines.append('各轮报告与截图目录（逐条 PASS/FAIL 与 `probe-done.txt` 在对应目录）：')
    for st in steps:
        lines.append(f"- `{st.get('name')}`：`{st.get('run_info_path') or st.get('out_dir') or '未生成 run-info.json'}`")
        for fl in (st.get('fail_lines') or [])[:8]:
            lines.append(f'  - `{fl[:180]}`')

    lines.append('')
    if R.data.get('state') == 'done-ok':
        dep = R.data.get('deploy') or {}
        lines.append('**四组隔离测试全部通过，且已打包六件套并直写 R2 TEST（脚本层面核验通过）**：')
        lines.append(f"- zip：`{dep.get('zip_path')}`（SHA-256 `{dep.get('zip_sha256')}`）")
        lines.append(f"- `cache` 目录：`{dep.get('cache_dir')}`")
        lines.append(f"- `profile plugins` 目录：`{dep.get('profile_plugin_dir')}`")
        lines.append(f"- `sync_dist_r2.py` 退出码 `{dep.get('sync_returncode')}`，`FILES-ONLY SYNC MATCH` = `{dep.get('sync_match_seen')}`，同步报告 `match` = `{dep.get('sync_report_match')}`；包内 DLL 哈希 == 候选哈希。")
        lines.append(f'- 编排器已自动优雅关闭 r2modman（WM_CLOSE 正常退出，未强杀）：`{R.data.get("r2modman_closed")}`。')
    else:
        reason = (R.data.get('failure_reason') or R.data.get('blocked_reason')
                  or R.data.get('error_traceback') or '见上方步骤与运行日志')
        lines.append(f'**未通过/未完成原因**：{reason}')
        lines.append(f'- 编排器日志：`{R.log_path}`')
        lines.append(f'- 状态 JSON：`{LATEST_JSON}`')
        lines.append('- 按规则未执行打包导入（或停在导入前保护步骤），TEST 原始状态见上方恢复记录。')

    lines.append('')
    lines.append('> **注意**：即便上方显示 `done-ok`，它也只代表编排器脚本与隔离探针自评通过；'
                 '本记录第四节列出的 MCP 只读交叉核验、`ui_text_pixel_check` 墨迹核验、`read_image` 人工回读截图与 R2 界面停用/启用往返仍需补做或确认。')

    try:
        raw = p.read_bytes()
        crlf = raw.count(b'\r\n') == raw.count(b'\n')
        txt = raw.decode('utf-8').replace('\r\n', '\n')
        begin = '<!-- BEGIN_AUTO_ORCHESTRATOR -->'
        end = '<!-- END_AUTO_ORCHESTRATOR -->'
        i = txt.index(begin)
        j = txt.index(end, i)
        body = txt[:i + len(begin)] + '\n' + '\n'.join(lines) + '\n' + txt[j:]
        out = (body.replace('\n', '\r\n') if crlf else body).encode('utf-8')
        tmp = p.with_name(p.name + '.tmp-auto')
        tmp.write_bytes(out)
        os.replace(tmp, p)
        log('acceptance markdown auto block updated')
    except Exception as exc:
        log(f'write_acceptance_md failed: {exc!r}')


def finalize(state: str, **extra) -> None:
    persist_state(state, current_stage='finished', **extra)
    write_acceptance_md()


def orchestrate() -> int:
    manifest = json.loads((MOD / 'manifest.json').read_text(encoding='utf-8-sig'))
    if manifest.get('version_number') != EXPECTED_VERSION:
        finalize('aborted-version-changed', failure_reason=f'manifest version {manifest.get("version_number")} != {EXPECTED_VERSION}')
        return 2
    for f in (CANDIDATE_DLL, PROBE_DLL, HOTKEY_RUNNER, FOOTER_RUNNER, SYNC_TOOL, TEST_MAIN_DLL):
        if not Path(f).is_file():
            finalize('orchestrator-error', failure_reason=f'required file missing: {f}')
            return 2
    cur_cand = sha256_file(CANDIDATE_DLL)
    R.data['candidate_sha256'] = cur_cand
    R.data['probe_sha256'] = sha256_file(PROBE_DLL)
    if cur_cand != EXPECTED_CANDIDATE_SHA256:
        finalize('aborted-build-changed', failure_reason=f'candidate DLL SHA {cur_cand} != expected {EXPECTED_CANDIDATE_SHA256} at start')
        return 2

    if not wait_for_game_exit('initial-wait-for-natural-game-exit', timeout_sec=8 * 3600):
        return 2

    while True:
        res = test_phase_once()
        if res == 'interference':
            ev = {'at': now_iso(), 'reason': 'pre-spawn interference or DSPGAME appeared during test phase'}
            R.data.setdefault('interference_events', []).append(ev)
            persist_state('waiting-game', current_stage='interference-retreat', interference_events=R.data['interference_events'])
            if len(R.data['interference_events']) > 15:
                restore_test_dll('too many interference retreats')
                finalize('test-failed', failure_reason='too many pre-spawn interferences (>15) from newly started DSPGAME')
                return 2
            if not wait_for_game_exit('wait-after-concurrent-game-exit', timeout_sec=8 * 3600):
                return 2
            continue
        if res == 'aborted-build-changed':
            restore_test_dll('candidate build changed')
            finalize('aborted-build-changed', failure_reason='candidate DLL SHA-256 changed (source rebuilt by another process); stopped without deploying')
            return 2
        if res == 'failed':
            restore_test_dll('one or more test suites failed')
            finalize('test-failed', failure_reason='at least one isolated suite failed or was not accepted=true; TEST original DLL restored where safe, NO package/deploy performed')
            return 2
        break

    if sha256_file(CANDIDATE_DLL) != EXPECTED_CANDIDATE_SHA256 or sha256_file(PROBE_DLL) != R.data.get('probe_sha256'):
        restore_test_dll('artifacts changed after tests passed')
        finalize('aborted-build-changed', failure_reason='candidate or probe DLL changed after test pass; refusing to deploy mismatched package')
        return 2

    while pids_named('dspgame.exe'):
        log('DSPGAME started again after tests passed; waiting for natural exit before touching r2modman/TEST package')
        if not wait_for_game_exit('wait-before-deploy-game-exit', timeout_sec=8 * 3600):
            return 2
        if sha256_file(CANDIDATE_DLL) != EXPECTED_CANDIDATE_SHA256:
            finalize('aborted-build-changed', failure_reason='candidate DLL changed while waiting before deploy')
            return 2

    persist_state('deploying', current_stage='closing-r2modman')
    if not close_r2modman_gracefully(30.0):
        persist_state('deploying', current_stage='closing-r2modman-failed', package_synced=False)
        finalize('blocked-r2modman-still-running',
                 blocked_reason='r2modman did not exit within 30s after WM_CLOSE; tests passed and candidate DLL is in TEST plugins dir, but full six-file sync was NOT run to avoid half-written cache/profile while r2modman is alive',
                 r2modman_closed=False, package_synced=False)
        return 2

    persist_state('deploying', current_stage='sync-dist-r2', r2modman_closed=True)
    ok_sync, dep_info = verify_and_run_sync()
    if not ok_sync:
        finalize('deploy-failed', deploy=dep_info, package_synced=False, r2modman_closed=True,
                 failure_reason='sync_dist_r2.py failed or zip/cache/profile SHA-256 verification failed; inspect sync logs')
        return 2

    finalize('done-ok', deploy=dep_info, package_synced=True, r2modman_closed=True,
             upload_github='未上传（未 push、未打 tag、未建 Release）',
             upload_thunderstore='未上传（未发布）',
             version_kept=EXPECTED_VERSION,
             pending_human_or_session_checks=[
                 'MCP selftest_report / ui_shot_check / ui_text_pixel_check',
                 'read_image 人工回读实机整屏截图',
                 'MCP r2_import_evidence / r2_offline_deploy_check / r2_entry_sanity',
                 'R2 界面停用/启用往返（待用户下次打开 r2modman 确认）',
             ])
    log('orchestrator completed successfully: done-ok')
    return 0


def main() -> int:
    devnull = open(os.devnull, 'w', encoding='utf-8')
    if sys.stdout is None:
        sys.stdout = devnull
    if sys.stderr is None:
        sys.stderr = devnull

    HOTKEY_OUT_ROOT.mkdir(parents=True, exist_ok=True)
    if not acquire_single_instance():
        try:
            with (HOTKEY_OUT_ROOT / 'after-exit-mutex-conflict.log').open('a', encoding='utf-8') as f:
                f.write(f'[{now_iso()}] pid={os.getpid()} skipped: mutex already held\n')
        except Exception:
            pass
        return 0

    ts = time.strftime('%Y%m%d-%H%M%S')
    R.run_dir = HOTKEY_OUT_ROOT / f'after-exit-run-{ts}-{os.getpid()}'
    R.run_dir.mkdir(parents=True, exist_ok=True)
    R.log_path = R.run_dir / 'orchestrator.log'

    R.data = {
        'state': 'starting',
        'pid': os.getpid(),
        'started_at': now_iso(),
        'run_dir': str(R.run_dir),
        'orchestrator_log': str(R.log_path),
        'script': str(Path(__file__).resolve()),
        'candidate_path': str(CANDIDATE_DLL),
        'expected_candidate_sha256': EXPECTED_CANDIDATE_SHA256,
        'version_target': EXPECTED_VERSION,
        'steps': [],
        'interference_events': [],
    }
    try:
        POINTER_TXT.write_text(str(R.run_dir) + '\n' + str(LATEST_JSON) + '\n', encoding='utf-8')
    except Exception as exc:
        log(f'pointer write failed: {exc!r}')
    log('orchestrator started under pid=' + str(os.getpid()) + ' exe=' + str(sys.executable))

    try:
        return orchestrate()
    except Exception:
        tb = traceback.format_exc()
        log('UNEXPECTED ORCHESTRATOR EXCEPTION:\n' + tb)
        try:
            if R.data.get('test_dll_original_sha256'):
                restore_test_dll('after unexpected orchestrator exception')
        except Exception as exc:
            log(f'restore during exception failed: {exc!r}')
        finalize('orchestrator-error', failure_reason=tb[-3000:])
        return 3


if __name__ == '__main__':
    raise SystemExit(main())

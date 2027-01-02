"""Run AutoMiner isolated live self-test FIRST, import into R2 TEST only after PASS.

Why this exists (2026-12-31 lesson):
``package.py --test`` / ``auto_deploy_after_exit`` only wait for ``DSPGAME`` to exit
and then install the queued ZIP immediately — they have NO live self-test gate.
If you want the order "isolate -> live PASS -> import TEST", use this script
instead of ``package.py --test``:

    python -X utf8 -B tools/verify_then_deploy_test.py ^
      --zip dist/AutoMiner-<tag>.zip ^
      --zip-sha256 <64-hex zip sha256> ^
      --dll-sha256 <64-hex AutoMiner.dll sha256> ^
      --min-pass 32

Safety contract:
- Never terminates or signals the user's ``DSPGAME``. In ``--mode wait`` (default)
  it polls process names in-process via Toolhelp32 until ``dspgame.exe`` is absent
  for >=3 consecutive snapshots. In ``--mode now`` it exits 4 immediately if the
  game is running (callers must obtain explicit user consent via the assistant's
  ask_user_question and use CloseMainWindow themselves before launching this).
- ``run_isolated.py`` refuses ``pythonw.exe`` (it checks ``sys.executable`` ends
  with ``python.exe``); the isolated runner subprocess is therefore always
  launched with sibling ``python.exe`` and ``CREATE_NO_WINDOW``. The outer waiter
  itself CAN be started under ``pythonw.exe`` for silent background waiting.
- Only after ``run-info.json`` (state=PASS, errors empty, main_sha256 match,
  protected_saves unchanged, configs unchanged, private_probe_removed, report
  hash match, natural exit), ``selftest.log`` (SUMMARY PASS=n FAIL=0 with n>=min_pass,
  PASS line count == n, no FAIL lines) and ``LogOutput.log`` (no AutoMiner
  Error/Fatal, no native-sprite fallback warning or ``--require-no-warn`` strings)
  all pass does it acquire ``auto_deploy_after_exit.locked()`` and call
  ``r2.run(..., 'apply')`` + ``'verify'``.
- Never touches another package's queued ``pending-test.json`` (refuses to
  deploy); clears an identical pending entry while holding the same lock so a
  stale background watcher cannot re-import afterwards.

This is a side-effecting CLI script (starts isolated game, writes R2 TEST), so by
design it is NOT an MCP read-only tool.
"""
from __future__ import annotations

import argparse
from contextlib import contextmanager
from dataclasses import dataclass
from datetime import datetime, timezone
import hashlib
import importlib.util
import json
import msvcrt
import os
from pathlib import Path
import re
import subprocess
import sys
import time
from typing import Any, Callable
import zipfile

MOD = Path(__file__).resolve().parents[1]
DIST = (MOD / 'dist').resolve()
MAIN_DLL = MOD / 'bin' / 'Release' / 'netstandard2.1' / 'AutoMiner.dll'
RUN_ISOLATED = MOD / 'tests' / 'Live' / 'run_isolated.py'
LOCK_PATH = MOD / 'tests' / 'Live' / '.verify-deploy.lock'
CREATE_NO_WINDOW = getattr(subprocess, 'CREATE_NO_WINDOW', 0x08000000)
HEX64 = re.compile(r'^[0-9a-fA-F]{64}$')
SUMMARY_RE = re.compile(r'^SUMMARY PASS=(\d+) FAIL=(\d+)$')
EVIDENCE_RE = re.compile(r'Private AutoMiner evidence:\s*(\S[^\r\n]*)')
AM_ERROR_RE = re.compile(r'^\[(?:Error|Fatal)\s*:[^\]\r\n]*AutoMiner', re.M)
SPRITE_FALLBACK_MARKER = 'AutoMiner map native sprites partly unavailable'
MANAGERS = ('r2modman.exe', 'r2modmanplus.exe', 'thunderstoremodmanager.exe')
EVIDENCE_MARKER = 'Private AutoMiner evidence:'


def utc_now() -> str:
    return datetime.now(timezone.utc).isoformat()


def file_sha(path: Path) -> str:
    return hashlib.sha256(Path(path).read_bytes()).hexdigest()


@contextmanager
def exclusive_lock(path: Path):
    path.parent.mkdir(parents=True, exist_ok=True)
    with path.open('a+b') as handle:
        handle.seek(0, 2)
        if handle.tell() == 0:
            handle.write(b'\0')
            handle.flush()
        handle.seek(0)
        msvcrt.locking(handle.fileno(), msvcrt.LK_NBLCK, 1)
        try:
            yield
        finally:
            handle.seek(0)
            try:
                msvcrt.locking(handle.fileno(), msvcrt.LK_UNLCK, 1)
            except OSError:
                pass


def _load_module(name: str, path: Path):
    spec = importlib.util.spec_from_file_location(name, path)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


def get_r2():
    return _load_module('autominer_r2_vtd', MOD / 'tools' / 'Install-Test-R2.py')


def get_ad():
    # auto_deploy_after_exit itself loads Install-Test-R2 with its own cache of layout/lock.
    return _load_module('autominer_ad_vtd', MOD / 'tools' / 'auto_deploy_after_exit.py')


def default_process_names() -> set[str]:
    return {name.casefold() for name in get_r2().process_names()}


def run_isolated_subprocess(dll_sha: str, stdout_log: Path, timeout: float = 660.0) -> tuple[int, str]:
    """Invoke tests/Live/run_isolated.py with python.exe (it rejects pythonw.exe)."""
    python_exe = Path(sys.executable).resolve().with_name('python.exe')
    if not python_exe.is_file():
        raise RuntimeError(f'python.exe not found next to {sys.executable}; run_isolated.py requires python.exe')
    cmd = [str(python_exe), '-X', 'utf8', '-B', str(RUN_ISOLATED),
           '--confirm-single-launch', '--sha256', dll_sha]
    proc = subprocess.Popen(cmd, cwd=str(MOD), stdin=subprocess.DEVNULL,
                            stdout=subprocess.PIPE, stderr=subprocess.STDOUT,
                            text=True, encoding='utf-8', errors='replace',
                            creationflags=CREATE_NO_WINDOW)
    try:
        out_text, _ = proc.communicate(timeout=timeout)
    except subprocess.TimeoutExpired:
        # Kill ONLY the process tree of the runner we just spawned (our own isolated instance),
        # never a user-started DSPGAME (which run_isolated fences against anyway).
        taskkill = Path(os.environ.get('SystemRoot', r'C:\Windows')) / 'System32' / 'taskkill.exe'
        subprocess.run([str(taskkill), '/PID', str(proc.pid), '/T', '/F'],
                       creationflags=CREATE_NO_WINDOW, capture_output=True, timeout=20)
        proc.communicate(timeout=30)
        stdout_log.write_text(f'[verify_then_deploy_test] runner timed out after {timeout:.0f}s; '
                              f'killed only runner tree pid={proc.pid}\n', encoding='utf-8')
        return -1, ''
    stdout_log.write_text(out_text, encoding='utf-8')
    return proc.returncode, out_text


def default_close_manager(exe: str, log: Callable[[str], None]) -> None:
    """Normal exit request to r2modman (taskkill without /F sends WM_CLOSE), never /F."""
    taskkill = Path(os.environ.get('SystemRoot', r'C:\Windows')) / 'System32' / 'taskkill.exe'
    proc = subprocess.run([str(taskkill), '/IM', exe], creationflags=CREATE_NO_WINDOW,
                          capture_output=True, timeout=15)
    log(f'verify_then_deploy_test requested normal exit (no /F): {exe} rc={proc.returncode}')


@dataclass
class Deps:
    process_names: Callable[[], set[str]] = default_process_names
    run_isolated: Callable[[str, Path, float], tuple[int, str]] = run_isolated_subprocess
    get_r2: Callable[[], Any] = get_r2
    get_ad: Callable[[], Any] = get_ad
    close_manager: Callable[[str, Callable[[str], None]], None] = default_close_manager
    sleep: Callable[[float], None] = time.sleep
    monotonic: Callable[[], float] = time.monotonic


def validate_package(zip_path: Path, zip_sha256: str, dll_sha256: str | None = None,
                     main_dll: Path = MAIN_DLL) -> tuple[Path, str, str]:
    """Pin and cross-check dist ZIP, ZIP member AutoMiner.dll, and Release build DLL."""
    zp = Path(zip_path).resolve()
    if zp.parent != DIST or zp.suffix.lower() != '.zip' or not zp.is_file():
        raise ValueError(f'--zip 必须是 AutoMiner/dist 下已存在的 .zip 完整包：{zp}')
    if not isinstance(zip_sha256, str) or not HEX64.fullmatch(zip_sha256):
        raise ValueError('--zip-sha256 必须是 64 位十六进制字符串')
    zip_sha = zip_sha256.lower()
    if file_sha(zp) != zip_sha:
        raise ValueError('dist ZIP 实际 SHA-256 与 --zip-sha256 不一致（包在生成后被改动？）')
    with zipfile.ZipFile(zp) as zf:
        names = [n for n in zf.namelist() if n == 'AutoMiner.dll' or n.endswith('/AutoMiner.dll')]
        if len(names) != 1:
            raise ValueError(f'ZIP 内未找到唯一的 AutoMiner.dll：{names}')
        zip_dll_sha = hashlib.sha256(zf.read(names[0])).hexdigest()
    if dll_sha256 is None:
        dll_sha = zip_dll_sha
    else:
        if not isinstance(dll_sha256, str) or not HEX64.fullmatch(dll_sha256):
            raise ValueError('--dll-sha256 必须是 64 位十六进制字符串')
        dll_sha = dll_sha256.lower()
        if dll_sha != zip_dll_sha:
            raise ValueError(f'ZIP 内 AutoMiner.dll SHA-256 ({zip_dll_sha}) 与 --dll-sha256 ({dll_sha}) 不一致')
    main_path = Path(main_dll)
    if not main_path.is_file() or file_sha(main_path) != dll_sha:
        raise ValueError(f'bin/Release 主 DLL（{main_path}）与 ZIP 内 AutoMiner.dll 哈希不一致，请重新构建并打包')
    return zp, zip_sha, dll_sha


def verify_live_evidence(out_dir: Path, dll_sha256: str, min_pass: int = 32,
                         extra_forbidden: tuple[str, ...] | list[str] = ()) -> dict:
    """Read-only verification of one isolated run receipt/report/log triplet."""
    out_dir = Path(out_dir)
    problems: list[str] = []
    info: dict = {}
    summary = ''
    pass_n = 0
    fail_n = -1

    info_path = out_dir / 'run-info.json'
    report_path = out_dir / 'selftest.log'
    log_path = out_dir / 'LogOutput.log'
    for required in (info_path, report_path, log_path):
        if not required.is_file():
            problems.append(f'缺少必要文件 {required.name}')

    if info_path.is_file():
        try:
            info = json.loads(info_path.read_text(encoding='utf-8-sig'))
        except (OSError, ValueError) as exc:
            problems.append(f'run-info.json 解析失败：{exc}')
        if info:
            if info.get('state') != 'PASS' or info.get('errors'):
                problems.append(f"run-info state={info.get('state')} errors={info.get('errors')}")
            if info.get('exited_naturally') is not True or info.get('exit_code') != 0:
                problems.append(f"未自然退出 exit_code={info.get('exit_code')} exited_naturally={info.get('exited_naturally')}")
            main_sha = str(info.get('main_sha256') or '').lower()
            if not main_sha or main_sha != dll_sha256.lower():
                problems.append(f'main_sha256 不匹配：{main_sha or "(缺失)"} != {dll_sha256.lower()}')
            if info.get('private_probe_removed') is not True:
                problems.append('private_probe_removed 不为 true（隔离探针未清理）')
            if info.get('configs_unchanged') is not True:
                problems.append('configs_unchanged 不为 true（配置被改动）')
            saves = info.get('protected_saves')
            if not isinstance(saves, dict) or saves.get('unchanged') is not True:
                problems.append('protected_saves.unchanged 不为 true（受保护存档发生变化）')
            elif saves.get('roots_unchanged') is not True:
                problems.append('protected_saves.roots_unchanged 不为 true')

    if report_path.is_file():
        raw_report = report_path.read_bytes()
        if info.get('report_sha256') and hashlib.sha256(raw_report).hexdigest() != info.get('report_sha256'):
            problems.append('selftest.log 与 run-info.json 记录的 report_sha256 不一致')
        text = raw_report.decode('utf-8-sig', errors='replace')
        lines = [ln for ln in text.replace('\r\n', '\n').split('\n') if ln.strip()]
        summary = lines[-1].strip() if lines else ''
        m = SUMMARY_RE.fullmatch(summary)
        if not m:
            problems.append(f'末行不是 SUMMARY：{summary!r}')
        else:
            pass_n, fail_n = int(m.group(1)), int(m.group(2))
            if fail_n != 0 or pass_n < min_pass or pass_n <= 0:
                problems.append(f'SUMMARY 未达门槛（要求 PASS>={min_pass} 且 FAIL=0）：{summary}')
        fail_lines = [ln for ln in lines if ln.startswith('FAIL ') or ln == 'FAIL']
        if fail_lines:
            problems.append(f'存在 FAIL 行：{fail_lines[:3]}')
        pass_lines = sum(1 for ln in lines if ln.startswith('PASS '))
        if m and pass_lines != pass_n:
            problems.append(f'PASS 逐行计数 {pass_lines} 与 SUMMARY PASS={pass_n} 不一致')

    if log_path.is_file():
        bep_log = log_path.read_text(encoding='utf-8-sig', errors='replace')
        if AM_ERROR_RE.search(bep_log):
            problems.append('LogOutput.log 出现 AutoMiner Error/Fatal 日志')
        markers = [SPRITE_FALLBACK_MARKER, *extra_forbidden]
        for marker in markers:
            if marker and marker in bep_log:
                problems.append(f'LogOutput.log 出现禁止标记：{marker}')

    return {
        'ok': not problems,
        'problems': problems,
        'summary': summary,
        'pass': pass_n,
        'fail': fail_n,
        'request': out_dir.name,
        'out_dir': str(out_dir),
    }


def _clear_identical_pending(ad: Any, zip_path: Path, zip_sha: str) -> str:
    """Must be called while holding ad.locked(). Returns '' or an abort reason."""
    pending = Path(ad.PENDING)
    if not pending.exists():
        return ''
    try:
        data = json.loads(pending.read_text(encoding='ascii'))
    except (OSError, ValueError) as exc:
        return f'pending-test.json 存在但无法解析，拒绝覆盖（{exc}）'
    same = data.get('name') == zip_path.name and str(data.get('sha256', '')).lower() == zip_sha
    if not same:
        return f'已有其它包的 TEST 自动导入排队（{data.get("name")}），拒绝覆盖其 pending-test.json'
    # Identical package already queued: remove PENDING under lock so its background watcher
    # (which re-reads current(uid) inside ad.locked()) exits instead of double-importing.
    pending.unlink()
    return ''


def execute(opts: argparse.Namespace, deps: Deps) -> int:
    state_dir = Path(opts.state_dir)
    state_dir.mkdir(parents=True, exist_ok=True)
    status_path = state_dir / 'status.json'
    state: dict[str, Any] = {}

    def write_status(**fields):
        state.update(fields)
        state['updated_at'] = utc_now()
        tmp = status_path.with_suffix('.json.tmp')
        tmp.write_text(json.dumps(state, ensure_ascii=False, indent=2), encoding='utf-8')
        os.replace(tmp, status_path)

    main_dll = Path(getattr(opts, 'main_dll', None) or MAIN_DLL)
    zip_path: Path | None = None
    zip_sha = ''
    dll_sha = ''
    try:
        try:
            zip_path, zip_sha, dll_sha = validate_package(opts.zip, opts.zip_sha256, opts.dll_sha256, main_dll)
        except ValueError as exc:
            write_status(stage='aborted', ok=False, exit_code=2, error=str(exc))
            print(f'PARAM ERROR: {exc}', file=sys.stderr, flush=True)
            return 2

        write_status(stage='waiting_game_exit', ok=False, pid=os.getpid(), mode=opts.mode,
                     zip=str(zip_path), zip_sha256=zip_sha, dll_sha256=dll_sha,
                     min_pass=opts.min_pass, no_deploy=opts.no_deploy, error=None)
        deadline = deps.monotonic() + opts.max_wait_minutes * 60.0
        quiet = 0
        while True:
            names = {n.casefold() for n in deps.process_names()}
            if 'dspgame.exe' in names:
                quiet = 0
                if opts.mode == 'now':
                    write_status(stage='aborted', error='dspgame.exe 仍在运行（--mode now 不等待也不关闭游戏）')
                    return 4
            else:
                quiet += 1
                if quiet >= 3:
                    break
            if deps.monotonic() > deadline:
                write_status(stage='aborted', error='等待 dspgame.exe 自然退出超时；未自测也未导入')
                return 4
            deps.sleep(2.0)

        # Re-check pins after waiting: never test or deploy binaries replaced mid-wait.
        try:
            validate_package(zip_path, zip_sha, dll_sha, main_dll)
        except ValueError as exc:
            write_status(stage='aborted', error=f'等待期间二进制发生变化，拒绝继续：{exc}')
            return 4

        write_status(stage='live_test')
        started = deps.monotonic()
        rc, out_text = deps.run_isolated(dll_sha, state_dir / 'live-run.log', 660.0)
        live_seconds = round(deps.monotonic() - started, 3)
        matches = EVIDENCE_RE.findall(out_text or '')
        if not matches:
            write_status(stage='live_failed', live_ok=False, deploy_ok=False,
                         error=f'隔离运行器输出缺少 {EVIDENCE_MARKER}（rc={rc}）', live_seconds=live_seconds)
            print(f'LIVE FAILED: no evidence directory in runner output (rc={rc})', flush=True)
            return 1
        out_dir = Path(matches[-1].strip())
        res = verify_live_evidence(out_dir, dll_sha, opts.min_pass, opts.require_no_warn)
        write_status(request=res['request'], out_dir=res['out_dir'], summary=res['summary'],
                     pass_count=res['pass'], live_seconds=live_seconds,
                     live_problems=res['problems'], live_ok=bool(res['ok'] and rc == 0),
                     runner_rc=rc)
        if rc != 0 or not res['ok']:
            write_status(stage='live_failed', live_ok=False, deploy_ok=False)
            print(f"LIVE FAILED: {res['summary']} problems={res['problems']} rc={rc}", flush=True)
            return 1

        if opts.no_deploy:
            write_status(stage='done', live_ok=True, deploy_ok=False, deploy_skipped=True, ok=True)
            print(f"LIVE PASS ONLY (--no-deploy): {res['request']} {res['summary']}", flush=True)
            return 0

        write_status(stage='deploy')
        r2 = deps.get_r2()
        ad = deps.get_ad()
        layout = ad.layout()
        next_close = 0.0
        close_deadline = deps.monotonic() + 180.0
        with ad.locked():
            while True:
                names = {n.casefold() for n in deps.process_names()}
                if 'dspgame.exe' in names:
                    write_status(stage='aborted', deploy_ok=False,
                                 error='隔离自测 PASS 后用户又启动了 DSPGAME；跳过 TEST 导入')
                    return 5
                managers = sorted(names.intersection(MANAGERS))
                if managers:
                    now = deps.monotonic()
                    if now >= next_close:
                        for exe in managers:
                            deps.close_manager(exe, ad.log)
                        next_close = now + 30.0
                    if now > close_deadline:
                        write_status(stage='aborted', deploy_ok=False,
                                     error='r2modman 正常退出请求后仍未退出，跳过 TEST 导入')
                        return 5
                    deps.sleep(2.0)
                    continue
                break

            reason = _clear_identical_pending(ad, zip_path, zip_sha)
            if reason:
                write_status(stage='aborted', deploy_ok=False, error=reason)
                print(f'DEPLOY SKIPPED: {reason}', file=sys.stderr, flush=True)
                return 5

            report = r2.run(zip_path, zip_sha, layout, 'apply')
            verified = r2.run(zip_path, zip_sha, layout, 'verify')
            installed_dll = str(verified.get('files_sha256', {}).get('AutoMiner.dll', '')).lower()
            if not (verified.get('all_files_match_zip') is True
                    and verified.get('result') == 'verified'
                    and installed_dll == dll_sha):
                write_status(stage='deploy_failed', deploy_ok=False,
                             error=f'导入后 verify 未通过：result={verified.get("result")} dll={installed_dll}')
                return 6
            ad.log('verified ' + json.dumps(report, ensure_ascii=False))

        write_status(stage='done', ok=True, live_ok=True, deploy_ok=True, deploy_report=report)
        print(f"VERIFY_THEN_DEPLOY DONE {res['request']} {res['summary']} "
              f"backup={report.get('backup_transaction')}", flush=True)
        return 0
    except Exception as exc:  # Never leave an unhandled exception popup / ambiguous exit.
        write_status(stage='error', ok=False, deploy_ok=False,
                     error=f'{type(exc).__name__}: {exc}')
        print(f'ERROR: {type(exc).__name__}: {exc}', file=sys.stderr, flush=True)
        return 1


def positive_int(raw: str) -> int:
    value = int(raw)
    if value <= 0:
        raise argparse.ArgumentTypeError('必须是正整数')
    return value


def build_parser() -> argparse.ArgumentParser:
    parser = argparse.ArgumentParser(
        description='先跑 AutoMiner 隔离实机自测，全绿后才导入 R2 TEST（替代无自测门禁的 package.py --test）')
    parser.add_argument('--zip', type=Path, required=True, help='AutoMiner/dist 下的完整 ZIP 路径')
    parser.add_argument('--zip-sha256', required=True, help='package.py 打印的 ZIP 64 位 SHA-256')
    parser.add_argument('--dll-sha256', default=None, help='主 DLL 64 位 SHA-256（缺省取 ZIP 内 AutoMiner.dll 哈希）')
    parser.add_argument('--mode', choices=('wait', 'now'), default='wait',
                        help='wait=静默等待用户游戏自然退出（默认，绝不结束游戏）；now=有游戏在跑立即退出 4')
    parser.add_argument('--max-wait-minutes', type=float, default=720.0, help='--mode wait 最长等待分钟数（默认 720）')
    parser.add_argument('--min-pass', type=positive_int, default=32, help='隔离自测最少 PASS 断言数（默认 32）')
    parser.add_argument('--no-deploy', action='store_true', help='只跑隔离自测与证据核验，不导入 R2 TEST')
    parser.add_argument('--state-dir', type=Path, default=None,
                        help='本次回执目录（默认 tests/Live/deploy-runs/<时间戳>/，互不覆盖）')
    parser.add_argument('--require-no-warn', action='append', default=[],
                        help='额外禁止出现在隔离 LogOutput.log 中的子串（可重复；默认已禁原生精灵回退告警）')
    parser.add_argument('--main-dll', type=Path, default=None, help=argparse.SUPPRESS)
    return parser


def main(argv: list[str] | None = None) -> int:
    parser = build_parser()
    opts = parser.parse_args(argv)
    if opts.state_dir is None:
        stamp = datetime.now().strftime('%Y%m%d-%H%M%S')
        opts.state_dir = MOD / 'tests' / 'Live' / 'deploy-runs' / stamp
    try:
        with exclusive_lock(LOCK_PATH):
            return execute(opts, Deps())
    except OSError as exc:
        print(f'已有另一个 verify_then_deploy_test 实例持有锁，退出（{exc}）', file=sys.stderr, flush=True)
        return 3


if __name__ == '__main__':
    raise SystemExit(main())

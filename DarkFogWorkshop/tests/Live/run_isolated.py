"""One private DarkFogWorkshop combat run. Never builds, installs to R2, loads a save or retries.

After reviewing and building both DLLs, notify the user and wait as required by AGENTS.
Run with python -B -X utf8 run_isolated.py --confirm-single-launch --sha256 <main DLL SHA-256>.
Uses the same low-MIC fence and private copy layout as BpToolOpt's live probe on this host.
"""
from __future__ import annotations

import argparse
import ctypes as C
import hashlib
import importlib.util
import os
from pathlib import Path
import re
import shutil
import struct
import subprocess
import sys
import time
from types import SimpleNamespace
import uuid

HERE = Path(__file__).resolve().parent
MOD = HERE.parents[1]
FENCE = MOD.parent / 'SorterReverser/tools/run-isolated-test.py'
ROOT = Path(r'X:\DarkFogWorkshop-Isolated')
BUILD = Path('bin/Release/netstandard2.1')
MAIN, PROBE = MOD / BUILD / 'DarkFogWorkshop.dll', HERE / BUILD / 'DarkFogWorkshop.Live.dll'
MODE = 'low-mic'
SHOTS = ('empty-help', 'picker-darkfog', 'confirm-zh', 'enabled-zh', 'prices-zh', 'enabled-en', 'disabled-zh',
         'batch-zh', 'capacity-zh', 'inbound-zh')
OPTIONS = (b'<Options><CurrentVersion><VersionNumber>6</VersionNumber></CurrentVersion>'
           b'<Video><ResolutionWidth>1600</ResolutionWidth><ResolutionHeight>900</ResolutionHeight>'
           b'<DisplayMode>3</DisplayMode></Video><Audio><GameMainVolume>0</GameMainVolume>'
           b'<MusicVolume>0</MusicVolume><DFAttackAlertVolume>0</DFAttackAlertVolume>'
           b'<BackgroundMute>1</BackgroundMute></Audio><Gameplay><AutosavingInterval>0</AutosavingInterval>'
           b'<BackgroundPause>0</BackgroundPause></Gameplay><Miscellaneous><Language>2052</Language>'
           b'<AdvisorTips>0</AdvisorTips><OpeningCinematic>0</OpeningCinematic></Miscellaneous></Options>')


def load_fence():
    spec = importlib.util.spec_from_file_location('dsp_isolated_fence', FENCE)
    h = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(h)
    # Only this private module instance: keep its failure-only event query silent.
    h.subprocess = SimpleNamespace(run=lambda *a, **kw: subprocess.run(*a, **kw, creationflags=subprocess.CREATE_NO_WINDOW))
    return h


def quiet_win(h):
    class QuietWin(h.Win):
        # Same restricted launch as the shared implementation. Use no console for
        # the two inert preflights; ask Unity for a non-activating *rendering* window.
        def suspended_child(self, token, exe, cwd, argv, env):
            si, child = h.STARTUPINFO(), h.PROCESS_INFORMATION()
            si.cb, si.lpDesktop = C.sizeof(si), r'winsta0\default'
            si.dwFlags = 1  # STARTF_USESHOWWINDOW
            si.wShowWindow = 4 if exe.name == h.GAME_EXE else 0  # SW_SHOWNOACTIVATE / SW_HIDE
            cmd = C.create_unicode_buffer(subprocess.list2cmdline(argv))
            block = C.create_unicode_buffer('\0'.join(f'{k}={v}' for k, v in sorted(env.items(), key=lambda p: p[0].upper())) + '\0\0')
            flags = 4 | 0x200 | 0x400 | subprocess.CREATE_NO_WINDOW
            h.callcheck(self.CreateProcessAsUserW(token, str(exe), cmd, None, None, False, flags, block,
                                                str(cwd), C.byref(si), C.byref(child)), 'CreateProcessAsUserW')
            return child
    return QuietWin()


def snapshot(h, win, game, test):
    inventory = h.save_inventory(win, game)
    configs = [game / 'Configs/path.txt', test / 'mods.yml']
    for base in h.document_roots(win, game):
        configs.extend(base / h.GAME_NAME / name for name in ('options.xml', 'options.dso'))
    # Include the user's TEST configuration tree, not just the candidate's cfg.
    configs.extend(h.all_files(test / 'BepInEx/config'))
    inventory['config'] = {str(p): h.sha(p) if p.is_file() else None for p in configs}
    return inventory


def prepare(h, win, run, game, test, sid, rec):
    for directory in run.writable_dirs:
        directory.mkdir()
        win.grant(directory, sid)
    save = run.docs / h.GAME_NAME / 'Save'
    save.mkdir(parents=True)
    h.exclusive_bytes(save.parent / 'options.xml', OPTIONS)
    for name in ('Roaming', 'Local'):
        (run.temp / 'AppData' / name).mkdir(parents=True)
    run.main = run.bep / 'plugins/TTenYX-DarkFogWorkshop' / MAIN.name
    run.selftest = run.bep / 'plugins/DarkFogWorkshop.Live' / PROBE.name
    plan = h.copy_plan(game, test, (MAIN, PROBE))
    del plan[h.MAIN_REL], plan[h.SELF_REL]
    # DSPCore 0.3.0 rebuilds UIItemPicker in a Priority.Last postfix; keep the
    # real framework in the private profile so the picker regression is exercised.
    if os.environ.get('DFW_LIVE_SKIP_DSPCORE') != '1':
        for base, target in ((test / 'BepInEx/plugins/DSPModding-DSPCore', run.bep / 'plugins/DSPModding-DSPCore'),
                             (test / 'BepInEx/patchers/DSPModding-DSPCore', run.bep / 'patchers/DSPModding-DSPCore')):
            if base.is_dir():
                for item in h.all_files(base):
                    plan[(target / item.relative_to(base)).relative_to(run.root).as_posix()] = item
    for dst, src in ((run.main, MAIN), (run.selftest, PROBE)):
        plan[dst.relative_to(run.root).as_posix()] = src
    h.need(shutil.disk_usage(ROOT).free > sum(f.stat().st_size for f in plan.values()) + 1024**3, 'Insufficient disk space')
    files = {}
    for rel, src in plan.items():
        dst = run.root / rel
        dst.parent.mkdir(parents=True, exist_ok=True)
        files[rel] = h.copy_bytes(src, dst)
    for dst, raw in ((run.game / 'Configs/path.txt', run.path_config()), (run.game / 'doorstop_config.ini', run.doorstop_config())):
        dst.parent.mkdir(exist_ok=True)
        h.exclusive_bytes(dst, raw)
        files[dst.relative_to(run.root).as_posix()] = hashlib.sha256(raw).hexdigest()
    h.need(h.sha(run.main) == rec['main_sha256'] and h.sha(run.selftest) == rec['self_sha256'], 'Build changed during copy')
    h.need(all(files['game/' + key] == val for key, val in h.PINNED.items()), 'Private game hash mismatch')
    rec.update(save_folder=str(save), options_sha256=h.sha(save.parent / 'options.xml'), write_sid=sid)
    h.new_json(run.prepared, dict(rec, files=files))
    env = {k: v for k, v in os.environ.items() if not k.upper().startswith(('STEAM', 'DOORSTOP', 'BEPINEX', 'DFW_LIVE_'))}
    env.update(TEMP=str(run.temp), TMP=str(run.temp), APPDATA=str(run.temp / 'AppData/Roaming'),
               LOCALAPPDATA=str(run.temp / 'AppData/Local'), DFW_LIVE_RUN=run.request,
               DFW_LIVE_MAIN=rec['main_sha256'], DFW_LIVE_PROBE=rec['self_sha256'], DFW_LIVE_GAME=h.PINNED[h.MANAGED])
    return env


def launch(h, win, run, token, env, sid, rec):
    argv = [str(run.exe), '--doorstop-enable', 'true', '--doorstop-target', str(run.preloader),
            '-screen-fullscreen', '0', '-screen-width', '1600', '-screen-height', '900', '-logFile', str(run.playerlog)]
    rec.update(attempt_utc=h.utc(), argv=argv)
    win.no_game()
    child = win.suspended_child(token, run.exe, run.game, argv, env)
    resumed = False
    try:
        h.verify_suspended(win, child, run.exe, sid, MODE)
        rec.update(spawned=True, pid=child.dwProcessId, image=win.image(child.hProcess),
                   started_filetime=win.start_ticks(child.hProcess))
        h.no_reroute(win, child)
        h.new_json(run.claim, rec)
        h.exclusive_bytes(run.root / 'RUN_TESTS', f'{run.request}:{child.dwProcessId}'.encode('ascii'))
        h.set_json(run.receipt, rec)
        resumed = True
        h.need(win.ResumeThread(child.hThread) == 1, 'Private process did not resume')
        end = time.monotonic() + 235
        while win.WaitForSingleObject(child.hProcess, 500) == 0x102:
            h.no_reroute(win, child)
            h.inspect_player_log(win, run)
            if not rec.get('private_modules'):
                rec['private_modules'] = h.match_modules(win, run, child, rec)
            h.need(time.monotonic() < end, 'Private instance timed out; no retry')
        rec['exit_code'] = win.child_exit(child.hProcess)
        rec['exited_naturally'] = True
        h.need(rec['exit_code'] == 0, f'Abnormal exit {rec["exit_code"]}; stop here')
        h.no_reroute(win, child)
        h.need(rec.get('private_modules') and h.has_private_mono_path(run, h.inspect_player_log(win, run)),
               'Missing private runtime / Mono module evidence')
    finally:
        try:
            if win.child_exit(child.hProcess) is None:
                if not resumed:
                    win.TerminateProcess(child.hProcess, 2)  # own never-started suspended child only
                    win.WaitForSingleObject(child.hProcess, 5000)
                else:
                    h.owned_identity(win, run, child, rec)
                    rec['close_requested'] = True
                    win.close_unity_window(child)  # single matching UnityWndClass only
                    win.WaitForSingleObject(child.hProcess, 20000)
        finally:
            rec['exit_code'] = win.child_exit(child.hProcess)
            win.CloseHandle(child.hThread)
            win.CloseHandle(child.hProcess)


def verify(h, run, rec):
    report = run.evidence / 'selftest.log'
    lines = report.read_text(encoding='utf-8-sig').splitlines()
    state = (run.evidence / 'state.txt').read_text(encoding='utf-8-sig').splitlines()
    h.need(state == ['request=' + run.request, 'state=PASS'], 'Missing matching PASS state')
    labels = [line.split()[1] for line in lines if line.startswith('PASS ')]
    expected = ['isolation', 'world', 'empty-help', 'tooltip-style', 'native-frame', 'picker-darkfog',
                'achievement-filter', 'confirm-zh', 'cancel', 'stale-confirm',
                'enabled-zh', 'prices-zh', 'enabled-en', 'live-refill', 'disabled-zh',
                'batch-zh', 'capacity-zh', 'inbound-zh', 'unsaved']
    h.need(labels == expected and not any(s.startswith('FAIL ') for s in lines)
           and lines[-3:] == ['outcome=PASS', f'live_pass={len(expected)}', f'SUMMARY PASS={len(expected)} FAIL=0'],
           'Probe checks failed or incomplete')
    fields = dict(line.split('=', 1) for line in lines if '=' in line and ' ' not in line.split('=', 1)[0])
    for key in ('pid', 'request', 'main_sha256', 'self_sha256'):
        h.need(fields.get(key) == str(rec[key]), f'Probe receipt mismatch: {key}')
    h.need(fields['build'] == h.GAME_BUILD and 'Assembly-CSharp SHA256=' + h.PINNED[h.MANAGED] in lines and
           h.same(fields['save_folder'], rec['save_folder']), 'Wrong game or save root in probe')
    stamp = fields['main_build']
    log = run.beplog.read_text(encoding='utf-8-sig', errors='replace')
    player_log = run.playerlog.read_text(encoding='utf-8-sig', errors='replace')
    completed = f'DarkFogWorkshop.Live request={run.request} pid={rec["pid"]} outcome=PASS'
    h.need(re.fullmatch('[0-9a-f]{8}', stamp) and log.count('DarkFogWorkshop v1.1.8 ready; build=' + stamp) == 1 and
           completed in log + '\n' + player_log,
           'Missing matching build or completion log')
    h.need(not re.search(r'Crash!!!|\[Workshop UI\]|\b\w+Exception\b|\[Error\s*:\s*DarkFogWorkshop', log + '\n' + player_log),
           'Runtime errors in private logs; inspect evidence before any further test')
    h.need(not any(p.suffix.lower() in ('.dsv', '.moddsv') for p in h.all_files(Path(rec['save_folder']))), 'Fixture persisted')
    rec.update(main_build=stamp, report_sha256=h.sha(report), shots={})
    for shot in SHOTS:
        file = run.evidence / (shot + '.png')
        with file.open('rb') as f:
            header = f.read(24)
            f.seek(-12, 2)
            trailer = f.read(12)
        w, height = struct.unpack('>II', header[16:24])
        row = next(s for s in lines if s.startswith('PASS ' + shot + ' ::'))
        h.need(header.startswith(b'\x89PNG\r\n\x1a\n') and trailer[4:8] == b'IEND' and file.stat().st_size >= 10240 and
               (w, height) == (1600, 900) and re.search(rf'screen={w}x{height}(?:\s|$)', row),
               f'Incomplete full-screen evidence: {shot}')
        rec['shots'][shot] = h.sha(file)
    h.need(h.sha(MAIN) == h.sha(run.main) == rec['main_sha256'] and h.sha(PROBE) == h.sha(run.selftest) == rec['self_sha256'],
           'Candidate or probe changed during live test')


def collect(h, win, run, out, rec, game, test, before):
    if before is not None:
        after = snapshot(h, win, game, test)
        h.new_json(out / 'protected-after.json', after)
        rec['protected_saves'] = h.compare_save_inventory(before, after)
        rec['configs_unchanged'] = before['config'] == after['config']
    if not rec.get('spawned') or rec.get('exit_code') is not None:
        for path, digest in ((run.main, rec['main_sha256']), (run.selftest, rec['self_sha256']),
                             (run.root / 'RUN_TESTS', hashlib.sha256(f'{run.request}:{rec.get("pid")}'.encode('ascii')).hexdigest())):
            if not path.exists() and not rec.get('spawned'):
                continue
            h.under_root(path, run.root)
            h.regular(path, single_link=True)
            h.need(h.sha(path) == digest, f'Changed private file; not deleting {path}')
            path.unlink()
        rec['private_plugins_removed'] = True
    if rec.get('spawned'):
        h.need(rec.get('protected_saves', {}).get('unchanged') and rec.get('configs_unchanged') and rec.get('private_plugins_removed'),
               'Missing cleanup or protected save/config evidence')


def run_once(h, win, expected):
    game = Path(h.DEFAULT_GAME)
    test = h.disk_path(Path(os.environ['APPDATA']) / 'r2modmanPlus-local/DysonSphereProgram/profiles/TEST')
    win.no_game()
    win.fixed_ntfs(ROOT)
    h.no_reparse_ancestors(ROOT)
    for folder in (game, test, MOD, *h.document_roots(win, game)):
        h.need(h.disjoint(ROOT.resolve(), folder.resolve()), 'Private workspace overlaps a protected source')
    for path in (MAIN, PROBE):
        h.no_reparse_ancestors(path)
        h.regular(path)
    h.need(h.sha(MAIN) == expected, 'Main DLL differs from the requested build')
    ROOT.mkdir(exist_ok=True)
    h.regular(ROOT, directory=True)
    run = h.Run(ROOT, uuid.uuid4().hex)
    run.root.mkdir()
    out = HERE / 'out' / run.request
    out.parent.mkdir(exist_ok=True)
    h.no_reparse_ancestors(out)
    out.mkdir()
    print(f'Private DarkFogWorkshop evidence: {out}', flush=True)
    rec = dict(state='UNVERIFIED', request=run.request, private_root=str(run.root), spawned=False,
               isolation_mode=MODE, main_sha256=expected, self_sha256=h.sha(PROBE), fence_sha256=h.sha(FENCE))
    sid, before = h.random_sid(), None
    errors = []
    try:
        rec['preflight'] = h.preflight(win, game, test, sid, MODE)
        env = prepare(h, win, run, game, test, sid, rec)
        with win.token(sid, MODE) as token:
            rec['protection'] = h.prove_denials(win, token, game, test)
            h.prove_private_writes(win, token, run)
            rec['graphics_preflight'] = h.gui_preflight(win, token, sid, run.game, run.temp, env, MODE)
            before = snapshot(h, win, game, test)
            h.new_json(out / 'protected-before.json', before)
            h.need(win.steam() == rec['preflight']['steam'], 'Steam changed during preflight')
            h.cloud_evidence(rec['preflight']['steam'])
            launch(h, win, run, token, env, sid, rec)
        verify(h, run, rec)
    except (Exception, KeyboardInterrupt) as exc:
        errors.append(f'{type(exc).__name__}: {exc}')
        if rec['spawned']:
            try:
                # One bounded event query on failure, never a console on each poll.
                h.archive_events(win, run, rec)
            except Exception as event_error:
                errors.append(f'event archive: {event_error}')
    finally:
        for src in (run.beplog, run.playerlog, run.claim, run.evidence / 'state.txt', run.evidence / 'selftest.log',
                    run.evidence / 'windows-events.txt', *(run.evidence / (shot + '.png') for shot in SHOTS)):
            if src.is_file():
                try:
                    h.under_root(src, run.root)
                    h.regular(src, single_link=True)
                    h.copy_bytes(src, out / src.name)
                except Exception as copy_error:
                    errors.append(f'evidence: {copy_error}')
        try:
            collect(h, win, run, out, rec, game, test, before)
        except Exception as cleanup_error:
            errors.append(f'cleanup: {cleanup_error}')
        rec.update(state='BLOCKED' if errors else 'PASS', errors=errors, finished_utc=h.utc())
        h.set_json(run.receipt, rec)
        h.new_json(out / 'run-info.json', rec)
    print(rec['state'], run.request, *errors, sep='\n', flush=True)
    return 2 if errors else 0


def main():
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument('--confirm-single-launch', action='store_true', required=True)
    p.add_argument('--sha256', required=True, type=str.lower)
    args = p.parse_args()
    if not re.fullmatch(r'[0-9a-f]{64}', args.sha256):
        p.error('expected a reviewed main DLL SHA-256')
    if os.name != 'nt' or sys.version_info < (3, 11) or Path(sys.executable).name.lower() != 'python.exe':
        p.error('run with Windows python.exe 3.11+ under a no-window host')
    try:
        h = load_fence()
        win = quiet_win(h)
        with win.mutex():
            return run_once(h, win, args.sha256)
    except (Exception, KeyboardInterrupt) as exc:
        print('BLOCKED:', type(exc).__name__, str(exc), flush=True)
        return 2


if __name__ == '__main__':
    raise SystemExit(main())

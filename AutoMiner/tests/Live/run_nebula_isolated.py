"""One private Nebula multiplayer live run for AutoMiner.

Copies the game twice (dedicated server + client) into X:\\AutoMiner-Isolated,
writes private documents/profiles and launches only its own processes.
No r2modman profile or user save is touched; protected save/config inventories
are compared before and after. One request = one server + one client launch.
"""
from __future__ import annotations

import argparse
import hashlib
import importlib.util
import os
from pathlib import Path
import re
import shutil
import subprocess
import sys
import time
import uuid

HERE = Path(__file__).resolve().parent
MOD = HERE.parents[1]
FENCE = MOD.parent / 'SorterReverser/tools/run-isolated-test.py'
ROOT = Path(r'X:\AutoMiner-Isolated')
TEMPLATE = MOD.parents[2] / '.work/nebula-live/modprofile'
PORT = 18469
MAIN = MOD / 'bin/Release/netstandard2.1/AutoMiner.dll'
PROBE = HERE / 'NebulaProbe/bin/Release/netstandard2.1/AutoMiner.NebulaProbe.dll'
MAIN_REL = 'AutoMiner'
PROBE_REL = 'AutoMiner.NebulaProbe'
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
    return h


def sha(path):
    with Path(path).open('rb') as f:
        return hashlib.file_digest(f, 'sha256').hexdigest()


def snapshot(h, win, game, test):
    inventory = h.save_inventory(win, game)
    configs = [game / 'Configs/path.txt', test / 'mods.yml']
    for base in h.document_roots(win, game):
        configs.extend(base / h.GAME_NAME / name for name in ('options.xml', 'options.dso'))
    configs.extend(h.all_files(test / 'BepInEx/config'))
    inventory['config'] = {str(p): h.sha(p) if p.is_file() else None for p in configs}
    return inventory


def copy_profile(h, run, template, client):
    bep = run['bep']
    for tree in ('plugins', 'patchers', 'config'):
        src_root = template / 'BepInEx' / tree
        for item in h.all_files(src_root):
            rel = item.relative_to(src_root).as_posix()
            # Drop the template's old log/state and unrelated configs.
            if tree == 'config' and item.name != 'BepInEx.cfg':
                continue
            dst = bep / tree / rel
            dst.parent.mkdir(parents=True, exist_ok=True)
            h.copy_bytes(item, dst)
    # Minimal Nebula config: local loopback, no relay/UPnP/Discord, private port.
    cfg = (template / 'BepInEx/config/nebula.cfg').read_text(encoding='utf-8-sig')
    settings = {
        'Nickname': 'ProbeServer' if not client else 'ProbeClient',
        'HostPort': str(PORT),
        'ServerPassword': '',
        'LastClientPassword': '',
        'UseRelayServer': 'false',
        'EnableUPnpOrPmpSupport': 'false',
        'EnableNgrok': 'false',
        'EnableDiscordRPC': 'false',
        'RememberLastIP': 'true',
        'LastIP': f'127.0.0.1:{PORT}',
        'SyncSoil': 'false',
        'EnableAchievement': 'false',
    }
    for key, value in settings.items():
        cfg = re.sub(rf'(?m)^{re.escape(key)}\s*=.*$', f'{key} = {value}', cfg)
    h.exclusive_bytes(bep / 'config/nebula.cfg', cfg.encode('utf-8'))
    if client:
        for kind, source in ((MAIN_REL, MAIN), (PROBE_REL, PROBE)):
            dst = bep / 'plugins' / kind / source.name
            dst.parent.mkdir(parents=True, exist_ok=True)
            h.copy_bytes(source, dst)
        marker = bep / 'plugins' / PROBE_REL / 'RUN_TESTS'
        h.exclusive_bytes(marker, f'ip=127.0.0.1\nport={PORT}\n'.encode('ascii'))
    return bep


def prepare_run(h, win, root, template, client, sid):
    root.mkdir(parents=True)
    game = Path(h.DEFAULT_GAME)
    prof = root / 'TEST'
    bep = prof / 'BepInEx'
    docs = root / 'documents'
    temp = root / 'temp'
    evidence = root / 'evidence'
    for path in (root, prof, docs, temp, evidence):
        path.mkdir(exist_ok=True) if path != root else None
    # Copy the minimum runtime once per instance.
    plan = h.copy_plan(game, template, (MAIN, PROBE))
    del plan[h.MAIN_REL]
    del plan[h.SELF_REL]
    print(f'copying {len(plan)} files to {root} ...', flush=True)
    for rel, source in plan.items():
        dest = root / rel
        dest.parent.mkdir(parents=True, exist_ok=True)
        h.copy_bytes(source, dest)
    # Freeze the expected game hashes just like the single-player fence.
    for rel, expected in h.PINNED.items():
        h.need(h.sha(root / 'game' / rel) == expected, f'pinned {rel} mismatch')
    for tree in ('DSPGAME_Data', 'MonoBleedingEdge', 'Locale', 'Updates', 'Icarus', 'Verta', 'Wiki', 'Configs'):
        if (root / 'game' / tree).exists() and not (root / 'game' / tree).is_dir():
            raise RuntimeError(f'bad game tree {tree}')
    copy_profile(h, { 'bep': bep, 'root': root }, template, client)
    (prof / 'mods.yml').write_text('mods: []\n', encoding='utf-8')
    (root / 'game/Configs').mkdir(parents=True, exist_ok=True)
    h.exclusive_bytes(root / 'game/Configs/path.txt', (docs.as_posix() + '/').encode('ascii'))
    ini = (b'[UnityDoorstop]\r\nenabled=true\r\ntargetAssembly=BepInEx\\core\\BepInEx.Preloader.dll\r\n'
           b'redirectOutputLog=false\r\nignoreDisableSwitch=false\r\ndllSearchPathOverride=\r\n')
    h.exclusive_bytes(root / 'game/doorstop_config.ini', ini)
    (temp / 'AppData/Roaming').mkdir(parents=True)
    (temp / 'AppData/Local').mkdir(parents=True)
    save = docs / h.GAME_NAME / 'Save'
    save.mkdir(parents=True)
    h.exclusive_bytes(docs / h.GAME_NAME / 'options.xml', OPTIONS)
    exe = root / 'game/DSPGAME.exe'
    preloader = bep / 'core/BepInEx.Preloader.dll'
    argv_common = [str(exe), '--doorstop-enable', 'true', '--doorstop-target', str(preloader)]
    if client:
        argv = argv_common + ['-screen-fullscreen', '0', '-screen-width', '1600', '-screen-height', '900',
                              '-logFile', str(evidence / 'Player.log')]
    else:
        # Star count must be inside the vanilla UI slider range (the prefab's
        # minimum is above 20; default 64 is always valid). With an out-of-range
        # value UIGalaxySelect.UpdateUIDisplay assigns it to the slider, whose
        # onValueChanged re-enters SetStarmapGalaxy and Free()s the GalaxyData
        # being iterated, ending in a NullReferenceException.
        argv = argv_common + ['-nebula-server', '-batchmode', '-newgame', '1234567', '64', '1',
                              '-logFile', str(evidence / 'Player.log')]
    env = {k: v for k, v in os.environ.items() if not k.upper().startswith(('STEAM', 'DOORSTOP', 'BEPINEX', 'AUTOMINER_'))}
    env.update(TEMP=str(temp), TMP=str(temp), APPDATA=str(temp / 'AppData/Roaming'),
               LOCALAPPDATA=str(temp / 'AppData/Local'))
    return {
        'root': root, 'game': root / 'game', 'profile': prof, 'bep': bep, 'docs': docs, 'temp': temp,
        'evidence': evidence, 'exe': exe, 'preloader': preloader, 'argv': argv, 'env': env,
        'beplog': bep / 'LogOutput.log', 'playerlog': evidence / 'Player.log',
        'report': bep / 'plugins' / PROBE_REL / 'selftest.log',
        'probe_dir': bep / 'plugins' / PROBE_REL,
    }


def tail(path, limit=200):
    try:
        return Path(path).read_text(encoding='utf-8-sig', errors='replace').splitlines()[-limit:]
    except Exception:
        return []


def move_offscreen(pid, timeout=60):
    """Move only our own client window off-screen (keeps it rendered, unminimized)."""
    import ctypes
    from ctypes import wintypes
    user32 = ctypes.windll.user32
    found = []
    callback_type = ctypes.WINFUNCTYPE(wintypes.BOOL, wintypes.HWND, wintypes.LPARAM)

    def enum_proc(hwnd, _):
        wpid = wintypes.DWORD()
        user32.GetWindowThreadProcessId(hwnd, ctypes.byref(wpid))
        if wpid.value == pid and user32.IsWindowVisible(hwnd):
            found.append(hwnd)
        return True

    callback = callback_type(enum_proc)
    deadline = time.monotonic() + timeout
    while time.monotonic() < deadline:
        found.clear()
        user32.EnumWindows(callback, 0)
        if found:
            for hwnd in found:
                # SWP_NOSIZE|SWP_NOZORDER|SWP_NOACTIVATE
                user32.SetWindowPos(hwnd, 0, -20000, -20000, 0, 0, 0x0001 | 0x0004 | 0x0010)
            return len(found)
        time.sleep(0.5)
    return 0


def main():
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument('--confirm-single-launch', action='store_true', required=True)
    p.add_argument('--sha256', required=True, type=str.lower)
    p.add_argument('--probe-sha256', required=True, type=str.lower)
    p.add_argument('--port', type=int, default=18469)
    args = p.parse_args()
    PORT = args.port
    if os.name != 'nt' or sys.version_info < (3, 11) or Path(sys.executable).name.lower() != 'python.exe':
        p.error('run with Windows python.exe 3.11+')
    if not re.fullmatch(r'[0-9a-f]{64}', args.sha256) or not re.fullmatch(r'[0-9a-f]{64}', args.probe_sha256):
        p.error('expected reviewed SHA-256 values')
    h = load_fence()
    win = h.Win()
    request = uuid.uuid4().hex
    root = ROOT / request
    out = MOD / 'tests/Live/out' / request
    out.parent.mkdir(exist_ok=True)
    out.mkdir()
    rec = {'state': 'UNVERIFIED', 'request': request, 'main_sha256': args.sha256,
           'probe_sha256': args.probe_sha256, 'isolation': 'independent copies + private docs/profiles; no restricted token',
           'mode': 'nebula-server+client', 'errors': []}
    game = Path(h.DEFAULT_GAME)
    real_test = h.disk_path(Path(os.environ['APPDATA']) / 'r2modmanPlus-local/DysonSphereProgram/profiles/TEST')
    before = None
    server = client = None
    mute = None
    try:
        h.need(not (ROOT / request).exists(), 'request directory already exists')
        pids = [pid for pid, name in win.processes().items() if name == h.GAME_EXE.lower()]
        h.need(not pids, f'Existing DSPGAME PID(s) {pids}; refusing without signalling them')
        h.need(sha(MAIN) == args.sha256, 'main DLL hash mismatch')
        h.need(sha(PROBE) == args.probe_sha256, 'probe DLL hash mismatch')
        h.local_prerequisites(win, game, real_test)
        win.fixed_ntfs(ROOT)
        root.mkdir(parents=True)
        before = snapshot(h, win, game, real_test)
        h.new_json(out / 'protected-before.json', before)
        print(f'private root: {root}', flush=True)
        server = prepare_run(h, win, root / 'server', TEMPLATE, False, None)
        client = prepare_run(h, win, root / 'client', TEMPLATE, True, None)
        h.new_json(out / 'run-info-pre.json', {'request': request, 'root': str(root),
                                               'server_dll': str(server['exe']), 'client_dll': str(client['exe'])})
        # 1) Dedicated server; wait for its listening line before connecting.
        print('starting dedicated server ...', flush=True)
        server_proc = subprocess.Popen(server['argv'], cwd=server['game'], env=server['env'],
                                       stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL,
                                       creationflags=subprocess.CREATE_NO_WINDOW)
        rec['server_pid'] = server_proc.pid
        deadline = time.monotonic() + 300
        listening = False
        loaded = False
        while time.monotonic() < deadline:
            if server_proc.poll() is not None:
                break
            lines = tail(server['beplog'], 300) + tail(server['playerlog'], 300)
            listening = listening or any('Listening server on port' in line for line in lines)
            loaded = loaded or any('==== Game load completed ====' in line for line in lines)
            if listening and loaded:
                break
            time.sleep(1)
        rec['server_loaded'] = loaded
        if not listening or not loaded:
            rec['errors'].append(f'server not ready (listening={listening}, loaded={loaded}, exit={server_proc.poll()}); log={tail(server["beplog"], 25)}')
            raise RuntimeError('dedicated server not ready')
        server_lines = tail(server['beplog'], 500) + tail(server['playerlog'], 500)
        created = next((line for line in server_lines if 'Creating new game (' in line), '')
        numbers = re.search(r'Creating new game \((\d+), (\d+), ([0-9.]+)\)', created)
        rec['server_newgame'] = created.strip()
        h.need(numbers is not None and 32 <= int(numbers.group(2)) <= 64,
               f'server new-game star count not in vanilla slider 32..64 range: {created!r}')
        rec['server_newgame_stars'] = int(numbers.group(2))
        print(f'server listening (pid {server_proc.pid})', flush=True)
        time.sleep(2)
        # 2) Client window; muted immediately like other isolated runs.
        print('starting Nebula client ...', flush=True)
        si = subprocess.STARTUPINFO()
        si.dwFlags |= subprocess.STARTF_USESHOWWINDOW
        si.wShowWindow = 4  # SW_SHOWNOACTIVATE
        client_proc = subprocess.Popen(client['argv'], cwd=client['game'], env=client['env'],
                                       stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL,
                                       creationflags=subprocess.CREATE_NO_WINDOW, startupinfo=si)
        rec['client_pid'] = client_proc.pid
        try:
            mute = h.audio_mute_start(client_proc.pid)
        except Exception as exc:
            rec['audio_mute_error'] = str(exc)
        try:
            rec['client_window_offscreen'] = move_offscreen(client_proc.pid)
        except Exception as exc:
            rec['offscreen_error'] = str(exc)
        deadline = time.monotonic() + 480
        summary = None
        while time.monotonic() < deadline:
            if client['report'].is_file():
                content = client['report'].read_text(encoding='utf-8-sig', errors='replace')
                if 'SUMMARY ' in content:
                    summary = content
                    break
            if client_proc.poll() is not None:
                break
            time.sleep(1)
        if summary is None and client['report'].is_file():
            summary = client['report'].read_text(encoding='utf-8-sig', errors='replace')
        rec['client_exit'] = client_proc.poll()
        # Let the probe quit naturally; only close our own client if it overstays.
        end = time.monotonic() + 30
        while time.monotonic() < end and client_proc.poll() is None:
            time.sleep(0.5)
        if client_proc.poll() is None:
            rec['client_close'] = 'window close requested'
            subprocess.run(['taskkill', '/PID', str(client_proc.pid)], capture_output=True)
            try:
                client_proc.wait(timeout=15)
            except Exception:
                rec['client_close'] = 'terminate own client'
                client_proc.terminate()
        rec['client_exit'] = client_proc.poll()
        if server_proc.poll() is None:
            rec['server_close'] = 'terminate own isolated server'
            server_proc.terminate()
            try:
                server_proc.wait(timeout=15)
            except Exception:
                server_proc.kill()
        rec['server_exit'] = server_proc.poll()
        if mute is not None:
            try:
                mute['stop'].set()
                rec['audio_mute'] = mute['evidence']
            except Exception:
                pass
        if summary is None:
            rec['errors'].append('probe did not write a complete report')
            raise RuntimeError('no probe report')
        rec['report'] = summary
        # Archive raw evidence before validating the report, so failed runs keep
        # the probe log, traces and screenshots too.
        for src, name in ((client['report'], 'selftest.log'), (client['beplog'], 'client-LogOutput.log'),
                          (server['beplog'], 'server-LogOutput.log'), (client['playerlog'], 'client-Player.log'),
                          (server['playerlog'], 'server-Player.log'),
                          (client['probe_dir'] / 'probe-trace.log', 'client-probe-trace.log')):
            if src.is_file():
                h.copy_bytes(src, out / name)
        for shot in sorted(client['probe_dir'].glob('*.png')):
            h.copy_bytes(shot, out / shot.name)
        rec['screenshots'] = {p.name: sha(p) for p in sorted(out.glob('*.png'))}
        lines = [line for line in summary.splitlines() if line.strip()]
        passes = [line for line in lines if line.startswith('PASS ')]
        fails = [line for line in lines if line.startswith('FAIL ')]
        last = lines[-1] if lines else ''
        h.need(last == f'SUMMARY PASS={len(passes)} FAIL={len(fails)}', 'probe report counts inconsistent')
        rec['probe_pass'] = len(passes)
        rec['probe_fail'] = len(fails)
        h.need(not fails, 'probe reported FAIL lines')
        h.need(len(passes) >= 6, 'too few probe assertions')
        log = client['beplog'].read_text(encoding='utf-8-sig', errors='replace')
        rec['client_build'] = (re.search(r'AutoMiner 0\.5\.\d+ ready; build=([0-9a-f]{8})', log) or [None, None])[1]
        h.need(rec['client_build'] is not None, 'AutoMiner build stamp missing in client log')
        h.need('report written pass=' in log, 'probe completion marker missing in client log')
        rec['server_listening'] = any('Listening server on port' in line
                                      for line in tail(server['beplog'], 500) + tail(server['playerlog'], 500))
        rec['server_log_ready'] = rec['server_listening']
    except Exception as exc:
        rec['errors'].append(f'{type(exc).__name__}: {exc}')
        if server is not None and 'server_proc' in locals() and server_proc.poll() is None:
            server_proc.terminate()
        if client is not None and 'client_proc' in locals() and client_proc.poll() is None:
            client_proc.terminate()
        for label, run in (('client', client), ('server', server)):
            if run is not None:
                for src, name in ((run['beplog'], f'{label}-LogOutput.log'), (run['playerlog'], f'{label}-Player.log'),
                                  (run['report'], f'{label}-selftest.log'),
                                  (run['probe_dir'] / 'probe-trace.log', f'{label}-probe-trace.log')):
                    try:
                        if src.is_file():
                            h.copy_bytes(src, out / name)
                    except Exception:
                        pass
        if client is not None:
            for shot in sorted(client['probe_dir'].glob('*.png')):
                try:
                    h.copy_bytes(shot, out / shot.name)
                except Exception:
                    pass
    finally:
        try:
            if before is not None:
                after = snapshot(h, win, game, real_test)
                h.new_json(out / 'protected-after.json', after)
                rec['protected_saves'] = h.compare_save_inventory(before, after)
                rec['configs_unchanged'] = before['config'] == after['config']
                h.need(rec['protected_saves']['unchanged'] and rec['configs_unchanged'], 'protected saves or configs changed')
        except Exception as exc:
            rec['errors'].append(f'protection: {type(exc).__name__}: {exc}')
        rec['state'] = 'BLOCKED' if rec['errors'] else 'PASS'
        h.new_json(out / 'run-info.json', rec)
    print(rec['state'], request, *rec['errors'], sep='\n', flush=True)
    return 2 if rec['errors'] else 0


if __name__ == '__main__':
    raise SystemExit(main())

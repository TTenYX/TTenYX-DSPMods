"""Isolated three-scenario live runner for BlueprintPlus hotkey fallback and select-unbuilt filter.

Scenarios:
  no-dspcore      - only BlueprintPlus + temporary probe; no third-party plugins or patchers (zero DSPCore).
  no-dspcore-uxa  - BlueprintPlus + probe + UXAssist/LDBTool/CommonAPI/DSPModSave; zero DSPCore files.
  with-dspcore    - TEST DSPCore + UXAssist package set (same as baseline regression).

Reuses the audited Win32 token, process and save-fence primitives from SorterReverser's
run-isolated-test.py via tests/LiveProbe/run_isolated_batch_probe.py helpers. Never writes
to the live TEST profile, never closes another DSPGAME process and never retries.
"""
from __future__ import annotations

import argparse
import json
import os
from pathlib import Path
import re
import shutil
import sys
import time
import uuid

HERE = Path(__file__).resolve().parent
MOD = HERE.parents[1]
SUITE = MOD / 'tests' / 'LiveProbe'
sys.path.insert(0, str(SUITE))

import run_live_probe as probe  # noqa: E402
import run_isolated_batch_probe as batch  # noqa: E402

HARN = batch.HARN
SANDBOX_ROOT = Path(r'X:\BlueprintPlus-HotkeyIsolated')
SCREEN_WIDTH, SCREEN_HEIGHT = 1600, 900
PROBE_DLL_NAME = 'BlueprintPlus.HotkeyFallbackProbe.dll'

SCENARIO_PACKAGES = {
    'no-dspcore': (),
    'no-dspcore-uxa': ('xiaoye97-LDBTool', 'CommonAPI-DSPModSave', 'CommonAPI-CommonAPI', 'soarqin-UXAssist'),
    'with-dspcore': batch.PROFILE_PACKAGES,
}

COMMON_WITNESSES = (
    'KeyRegistered array at menu matches DSPCore registration',
    'plugin Update drives LocalHotkeyFallback.Tick on real frames',
    '13 callback hotkeys dispatch exclusively to their own callback on local Tick (or stay silent under DSPCore)',
    'SelectAll with include-unbuilt ON selects built, white, green and ruin prebuilds',
    'SelectAll with include-unbuilt OFF selects only built entities and zero prebuilds',
    'select-all fixture cleanup removed every temporary entity and prebuild from pools',
    'shortcut guide rows align with descriptions and two dividers at correct boundaries (baseline)',
    'shortcut guide footer text and position match baseline',
    'two panel screenshots exist on disk and differ after state change',
    'no unexpected Error/Fatal logs from BlueprintPlus plugin',
    'no hotkey/plant-rotation runtime failure warnings',
)

SCENARIO_WITNESSES = {
    'no-dspcore': (
        'R8: no DSPCore assembly loaded and KeyBindHandle type unresolvable',
        'local Alt+R steps hand-planted vegetation by 90 degrees per press without DSPCore',
        'invalid hotkey cfg text falls back to default in memory, leaves cfg text unchanged and warns ONCE',
    ),
    'no-dspcore-uxa': (
        'R8: no DSPCore assembly loaded and KeyBindHandle type unresolvable',
        'UXA bridge with include-unbuilt OFF intercepts and selects only built entities',
        'UXA bridge yields to native UXA unchanged when BlueprintSelectAll is off',
    ),
    'with-dspcore': (
        'DSPCore dispatch + local Tick in the same frame never double-fire any of the 13 callbacks',
        'DSPCore settings page registered 42 options in 2 groups (41 + new select-unbuilt option)',
        'shortcut guide footer text and position match mixed DSPCore + local fallback',
    ),
}

SHOTS = ('hotkey-guide-default.png', 'hotkey-guide-rebound.png')
HOTKEY_DEFAULTS = {
    'Camera': 'J', 'LockLongitude': 'Ctrl+T', 'LockLatitude': 'Ctrl+G', 'GridOffset': 'Ctrl+B',
    'MirrorLongitude': 'Shift+T', 'MirrorLatitude': 'Shift+G', 'Undo': 'Ctrl+Z', 'Redo': 'Shift+Z',
    'DragRemove': 'F3', 'DismantleSelected': 'Ctrl+X', 'SelectAll': 'Alt+A', 'PlantRotate90': 'Alt+R',
    'BatchSettings': 'Ctrl+H', 'QuickBlueprints': 'Ctrl+O',
}


def private_cfg_diffs(before_vals, after_vals):
    """Strict value-level check on private cfg after exit.

    Proves none of the probe's temporary runtime key edits reached disk, while allowing
    BepInEx ConfigFile.Bind's normal first-run SaveOnConfigSet for entries absent from TEST cfg
    (the new [Hotkeys] 14 defaults and Editor/BlueprintSelectAllIncludeUnbuilt=true).
    """
    diffs = []
    for k, v in before_vals.items():
        if after_vals.get(k) != v:
            diffs.append(f'changed {k}: {after_vals.get(k)!r} != {v!r}')
    allowed_new = {('Hotkeys', kk): vv for kk, vv in HOTKEY_DEFAULTS.items()}
    allowed_new[('Editor', 'BlueprintSelectAllIncludeUnbuilt')] = 'true'
    for k in after_vals:
        if k not in before_vals:
            if allowed_new.get(k) != after_vals[k]:
                diffs.append(f'unexpected added {k}: {after_vals[k]!r}')
    return diffs


CHECK_LINE = re.compile(r'^\d+[.,]\d (PASS|FAIL) (.+)$')
BUILD_STAMP = re.compile(r'BlueprintPlus [^\s]+ ready; build=([a-fA-F0-9]{8})\b')
SHA256 = re.compile(r'^[0-9a-f]{64}$')


def sha_pin(value):
    if not SHA256.fullmatch(value.lower()):
        raise argparse.ArgumentTypeError('expected 64 hex SHA-256 characters')
    return value.lower()


def write_private_cfg_key(path, section, key, value):
    lines = path.read_text(encoding='utf-8-sig').splitlines()
    out = []
    in_target = False
    wrote = False
    for line in lines:
        stripped = line.strip()
        if stripped.startswith('[') and stripped.endswith(']'):
            if in_target and not wrote:
                out.append(f'{key} = {value}')
                wrote = True
            in_target = stripped == f'[{section}]'
            out.append(line)
            continue
        if in_target and '=' in stripped and not stripped.startswith(('#', ';')):
            k = stripped.split('=', 1)[0].strip()
            if k == key:
                out.append(f'{key} = {value}')
                wrote = True
                continue
        out.append(line)
    if in_target and not wrote:
        out.append(f'{key} = {value}')
        wrote = True
    if not wrote:
        out.extend(['', f'[{section}]', f'{key} = {value}'])
    path.write_text('\n'.join(out) + '\n', encoding='utf-8')


def private_cfg_fingerprint(path):
    raw = path.read_bytes()
    import hashlib
    return {'sha256': hashlib.sha256(raw).hexdigest(), 'values': batch.cfg_values(path)}


def run(args, h):
    scenario = args.scenario
    game, source_test = probe.GAME, probe.PROFILE
    candidate = MOD / 'bin' / 'Release' / 'netstandard2.1' / 'BlueprintPlus.dll'
    test_dll = HERE / 'bin' / 'Release' / 'netstandard2.1' / PROBE_DLL_NAME
    for f in (candidate, test_dll):
        h.need(f.is_file(), f'Missing build artifact: {f}')
    candidate_sha, probe_sha = probe.sha(candidate), probe.sha(test_dll)
    if args.expected_dll_sha256 is not None:
        h.need(candidate_sha == args.expected_dll_sha256, f'Candidate SHA-256 mismatch: {candidate_sha}')

    data = candidate.read_bytes()
    for marker in (b'HotkeyPlan', b'LocalHotkeyFallback', b'BlueprintSelectAllIncludeUnbuilt', b'KeyHintBindingIndices'):
        h.need(marker in data, f'Candidate DLL is missing expected symbol marker {marker!r}')

    packages = SCENARIO_PACKAGES[scenario]
    if args.preflight and args.expected_dll_sha256 is None:
        pass

    win = h.Win()
    win.no_game()
    win.fixed_ntfs(SANDBOX_ROOT)
    _, _, windows_docs, configured = h.protection_paths(win, game, source_test)
    home = Path.home()
    h.need(all(h.disjoint(SANDBOX_ROOT.resolve(), p.resolve()) for p in (game, source_test, windows_docs, configured, home)),
           'Private workspace overlaps a protected source')
    sid = h.random_sid()
    mode = args.isolation
    proof = h.preflight(win, game, source_test, sid, mode)
    if args.preflight:
        print(json.dumps({'state': 'PREFLIGHT_PASS_NO_GAME', 'scenario': scenario, 'preflight': proof}, ensure_ascii=False, indent=2))
        return 0

    out_root = HERE / 'out'
    out_root.mkdir(parents=True, exist_ok=True)
    SANDBOX_ROOT.mkdir(exist_ok=True)
    request = uuid.uuid4().hex
    run = h.Run(SANDBOX_ROOT, request)
    run.root.mkdir()
    for folder in run.writable_dirs:
        folder.mkdir()
        win.grant(folder, sid)
    private_saves = run.docs / h.GAME_NAME / 'Save'
    private_saves.mkdir(parents=True)
    library = private_saves.parent / 'Blueprint'
    h.under_root(library, run.root)
    library.mkdir()

    private_saves.parent.joinpath('options.xml').write_text(
        '<Options><CurrentVersion><VersionNumber>6</VersionNumber></CurrentVersion>'
        f'<Video><ResolutionWidth>{SCREEN_WIDTH}</ResolutionWidth><ResolutionHeight>{SCREEN_HEIGHT}</ResolutionHeight><DisplayMode>3</DisplayMode></Video>'
        '<Gameplay><AutosavingInterval>0</AutosavingInterval></Gameplay>'
        '<Miscellaneous><Language>2052</Language><OpeningCinematic>0</OpeningCinematic></Miscellaneous></Options>', encoding='ascii')

    private_plugin = run.bep / 'plugins' / 'BlueprintPlusHotkeyProbe'
    private_plugin.mkdir(parents=True)
    probe_dst = private_plugin / PROBE_DLL_NAME
    main_dst = run.bep / 'plugins' / 'TTenYX-BlueprintPlus' / candidate.name
    run.selftest = probe_dst
    run.main = main_dst

    mapping = h.copy_plan(game, source_test, (candidate, test_dll))
    mapping.pop(h.MAIN_REL)
    mapping.pop(h.SELF_REL)
    mapping[main_dst.relative_to(run.root).as_posix()] = candidate
    mapping[probe_dst.relative_to(run.root).as_posix()] = test_dll
    # DSPCore is currently disabled in live TEST (files .old, mods.yml enabled:false). NEVER touch TEST.
    # For the with-dspcore sandbox scenario only, map DSPCore's .old payload files to normal non-.old paths
    # inside the private sandbox (bytes verified identical to R2 cache 0.3.0 where a cache peer exists).
    dspcore_cache = source_test.parents[1] / 'cache' / 'DSPModding-DSPCore' / '0.3.0'
    restored_from_old = []
    for pkg in packages:
        for area in ('plugins', 'patchers'):
            directory = source_test / 'BepInEx' / area / pkg
            if not directory.is_dir():
                h.need(area != 'plugins', f'Scenario package missing in TEST plugins: {pkg}')
                continue
            for source in h.all_files(directory):
                rel = source.relative_to(source_test).as_posix()
                if source.name.lower().endswith('.old'):
                    if scenario == 'with-dspcore' and pkg == 'DSPModding-DSPCore':
                        sub_rel = rel.split(f'{area}/{pkg}/', 1)[1][:-4]
                        cache_peer = dspcore_cache / area / sub_rel
                        if cache_peer.is_file():
                            h.need(probe.sha(source) == probe.sha(cache_peer),
                                   f'Sandbox .old payload differs from clean R2 cache: {rel}')
                        mapping['TEST/BepInEx/' + area + '/' + pkg + '/' + sub_rel] = source
                        restored_from_old.append('TEST/BepInEx/' + area + '/' + pkg + '/' + sub_rel)
                    continue
                mapping['TEST/' + rel] = source

    for rel, source in mapping.items():
        dst = run.root / rel
        dst.parent.mkdir(parents=True, exist_ok=True)
        h.copy_bytes(source, dst)

    h.need(probe.sha(main_dst) == candidate_sha and probe.sha(probe_dst) == probe_sha,
           'Private DLLs do not match reviewed builds')

    # Verify zero DSPCore files or stray plugins/patchers in no-DSPCore scenarios
    plugin_dlls = sorted(str(p.relative_to(run.bep / 'plugins')).replace('\\', '/') for p in (run.bep / 'plugins').rglob('*.dll'))
    patcher_dlls = sorted(str(p.relative_to(run.bep / 'patchers')).replace('\\', '/') for p in (run.bep / 'patchers').rglob('*.dll')) if (run.bep / 'patchers').exists() else []
    if scenario == 'with-dspcore':
        h.need((run.bep / 'plugins' / 'DSPModding-DSPCore' / 'DSPCore' / 'DSPCore.dll').is_file(),
               'DSPCore.dll missing from with-dspcore sandbox')
        h.need((run.bep / 'patchers' / 'DSPModding-DSPCore' / 'DSPCore.Preloader.dll').is_file(),
               'DSPCore.Preloader.dll missing from with-dspcore sandbox')
        h.need(not list(run.bep.rglob('*.old')), 'No .old files should exist in with-dspcore sandbox')
    if scenario in ('no-dspcore', 'no-dspcore-uxa'):
        all_bep_files = [str(p.relative_to(run.bep)).replace('\\', '/') for p in run.bep.rglob('*') if p.is_file()]
        ds_hits = [rel for rel in all_bep_files if 'dspcore' in rel.lower()]
        h.need(not ds_hits, f'Forbidden DSPCore payload in no-DSPCore sandbox: {ds_hits}')
        h.need(not any('dspcore' in rel.lower() for rel in plugin_dlls + patcher_dlls),
               'DSPCore DLL found in no-DSPCore sandbox')
    if scenario == 'no-dspcore':
        expected_only = sorted([main_dst.relative_to(run.bep / 'plugins').as_posix(), probe_dst.relative_to(run.bep / 'plugins').as_posix()])
        h.need(plugin_dlls == expected_only, f'no-dspcore sandbox plugins not minimal: {plugin_dlls} vs {expected_only}')
        h.need(not patcher_dlls, f'no-dspcore sandbox unexpectedly has patcher DLLs: {patcher_dlls}')

    run.game.joinpath('Configs').mkdir(exist_ok=True)
    run.game.joinpath('Configs/path.txt').write_bytes(run.path_config())
    run.game.joinpath('doorstop_config.ini').write_bytes(run.doorstop_config())

    local_cfg = run.bep / 'config' / 'TTenYX.DSP.BlueprintPlus.cfg'
    local_cfg.parent.mkdir(parents=True, exist_ok=True)
    h.copy_bytes(probe.CONFIG, local_cfg)
    batch.UI_FIXTURE_DEFAULTS.update(
        CollapseKeyHints='false', ShowKeyHints='true', BlueprintSelectAll='true',
        BlueprintSelectAllIncludeUnbuilt='true', PlantRotationStep='true')
    batch.normalize_ui_fixture_config(local_cfg)
    # Ensure keys exist even if TEST cfg predates BlueprintSelectAllIncludeUnbuilt
    # Find real sections from TEST cfg for these keys so private keys sit in their bound sections.
    cfg_values_now = batch.cfg_values(local_cfg)
    for target_key, val in (('BlueprintSelectAllIncludeUnbuilt', 'true'), ('BlueprintSelectAll', 'true'),
                            ('PlantRotationStep', 'true'), ('ShowKeyHints', 'true'), ('CollapseKeyHints', 'false')):
        sec = next((k[0] for k in cfg_values_now if k[1] == target_key), 'Editor')
        write_private_cfg_key(local_cfg, sec, target_key, val)
    private_cfg_before = private_cfg_fingerprint(local_cfg)
    cfg_source = batch.config_state(probe.CONFIG)

    private_plugin.joinpath('scenario.txt').write_text(scenario, encoding='utf-8')
    private_plugin.joinpath('expected-save-root.txt').write_text(str(private_saves), encoding='utf-8')
    private_plugin.joinpath('expected-docs-root.txt').write_text(str(run.docs), encoding='utf-8')
    private_plugin.joinpath('expected-run.txt').write_text(request, encoding='ascii')

    env = {k: v for k, v in os.environ.items() if not k.upper().startswith(('DOORSTOP', 'BEPINEX', 'STEAM', 'BPTO_'))}
    for name in ('Roaming', 'Local'):
        run.temp.joinpath('AppData', name).mkdir(parents=True)
    env.update(TEMP=str(run.temp), TMP=str(run.temp), APPDATA=str(run.temp / 'AppData' / 'Roaming'),
               LOCALAPPDATA=str(run.temp / 'AppData' / 'Local'), BPTO_RUN_REQUEST=request)

    stamp = time.strftime('%Y%m%d-%H%M%S')
    out = out_root / f'{scenario}-{stamp}-{request[:8]}'
    out.mkdir(parents=True)
    receipt = {
        'stamp': stamp, 'scenario': scenario, 'out': str(out), 'request': request,
        'isolated_root': str(run.root), 'isolated_mode': mode, 'save_root': str(private_saves),
        'spawned': False, 'probe_dir': str(private_plugin), 'config_before': cfg_source,
        'private_config_before_sha256': private_cfg_before['sha256'],
        'plugin_dlls': plugin_dlls, 'patcher_dlls': patcher_dlls, 'packages_copied': list(packages),
        'sandbox_dspcore_restored_from_old': restored_from_old,
        'dll_sha256': candidate_sha, 'probe_sha256': probe_sha,
        'explicit_sha_pins': args.expected_dll_sha256 is not None,
        'attempt_utc': h.utc(), 'preflight': proof,
    }
    child = None
    resumed = False
    baseline = None
    status = 2
    start = time.monotonic()
    try:
        with win.token(sid, mode) as token:
            receipt['protection'] = h.prove_denials(win, token, game, source_test)
            h.prove_private_writes(win, token, run)
            receipt['graphics_preflight'] = h.gui_preflight(win, token, sid, run.game, run.temp, env, mode)
            before = h.save_inventory(win, game)
            active = probe.effective_save_dir(probe.save_dir(), None)
            baseline = (before, probe.snapshot_saves(probe.save_dir(), active))
            probe.write_json(out / 'saves-before.json', {'protected': batch.aggregate(before), 'active': baseline[1]})
            h.need(win.steam() == proof['steam'], 'Steam changed since preflight')
            h.cloud_evidence(proof['steam'])
            h.need(probe.sha(main_dst) == candidate_sha and probe.sha(probe_dst) == probe_sha,
                   'Private DLLs changed before launch')
            h.new_json(run.claim, {'request': request, 'exe': str(run.exe), 'main_sha256': candidate_sha,
                                   'probe_sha256': probe_sha, 'scenario': scenario,
                                   'config_sha256': private_cfg_before['sha256']})
            win.no_game()
            argv = [str(run.exe), '--doorstop-enable', 'true', '--doorstop-target', str(run.preloader),
                    '-screen-fullscreen', '0', '-screen-width', str(SCREEN_WIDTH), '-screen-height', str(SCREEN_HEIGHT),
                    '-logFile', str(run.playerlog)]
            child = win.suspended_child(token, run.exe, run.game, argv, env)
            h.verify_suspended(win, child, run.exe, sid, mode)
            receipt.update(spawned=True, pid=child.dwProcessId, image=win.image(child.hProcess),
                           started_filetime=win.start_ticks(child.hProcess))
            h.no_reroute(win, child)
            resumed = True
            h.need(win.ResumeThread(child.hThread) == 1, 'The private process could not resume')
        print(f'isolated {scenario} DSPGAME PID {receipt["pid"]} · {out}', flush=True)
        if win.WaitForSingleObject(child.hProcess, 250000) != 0:
            h.need(h.same(win.image(child.hProcess), run.exe) and win.start_ticks(child.hProcess) == receipt['started_filetime'],
                   'Timed-out process no longer matches the owned child')
            win.close_unity_window(child)
            receipt['own_timeout_window_closed'] = win.WaitForSingleObject(child.hProcess, 15000) == 0
            raise h.Blocked('Private game timed out. No forced termination or retry.')
        receipt['exit_code'] = win.child_exit(child.hProcess)
        receipt['exited_naturally'] = True
        h.need(receipt['exit_code'] == 0, f'Private game quit with {receipt["exit_code"]}; no retry')
        status = 0
    except (h.Blocked, OSError, ValueError, KeyError) as e:
        receipt['error'] = str(e)
        if resumed:
            try:
                h.archive_events(win, run, receipt)
            except (h.Blocked, OSError, ValueError):
                pass
    finally:
        if child is not None:
            if not resumed and win.child_exit(child.hProcess) is None:
                win.TerminateProcess(child.hProcess, 2)  # never-resumed owned suspended process only
                win.WaitForSingleObject(child.hProcess, 5000)
            win.CloseHandle(child.hThread)
            win.CloseHandle(child.hProcess)

    copy_names = ('liveprobe.log', 'probe-done.txt', 'panel-regions.json', *SHOTS)
    for src, name in ((run.beplog, 'LogOutput.log'), (run.playerlog, 'Player.log'),
                      *((private_plugin / name, name) for name in copy_names)):
        if src.is_file():
            h.under_root(src, run.root)
            shutil.copyfile(src, out / name)

    after = h.save_inventory(win, game)
    active_after = probe.effective_save_dir(probe.save_dir(), None)
    actual_after = probe.snapshot_saves(probe.save_dir(), active_after)
    probe.write_json(out / 'saves-after.json', {'protected': batch.aggregate(after), 'active': actual_after})
    ok_saves = baseline is not None and baseline[0] == after and baseline[1] == actual_after

    exited = bool(receipt.get('exited_naturally') or receipt.get('own_timeout_window_closed'))
    private_probe_ok = probe_dst.is_file() and probe.sha(probe_dst) == probe_sha
    private_dlls_unchanged = private_probe_ok and main_dst.is_file() and probe.sha(main_dst) == candidate_sha
    if exited and private_probe_ok:
        shutil.rmtree(private_plugin)
    probe_remaining = private_plugin.exists()

    done = (out / 'probe-done.txt').read_text(encoding='utf-8').strip() if (out / 'probe-done.txt').is_file() else 'missing'
    lines = (out / 'liveprobe.log').read_text(encoding='utf-8', errors='replace').splitlines() if (out / 'liveprobe.log').is_file() else []
    checks = [m.groups() for line in lines if (m := CHECK_LINE.fullmatch(line))]
    pass_count = sum(r == 'PASS' for r, _ in checks)
    fail_count = len(checks) - pass_count
    summaries = [line.partition('PROBE_SUMMARY ')[2].strip() for line in lines if 'PROBE_SUMMARY ' in line]
    expected_summary = f'pass={pass_count} fail=0'

    pass_names = [text.partition(' :: ')[0] for r, text in checks if r == 'PASS']
    witnesses_expected = (*COMMON_WITNESSES, *SCENARIO_WITNESSES[scenario])
    witnesses = {name: pass_names.count(name) == 1 for name in witnesses_expected}
    missing_witnesses = [name for name, ok in witnesses.items() if not ok]

    shots_ok = {name: batch.quick_screen(out / name) for name in SHOTS}
    shot_hashes = {name: probe.sha(out / name) if shots_ok[name] else None for name in SHOTS}
    shots_distinct = all(shot_hashes.values()) and len(set(shot_hashes.values())) == len(SHOTS)

    cfg_after = batch.config_state(probe.CONFIG)
    private_cfg_after = private_cfg_fingerprint(local_cfg)
    private_cfg_diff_list = private_cfg_diffs(private_cfg_before['values'], private_cfg_after['values'])
    private_cfg_unchanged = not private_cfg_diff_list

    h.under_root(private_saves, run.root)
    private_save_empty = not any(h.all_files(private_saves, single_links=True))
    private_blueprint_files = [p.name for p in h.all_files(library, single_links=True)]
    beplog = out / 'LogOutput.log'
    boot_log = beplog.read_text(encoding='utf-8', errors='replace') if beplog.is_file() else ''
    build_stamps = BUILD_STAMP.findall(boot_log)
    boot_log_hotkey_bind_ok = boot_log.count('Local hotkey fallback bound: [Hotkeys] section (14 keys)') == 1
    boot_log_dspcore_42_ok = (scenario != 'with-dspcore') or (boot_log.count('DSPCore settings page registered: 42 options in 2 groups.') == 1)

    accepted = (
        status == 0 and exited and receipt.get('exit_code') == 0 and
        summaries == [expected_summary] and done == expected_summary and
        fail_count == 0 and pass_count >= 35 and not missing_witnesses and
        ok_saves and private_dlls_unchanged and not probe_remaining and
        cfg_after == cfg_source and private_cfg_unchanged and
        private_save_empty and not private_blueprint_files and
        all(shots_ok.values()) and shots_distinct and
        any(request in line for line in lines) and len(build_stamps) == 1 and boot_log_hotkey_bind_ok and boot_log_dspcore_42_ok
    )
    receipt.update(
        probe_summary=summaries[-1] if summaries else 'missing', probe_pass=pass_count, probe_fail=fail_count,
        saves_unchanged=ok_saves, probe_remaining=probe_remaining, private_dlls_unchanged=private_dlls_unchanged,
        elapsed_sec=round(time.monotonic() - start, 1), config_after=cfg_after,
        private_config_after_sha256=private_cfg_after['sha256'], private_config_unchanged=private_cfg_unchanged,
        private_config_diffs=private_cfg_diff_list,
        private_save_empty=private_save_empty, private_blueprint_files=private_blueprint_files,
        shots_ok=shots_ok, shot_sha256=shot_hashes, witnesses=witnesses, missing_witnesses=missing_witnesses,
        build=build_stamps[0].lower() if len(build_stamps) == 1 else None, boot_log_hotkey_bind_ok=boot_log_hotkey_bind_ok, boot_log_dspcore_42_ok=boot_log_dspcore_42_ok,
        exited_naturally=exited, accepted=accepted,
    )
    probe.write_json(out / 'run-info.json', receipt)
    print(json.dumps({k: receipt[k] for k in ('scenario', 'out', 'accepted', 'probe_summary', 'probe_pass', 'probe_fail',
                                              'saves_unchanged', 'private_config_unchanged', 'private_save_empty',
                                              'build', 'elapsed_sec', 'missing_witnesses')}, ensure_ascii=False, indent=2), flush=True)
    if not accepted:
        print('\n'.join(lines[-40:]), flush=True)
        if 'error' in receipt:
            print('BLOCK ERROR:', receipt['error'], flush=True)
    return 0 if accepted else 2


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--scenario', choices=tuple(SCENARIO_PACKAGES.keys()), required=True)
    parser.add_argument('--preflight', action='store_true', help='only test protection and inert token path, never launch DSP')
    parser.add_argument('--confirm-single-launch', action='store_true')
    parser.add_argument('--isolation', choices=('original', 'low-mic'), default='low-mic')
    parser.add_argument('--expected-dll-sha256', type=sha_pin)
    args = parser.parse_args()
    if not args.preflight and not args.confirm_single_launch:
        parser.error('a run requires --confirm-single-launch')
    h = batch.load_harness()
    try:
        return run(args, h)
    except (h.Blocked, OSError, ValueError, KeyError) as e:
        print(f'ISOLATED HOTKEY PROBE BLOCKED: {e}', flush=True)
        return 2


if __name__ == '__main__':
    raise SystemExit(main())

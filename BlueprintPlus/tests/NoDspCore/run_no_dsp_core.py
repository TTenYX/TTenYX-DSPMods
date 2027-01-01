r"""Isolated zero-DSPCore runner for BlueprintPlus (deep suite).

Sandbox: X:\BlueprintPlus-Isolated\<request> (required by LiveProbe's QuickPrivateLibrary guard).
Plugin folder: TEST/BepInEx/plugins/BlueprintPlusLiveProbe (required by QuickPrivateLibrary).
Packages: LiveProbe's five non-DSPCore dependencies; zero DSPCore files, zero .old files.
Never touches TEST, never closes another DSPGAME, never retries.
"""
from __future__ import annotations

import argparse
import hashlib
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

SANDBOX_ROOT = Path(r'X:\BlueprintPlus-Isolated')
SCREEN_WIDTH, SCREEN_HEIGHT = 1600, 900
PROBE_DLL_NAME = 'BlueprintPlus.LocalFallbackLiveProbe.dll'
PRIVATE_PLUGIN_DIRNAME = 'BlueprintPlusLiveProbe'
NO_DSPCORE_PACKAGES = tuple(p for p in batch.PROFILE_PACKAGES if p != 'DSPModding-DSPCore')

CHECK_LINE = re.compile(r'^\d+[.,]\d (PASS|FAIL) (.+)$')
BUILD_STAMP = re.compile(r'BlueprintPlus [^\s]+ ready; build=([a-fA-F0-9]{8})\b')
SHA256 = re.compile(r'^[0-9a-f]{64}$')

HOTKEY_DEFAULTS = {
    'Camera': 'J', 'LockLongitude': 'Ctrl+T', 'LockLatitude': 'Ctrl+G', 'GridOffset': 'Ctrl+B',
    'MirrorLongitude': 'Shift+T', 'MirrorLatitude': 'Shift+G', 'Undo': 'Ctrl+Z', 'Redo': 'Shift+Z',
    'DragRemove': 'F3', 'DismantleSelected': 'Ctrl+X', 'SelectAll': 'Alt+A', 'PlantRotate90': 'Alt+R',
    'BatchSettings': 'Ctrl+H', 'QuickBlueprints': 'Ctrl+O',
}

REQUIRED_QUICK_SHOTS = tuple(batch.QUICK_SHOTS) + (
    'batch-settings-window.png', 'batch-settings-choices.png',
    'blueprint-browser-footer.png', 'blueprint-browser-footer-logistics.png',
    'blueprint-browser-layout-top.png', 'blueprint-browser-layout-logistics.png',
    'blueprint-browser-layout-keys.png',
)

BASE_WITNESSES = (
    'Alt+R local fallback active without DSPCore key handle',
    'batch settings config defaults and local Ctrl+H mode without DSPCore',
    'quick Ctrl+O and shelf run in local-only mode without DSPCore',
    'quick local-fallback Ctrl+O dispatch opens the shelf without the vanilla browser',
    'quick local-only mode resets shelf to default layout after world change without DSPCore',
    'Alt+R steps hand-planted vegetation to the next 90 degrees',
    'Shift+left-click copy keeps the source decoration scale and initial yaw',
)


def sha_pin(value):
    v = value.lower()
    if not SHA256.fullmatch(v):
        raise argparse.ArgumentTypeError('expected 64 hex SHA-256 characters')
    return v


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


def private_cfg_diffs(before_vals, after_vals, key_sections):
    diffs = []
    for k, v in before_vals.items():
        if after_vals.get(k) != v:
            diffs.append(f'changed {k}: {after_vals.get(k)!r} != {v!r}')
    known = {('Hotkeys', kk): vv for kk, vv in HOTKEY_DEFAULTS.items()}
    for key, sec in key_sections.items():
        known.setdefault((sec, key), None)
    for k in after_vals:
        if k not in before_vals and k not in known:
            diffs.append(f'unexpected added {k}: {after_vals[k]!r}')
    return diffs


def bug_names():
    text = (HERE / 'NcConst.cs').read_text(encoding='utf-8')
    pairs = dict(re.findall(r'public const string (Bug\dName) = "([^"]+)";', text))
    assert set(pairs) == {'Bug1Name', 'Bug2Name', 'Bug3Name', 'Bug4Name'}, pairs
    return [pairs[f'Bug{i}Name'] for i in (1, 2, 3, 4)]


def fixture_bytes():
    bp_root = MOD.parents[1] / '7.蓝图Blueprints'
    out = {}
    for label, fname in (('belt', '0.375高传送带.txt'), ('pole', '半格偏移电线杆.txt'),
                         ('wind', '风力涡轮机_8.5.txt'), ('receiver', '7射线接收站.txt')):
        src = next(iter(sorted(bp_root.rglob(fname))), None)
        if src is None:
            raise FileNotFoundError(f'Missing blueprint fixture {fname}')
        out[f'sample-{label}.txt'] = src.read_bytes()
    return out


def run(args, h):
    candidate = Path(args.dll).resolve() if args.dll else (MOD / 'bin' / 'Release' / 'netstandard2.1' / 'BlueprintPlus.dll').resolve()
    default_probe = Path(r'K:\nc_work\live_scratch\bin\Release\netstandard2.1') / PROBE_DLL_NAME
    if args.build_probe or not default_probe.is_file():
        sys.path.insert(0, str(HERE))
        import prepare_live_probe
        prepared = prepare_live_probe.prepare(HERE)
        test_dll = Path(prepared)
    else:
        test_dll = Path(args.probe_dll).resolve() if args.probe_dll else default_probe

    h.need(candidate.is_file(), f'Missing candidate DLL: {candidate}')
    h.need(test_dll.is_file(), f'Missing probe DLL: {test_dll}')
    candidate_sha, probe_sha = probe.sha(candidate), probe.sha(test_dll)
    if args.expected_dll_sha256 is not None:
        h.need(candidate_sha == args.expected_dll_sha256, f'Candidate SHA mismatch: {candidate_sha}')
    if args.expected_probe_sha256 is not None:
        h.need(probe_sha == args.expected_probe_sha256, f'Probe SHA mismatch: {probe_sha}')

    game, source_test = probe.GAME, probe.PROFILE
    packages = NO_DSPCORE_PACKAGES
    for pkg in packages:
        h.need((source_test / 'BepInEx' / 'plugins' / pkg).is_dir(), f'Package missing in TEST: {pkg}')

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
        print(json.dumps({'state': 'PREFLIGHT_PASS_NO_GAME', 'preflight': proof}, ensure_ascii=False, indent=2))
        return 0

    h.no_reparse_ancestors(SANDBOX_ROOT)
    SANDBOX_ROOT.mkdir(exist_ok=True)
    request = uuid.uuid4().hex
    run = h.Run(SANDBOX_ROOT, request)
    run.root.mkdir()
    for folder in run.writable_dirs:
        folder.mkdir(parents=True, exist_ok=True)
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

    private_plugin = run.bep / 'plugins' / PRIVATE_PLUGIN_DIRNAME
    private_plugin.mkdir(parents=True)
    main_dst = run.bep / 'plugins' / 'TTenYX-BlueprintPlus' / candidate.name
    probe_dst = private_plugin / PROBE_DLL_NAME
    run.main = main_dst
    run.selftest = probe_dst

    mapping = h.copy_plan(game, source_test, (candidate, test_dll))
    mapping.pop(h.MAIN_REL)
    mapping.pop(h.SELF_REL)
    mapping[main_dst.relative_to(run.root).as_posix()] = candidate
    mapping[probe_dst.relative_to(run.root).as_posix()] = test_dll
    for pkg in packages:
        for area in ('plugins', 'patchers'):
            directory = source_test / 'BepInEx' / area / pkg
            if not directory.is_dir():
                continue
            for source in h.all_files(directory):
                if source.name.lower().endswith('.old'):
                    continue
                rel = source.relative_to(source_test).as_posix()
                mapping['TEST/' + rel] = source

    for rel, source in mapping.items():
        dst = run.root / rel
        dst.parent.mkdir(parents=True, exist_ok=True)
        h.copy_bytes(source, dst)

    run.game.joinpath('Configs').mkdir(exist_ok=True)
    run.game.joinpath('Configs/path.txt').write_bytes(run.path_config())
    run.game.joinpath('doorstop_config.ini').write_bytes(run.doorstop_config())

    local_cfg = run.bep / 'config' / 'TTenYX.DSP.BlueprintPlus.cfg'
    local_cfg.parent.mkdir(parents=True, exist_ok=True)
    h.copy_bytes(probe.CONFIG, local_cfg)
    batch.UI_FIXTURE_DEFAULTS.update(
        CollapseKeyHints='true', ShowKeyHints='true', SizeAnchorEditing='true',
        BlueprintSelectAll='true', BlueprintSelectAllIncludeUnbuilt='true',
        PlantRotationStep='true', EnableFolding='true',
        RecipeEditing='true', LogisticsEditing='true', BeltHintEditing='true')
    batch.normalize_ui_fixture_config(local_cfg)
    key_sections = json.loads((HERE / 'key_sections.json').read_text(encoding='utf-8'))
    for key, value in batch.UI_FIXTURE_DEFAULTS.items():
        sec = key_sections.get(key, 'Interface')
        write_private_cfg_key(local_cfg, sec, key, value)
    for target_key in ('ShowKeyHints', 'SizeAnchorEditing', 'BlueprintSelectAll',
                       'BlueprintSelectAllIncludeUnbuilt', 'PlantRotationStep'):
        write_private_cfg_key(local_cfg, key_sections[target_key], target_key, 'true')
    for hk, hv in HOTKEY_DEFAULTS.items():
        write_private_cfg_key(local_cfg, 'Hotkeys', hk, hv)

    cfg_source = batch.config_state(probe.CONFIG)
    private_cfg_before = {'sha256': probe.sha(local_cfg), 'values': batch.cfg_values(local_cfg)}

    fixtures = fixture_bytes()
    for name, raw in fixtures.items():
        (private_plugin / name).write_bytes(raw)
    (private_plugin / 'expected-save-root.txt').write_text(str(private_saves), encoding='utf-8')
    (private_plugin / 'expected-docs-root.txt').write_text(str(run.docs), encoding='utf-8')
    (private_plugin / 'expected-run.txt').write_text(request, encoding='ascii')

    bep_files = [str(p.relative_to(run.bep)).replace('\\', '/') for p in run.bep.rglob('*') if p.is_file()]
    ds_hits = [rel for rel in bep_files if 'dspcore' in rel.lower()]
    old_hits = [rel for rel in bep_files if rel.lower().endswith('.old')]
    h.need(not ds_hits, f'Forbidden DSPCore files in sandbox: {ds_hits[:10]}')
    h.need(not old_hits, f'Forbidden .old files in sandbox: {old_hits[:10]}')
    plugin_dlls = sorted(p.relative_to(run.bep / 'plugins').as_posix() for p in (run.bep / 'plugins').rglob('*.dll'))
    h.need('BlueprintPlus.dll' in ' '.join(plugin_dlls), 'Candidate DLL not placed in plugins')

    env = {k: v for k, v in os.environ.items() if not k.upper().startswith(('DOORSTOP', 'BEPINEX', 'STEAM', 'BPTO_'))}
    for name in ('Roaming', 'Local'):
        run.temp.joinpath('AppData', name).mkdir(parents=True, exist_ok=True)
    env.update(TEMP=str(run.temp), TMP=str(run.temp), APPDATA=str(run.temp / 'AppData' / 'Roaming'),
               LOCALAPPDATA=str(run.temp / 'AppData' / 'Local'),
               BPTO_RUN_REQUEST=request, BPTO_QUICK_BLUEPRINT_V3='1')

    stamp = time.strftime('%Y%m%d-%H%M%S')
    out_root = Path(args.out_root).resolve() if args.out_root else (HERE / 'out')
    out_root.mkdir(parents=True, exist_ok=True)
    tag = args.out_tag or f'deep-{args.expect_mode}'
    out = out_root / f'{tag}-{stamp}-{request[:8]}'
    out.mkdir(parents=True)
    receipt = {
        'stamp': stamp, 'tag': tag, 'expect_mode': args.expect_mode, 'out': str(out), 'request': request,
        'isolated_root': str(run.root), 'isolated_mode': mode, 'save_root': str(private_saves),
        'probe_dir': str(private_plugin), 'spawned': False,
        'candidate_dll': str(candidate), 'probe_dll_path': str(test_dll),
        'dll_sha256': candidate_sha, 'probe_sha256': probe_sha,
        'packages_copied': list(packages), 'plugin_dlls': plugin_dlls,
        'sandbox_dspcore_files': len(ds_hits), 'sandbox_old_files': len(old_hits),
        'config_before': cfg_source, 'private_config_before_sha256': private_cfg_before['sha256'],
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
                                   'probe_sha256': probe_sha, 'tag': tag,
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
        print(f'isolated deep ({args.expect_mode}) DSPGAME PID {receipt["pid"]} · {out}', flush=True)
        if win.WaitForSingleObject(child.hProcess, 295000) != 0:
            h.need(h.same(win.image(child.hProcess), run.exe) and win.start_ticks(child.hProcess) == receipt['started_filetime'],
                   'Timed-out process no longer matches the owned child')
            win.close_unity_window(child)
            receipt['own_timeout_window_closed'] = win.WaitForSingleObject(child.hProcess, 15000) == 0
            raise h.Blocked('Private game timed out. Closed own window only; no forced kill, no retry.')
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

    # Copy every PNG and probe output before removing private_plugin
    extra_shots = sorted(p.name for p in private_plugin.glob('*.png') if p.is_file())
    for src in [run.beplog, run.playerlog]:
        if src.is_file():
            h.under_root(src, run.root)
            shutil.copyfile(src, out / ('LogOutput.log' if src == run.beplog else 'Player.log'))
    for name in ('liveprobe.log', 'probe-done.txt'):
        src = private_plugin / name
        if src.is_file():
            shutil.copyfile(src, out / name)
    for name in sorted(set(extra_shots) | set(REQUIRED_QUICK_SHOTS)):
        src = private_plugin / name
        if src.is_file():
            shutil.copyfile(src, out / name)
    shot_files = sorted(p.name for p in out.glob('*.png'))

    after = h.save_inventory(win, game)
    active_after = probe.effective_save_dir(probe.save_dir(), None)
    actual_after = probe.snapshot_saves(probe.save_dir(), active_after)
    probe.write_json(out / 'saves-after.json', {'protected': batch.aggregate(after), 'active': actual_after})
    ok_saves = baseline is not None and baseline[0] == after and baseline[1] == actual_after

    exited = bool(receipt.get('exited_naturally'))
    private_dlls_unchanged = probe_dst.is_file() and probe.sha(probe_dst) == probe_sha and main_dst.is_file() and probe.sha(main_dst) == candidate_sha
    remaining_library = sorted(p.name for p in library.rglob('*') if p.is_file()) if library.is_dir() else []
    private_save_files = [str(p.relative_to(private_saves)) for p in private_saves.rglob('*') if p.is_file()]
    private_save_empty = not private_save_files

    # Remove only our own private plugin folder once exited cleanly
    probe_remaining = True
    if exited and probe_dst.is_file() and probe.sha(probe_dst) == probe_sha:
        shutil.rmtree(private_plugin)
    probe_remaining = private_plugin.exists()

    done = (out / 'probe-done.txt').read_text(encoding='utf-8').strip() if (out / 'probe-done.txt').is_file() else 'missing'
    lines = (out / 'liveprobe.log').read_text(encoding='utf-8', errors='replace').splitlines() if (out / 'liveprobe.log').is_file() else []
    checks = [m.groups() for line in lines if (m := CHECK_LINE.fullmatch(line))]
    pass_count = sum(r == 'PASS' for r, _ in checks)
    fail_names = [text.partition(' :: ')[0] for r, text in checks if r == 'FAIL']
    fail_details = [text for r, text in checks if r == 'FAIL']
    fail_count = len(fail_names)
    summaries = [line.partition('PROBE_SUMMARY ')[2].strip() for line in lines if 'PROBE_SUMMARY ' in line]
    expected_summary = f'pass={pass_count} fail={fail_count}'
    done_ok = bool(summaries == [expected_summary] and done == expected_summary and pass_count == len([1 for r, _ in checks if r == 'PASS']))

    t0s = [line.split(' ', 1)[0] for line in lines if 'sandbox ready tick=' in line]
    t1s = [line.split(' ', 1)[0] for line in lines if re.match(r'^\d+[.,]\d ', line)]
    in_world_sec = None
    if t0s and t1s:
        try:
            in_world_sec = round(float(t1s[-1].replace(',', '.')) - float(t0s[0].replace(',', '.')), 1)
        except ValueError:
            in_world_sec = None
    time_cap_hit = any('IN_WORLD_TIME_CAP' in line for line in lines)
    stage_exception = [line for line in lines if 'EXCEPTION stage=' in line]

    pass_names = [text.partition(' :: ')[0] for r, text in checks if r == 'PASS']
    bnames = bug_names()
    witnesses = list(BASE_WITNESSES) + bnames
    witness_ok = {name: pass_names.count(name) == 1 for name in witnesses}
    if args.expect_mode == 'bugs':
        witness_ok.update({name: (fail_names.count(name) == 1 and pass_names.count(name) == 0) for name in bnames})

    shots_ok = {name: batch.quick_screen(out / name) for name in REQUIRED_QUICK_SHOTS}
    shot_sha = {name: probe.sha(out / name) if (out / name).is_file() else None for name in shot_files}

    cfg_after = batch.config_state(probe.CONFIG)
    private_cfg_after_vals = batch.cfg_values(local_cfg)
    private_cfg_diff_list = private_cfg_diffs(private_cfg_before['values'], private_cfg_after_vals, key_sections)
    private_cfg_unchanged = not private_cfg_diff_list

    beplog = out / 'LogOutput.log'
    boot_log = beplog.read_text(encoding='utf-8', errors='replace') if beplog.is_file() else ''
    build_stamps = BUILD_STAMP.findall(boot_log)
    hotkey_bind_ok = boot_log.count('Local hotkey fallback bound: [Hotkeys] section (14 keys)') == 1
    bpto_errors = [l for l in boot_log.splitlines() if ('TTenYX.DSP.BlueprintPlus' in l or 'BlueprintPlus' in l) and ('[Error' in l or '[Fatal' in l or 'Exception' in l)]
    # Filter known benign messages only if proven; record raw list for transparency
    ds_loaded = 'DSPCore' in boot_log and 'org.dspmodding.dspcore' in boot_log

    protection_ok = (status == 0 and exited and receipt.get('exit_code') == 0 and done_ok and
                     ok_saves and private_dlls_unchanged and not probe_remaining and
                     cfg_after == cfg_source and private_cfg_unchanged and
                     private_save_empty and not remaining_library and len(build_stamps) == 1 and
                     hotkey_bind_ok and not time_cap_hit and in_world_sec is not None and in_world_sec < 265)

    if args.expect_mode == 'clean':
        clean_w = [k for k, v in witness_ok.items() if not v]
        accepted = (protection_ok and fail_count == 0 and pass_count >= 350 and not clean_w and
                    all(shots_ok.values()) and not stage_exception)
        missing = clean_w
    else:
        only_bugs_fail = set(fail_names) == set(bnames) and len(fail_names) == 4
        accepted = (protection_ok and only_bugs_fail and pass_count >= 300 and not stage_exception)
        missing = [name for name in bnames if name not in fail_names]

    receipt.update(
        probe_summary=summaries[-1] if summaries else 'missing', probe_pass=pass_count, probe_fail=fail_count,
        fail_names=fail_names, fail_details=fail_details,
        checks_total=len(checks), done_ok=done_ok,
        saves_unchanged=ok_saves, private_config_unchanged=private_cfg_unchanged,
        private_config_diffs=private_cfg_diff_list[:30], config_source_unchanged=(cfg_after == cfg_source),
        private_dlls_unchanged=private_dlls_unchanged, probe_remaining=probe_remaining,
        private_save_empty=private_save_empty, remaining_library_files=remaining_library,
        in_world_sec=in_world_sec, time_cap_hit=time_cap_hit, stage_exceptions=stage_exception,
        build=build_stamps[0].lower() if len(build_stamps) == 1 else None,
        build_stamp_count=len(build_stamps), hotkey_bind_ok=hotkey_bind_ok,
        shots_ok=shots_ok, shot_count=len(shot_files), shot_sha256=shot_sha,
        witnesses=witness_ok, missing_witnesses=missing,
        bpto_error_lines=bpto_errors[:20], dspcore_plugin_loaded_in_boot=ds_loaded,
        elapsed_sec=round(time.monotonic() - start, 1), exited_naturally=exited,
        protection_gates_ok=protection_ok, accepted=accepted,
    )
    probe.write_json(out / 'run-info.json', receipt)
    summary_keys = ('tag', 'expect_mode', 'out', 'request', 'accepted', 'probe_summary', 'probe_pass', 'probe_fail',
                    'build', 'dll_sha256', 'in_world_sec', 'saves_unchanged', 'private_config_unchanged',
                    'private_save_empty', 'exited_naturally', 'fail_names')
    print(json.dumps({k: receipt[k] for k in summary_keys}, ensure_ascii=False, indent=2), flush=True)
    if fail_details:
        print('FAIL DETAILS:\n' + '\n'.join(fail_details[:30]), flush=True)
    if 'error' in receipt:
        print('BLOCK ERROR:', receipt['error'], flush=True)
    return 0 if accepted else 2


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    mode = parser.add_mutually_exclusive_group(required=True)
    mode.add_argument('--preflight', action='store_true')
    mode.add_argument('--confirm-single-launch', action='store_true')
    parser.add_argument('--dll', help='candidate BlueprintPlus.dll path (defaults to Release build)')
    parser.add_argument('--probe-dll', help='prebuilt BlueprintPlus.NoDspCoreLiveProbe.dll path')
    parser.add_argument('--build-probe', action='store_true', help='rebuild probe via prepare_live_probe.py first')
    parser.add_argument('--expect-mode', choices=('clean', 'bugs'), default='clean')
    parser.add_argument('--out-tag')
    parser.add_argument('--out-root')
    parser.add_argument('--expected-dll-sha256', type=sha_pin)
    parser.add_argument('--expected-probe-sha256', type=sha_pin)
    parser.add_argument('--isolation', choices=('original', 'low-mic'), default='low-mic')
    args = parser.parse_args()
    h = batch.load_harness()
    try:
        return run(args, h)
    except (h.Blocked, OSError, ValueError, KeyError) as e:
        print(f'DEEP NO-DSPCORE BLOCKED: {e}', flush=True)
        return 2


if __name__ == '__main__':
    raise SystemExit(main())

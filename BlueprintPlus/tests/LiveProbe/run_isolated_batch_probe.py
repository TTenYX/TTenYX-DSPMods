"""Run a single BlueprintPlus live probe with a private runtime, profile and save root.

Uses the audited Win32 token, process and save-fence primitives in SorterReverser's
local harness. Does not use or modify the live TEST profile except as a read-only
source for its loader, dependencies and candidate hash. No retries or global kills.
"""
from __future__ import annotations

import argparse
import hashlib
import importlib.util
import json
import os
from pathlib import Path
import re
import shutil
import time
import uuid

import run_live_probe as probe

HOME = probe.ROOT.parent
HARN = HOME / 'SorterReverser' / 'tools' / 'run-isolated-test.py'
ROOT = Path(r'X:\BlueprintPlus-Isolated')
SCREEN_WIDTH, SCREEN_HEIGHT = 1600, 900
PROFILE_PACKAGES = ('DSPModding-DSPCore', 'xiaoye97-LDBTool', 'CommonAPI-DSPModSave',
                    'CommonAPI-CommonAPI', 'soarqin-UXAssist', 'soarqin-CheatEnabler')
# Default off: only focused wrappers (e.g. InspectorFooter) opt in to mapping DSPCore's
# .old payload inside the private sandbox when live TEST has DSPCore disabled. Never touches TEST.
SANDBOX_ENABLE_DSPCORE_FROM_OLD = False
HOTKEY_DEFAULTS = {
    'Camera': 'J', 'LockLongitude': 'Ctrl+T', 'LockLatitude': 'Ctrl+G', 'GridOffset': 'Ctrl+B',
    'MirrorLongitude': 'Shift+T', 'MirrorLatitude': 'Shift+G', 'Undo': 'Ctrl+Z', 'Redo': 'Shift+Z',
    'DragRemove': 'F3', 'DismantleSelected': 'Ctrl+X', 'SelectAll': 'Alt+A', 'PlantRotate90': 'Alt+R',
    'BatchSettings': 'Ctrl+H', 'QuickBlueprints': 'Ctrl+O',
}
QUICK_ENV = 'BPTO_QUICK_BLUEPRINT_V3'
QUICK_SCROLL_SHOT = 'quick-blueprint-scroll-1200.png'
QUICK_TEN_SHOT = 'quick-blueprint-10-rows-1200.png'
QUICK_SETTINGS_SHOT = 'quick-blueprint-settings-1200.png'
QUICK_COMPLETE = 'quick-layout-settings: complete request='
QUICK_ESCAPE_MARKER = 'Quick Blueprint Library: Escape before pause installed'
QUICK_THUMBNAIL_CHECK = 'quick scrolled native thumbnail is visibly clipped at the viewport without changing its icon shader'
QUICK_WITNESSES = {
    'thumbnail_clip': QUICK_THUMBNAIL_CHECK,
    'native_settings': 'quick settings show three reachable original integer sliders with the defaults and no apply button',
    'saved_layout': 'quick QBS3 export matches the independent 100-slot UTF-8 and CRC wire block',
    'last_row': 'quick native right-click expands to a hundred slots and scrolls to the untouched-index last row',
    'escape_priority': 'quick idle Escape also closes settings before native pause when the main shelf is pinned',
}
QUICK_SHOTS = (*[f'quick-blueprint-{height}.png' for height in (900, 1200, 1440)],
               'quick-blueprint-library-menu.png', 'quick-blueprint-pick-1200.png', 'quick-blueprint-inuse-1200.png',
               QUICK_SCROLL_SHOT, QUICK_TEN_SHOT, QUICK_SETTINGS_SHOT)
# 107 previous checks (legacy capacity/presentation paths adapted), plus 26 layout settings checks,
# plus 10 checks for direct binding, pick-state drops, in-use highlight, white hints and right-click open.
# With this suite: 280 assertions without replay, 288 with replay. The legacy non-quick counts are unchanged.
QUICK_CHECKS = 143
# Set by focused probe wrappers that inject additional checks into the shared
# sandbox flow without changing the baseline suite.
EXTRA_CHECKS = 0
EXTRA_FIXTURES = {}
CHECK_LINE = re.compile(r'^\d+[.,]\d (PASS|FAIL) (.+)$')
BUILD_STAMP = re.compile(r'BlueprintPlus [^\s]+ ready; build=([a-fA-F0-9]{8})\b')
SHA256 = re.compile(r'[0-9a-fA-F]{64}')


def quick_screen(path):
    if not path.is_file() or path.stat().st_size < 10240:
        return False
    with path.open('rb') as image:
        header = image.read(24)
        image.seek(-12, os.SEEK_END)
        trailer = image.read()
    return (header.startswith(b'\x89PNG\r\n\x1a\n\x00\x00\x00\rIHDR') and
            (int.from_bytes(header[16:20], 'big'), int.from_bytes(header[20:24], 'big')) == (SCREEN_WIDTH, SCREEN_HEIGHT) and
            trailer == b'\x00\x00\x00\x00IEND\xaeB`\x82')


def quick_fixture_a(lines, request):
    # The game authoritatively serializes the old belt sample with a longer label.
    # Its receipt precedes CreateNew and is scoped to this one claimed run.
    pattern = re.compile(r'^\d+[.,]\d quick A fixture bytes=([1-9]\d{0,4}) sha256=([0-9a-f]{64}) request=' + re.escape(request) + r'$')
    matches = [match for line in lines if (match := pattern.fullmatch(line))]
    if len(matches) == 1 and int(matches[0][1]) <= 32768:
        return {'bytes': int(matches[0][1]), 'sha256': matches[0][2]}
    return None


def quick_cleanup(h, run, library, fixtures, authored_a, exited):
    """Only recover exact, private, owned artifacts after the game process has exited.

    This is a failure path: even if recovery succeeds, the probe did not clean up
    independently and cannot count as a passing run.
    """
    h.under_root(library, run.root)
    h.regular(library, directory=True)
    remaining, recovered = [], []
    for tag in ('A', 'B'):
        path = library / f'Quick-{run.request}-{tag}.txt'
        if not h.lexists(path):
            continue
        remaining.append(path.name)
        if not exited:
            continue
        info = h.regular(path, single_link=True)
        pole = fixtures['sample-pole.txt']
        is_pole = info.st_size == len(pole) and path.read_bytes() == pole
        is_authored_a = tag == 'A' and authored_a and info.st_size == authored_a['bytes'] and probe.sha(path) == authored_a['sha256']
        if is_pole or is_authored_a:
            path.unlink()
            recovered.append(path.name)
    return {'remaining_at_exit': remaining, 'recovered': recovered,
            'library_empty': not any(library.iterdir())}


def load_harness():
    spec = importlib.util.spec_from_file_location('reviewed_dsp_fence', HARN)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


def aggregate(inventory):
    return {'roots_count': len(inventory['roots']), 'file_count': len(inventory['files']),
            'sha256': hashlib.sha256(json.dumps(inventory, sort_keys=True, ensure_ascii=False).encode('utf-8')).hexdigest()}


def config_state(config):
    text = config.read_text(encoding='utf-8-sig') if config.is_file() else ''
    return {'exists': config.is_file(), 'sha256': probe.sha(config) if config.is_file() else None,
            'decoration_true': 'DecorationBlueprint = true' in text.splitlines()}


def cfg_values(path):
    section, values = '', {}
    for line in path.read_text(encoding='utf-8-sig').splitlines():
        line = line.strip()
        if line.startswith('[') and line.endswith(']'):
            section = line[1:-1]
        elif line and not line.startswith(('#',';')) and '=' in line:
            key, value = line.split('=',1)
            values[(section, key.strip())] = value.strip()
    return values


UI_FIXTURE_DEFAULTS = {
    'CollapseDescription': 'false', 'CollapseSizeAnchor': 'false', 'CollapseFacilities': 'false',
    'CollapseLogistics': 'false', 'CollapseBeltHints': 'false', 'CollapseRecipe': 'false',
    'CollapseKeyHints': 'true', 'CollapseDecorations': 'false', 'EnableFolding': 'true',
    'RecipeEditing': 'true', 'LogisticsEditing': 'true', 'BeltHintEditing': 'true',
    'DecorationBlueprint': 'true',
}


def normalize_ui_fixture_config(path):
    """Make the private UI fixture independent of the user's folded sections.

    The regression opens decoration, recipe, logistics and belt-marker panels;
    copying TEST's cfg after the user collapsed some sections used to hide them
    and produce false failures. Only the private copy is rewritten.
    """
    import re
    lines = path.read_text(encoding='utf-8-sig').splitlines()
    out = []
    for line in lines:
        match = re.match(r'^(\w+)\s*=\s*.*$', line)
        if match and match.group(1) in UI_FIXTURE_DEFAULTS:
            out.append(f'{match.group(1)} = {UI_FIXTURE_DEFAULTS[match.group(1)]}')
        else:
            out.append(line)
    path.write_text('\n'.join(out) + '\n', encoding='utf-8')


def sha_pin(value):
    if not SHA256.fullmatch(value):
        raise argparse.ArgumentTypeError('expected exactly 64 hexadecimal SHA-256 digits')
    return value.lower()


def probe_artifacts(args, h, source_test):
    candidate = probe.ROOT / 'bin' / 'Release' / 'netstandard2.1' / 'BlueprintPlus.dll'
    deployed = source_test / 'BepInEx' / 'plugins' / 'TTenYX-BlueprintPlus' / candidate.name
    test_dll = probe.BUILD / 'BlueprintPlus.LiveProbe.dll'
    candidate_sha, probe_sha = probe.sha(candidate), probe.sha(test_dll)
    if args.expected_dll_sha256 is not None:
        h.need(candidate_sha == args.expected_dll_sha256,
               f'Candidate SHA-256 mismatch: expected {args.expected_dll_sha256}, found {candidate_sha}')
        h.need(probe_sha == args.expected_probe_sha256,
               f'Probe SHA-256 mismatch: expected {args.expected_probe_sha256}, found {probe_sha}')
    h.need(candidate_sha == probe.sha(deployed), 'Live TEST DLL does not match the reviewed candidate')
    if args.quick_blueprint:
        gate = ((test_dll, (QUICK_ENV, QUICK_COMPLETE, QUICK_SCROLL_SHOT, QUICK_TEN_SHOT,
                            QUICK_SETTINGS_SHOT, *QUICK_WITNESSES.values())),
                (candidate, (QUICK_ESCAPE_MARKER, 'QuickSettingsGear', 'BlueprintPlus.QuickBlueprintSettingsWindow',
                             'QuickRowsSlider', 'QuickColumnsSlider', 'QuickDisplayRowsSlider')))
        for artifact, markers in gate:
            data = artifact.read_bytes()
            missing = [marker for marker in markers if marker.encode('utf-16le') not in data]
            h.need(not missing, f'Rebuild {artifact.name} for the layout settings suite: missing {missing}')
    return candidate, deployed, test_dll, candidate_sha, probe_sha


def run(args, h):
    game, source_test = probe.GAME, probe.PROFILE
    # Fail before any process/protection preflight or private run creation on a stale artifact.
    artifacts = probe_artifacts(args, h, source_test) if not args.preflight or args.expected_dll_sha256 else None
    win = h.Win()
    win.no_game()
    win.fixed_ntfs(ROOT)
    _, _, windows_docs, configured = h.protection_paths(win, game, source_test)
    h.need(all(h.disjoint(ROOT.resolve(), p.resolve()) for p in (game, source_test, windows_docs, configured, HOME)),
           'Private workspace overlaps a protected source')
    sid = h.random_sid()
    mode = args.isolation
    proof = h.preflight(win, game, source_test, sid, mode)
    if args.preflight:
        report = {'state': 'PREFLIGHT_PASS_NO_GAME', 'preflight': proof}
        if artifacts:
            report.update(dll_sha256=artifacts[3], probe_sha256=artifacts[4], explicit_sha_pins=True)
        print(json.dumps(report, ensure_ascii=False, indent=2))
        return 0

    candidate, deployed, test_dll, candidate_sha, probe_sha = artifacts
    replay = args.replay_blueprint
    expected_count = (145 if replay else 137) + (QUICK_CHECKS if args.quick_blueprint else 0) + EXTRA_CHECKS
    expected = f'pass={expected_count} fail=0'
    fixtures = {}
    fixtures.update(EXTRA_FIXTURES)
    bp_root = probe.ROOT.parent.parent / '7.蓝图Blueprints'
    for label, name in [('belt', '0.375高传送带.txt'), ('pole', '半格偏移电线杆.txt')]:
        source = next(iter(sorted(bp_root.rglob(name))), None)
        h.need(source is not None, f'Missing fixture: {name}')
        fixtures[f'sample-{label}.txt'] = source.read_bytes()
    if replay:
        raw = replay.read_bytes()
        h.need(raw.startswith(b'BLUEPRINT:'), 'Invalid replay fixture')
        fixtures['sample-replay.txt'] = raw

    h.no_reparse_ancestors(ROOT)
    ROOT.mkdir(exist_ok=True)
    h.regular(ROOT, directory=True)
    request = uuid.uuid4().hex
    run = h.Run(ROOT, request)
    run.root.mkdir()
    for folder in run.writable_dirs:
        folder.mkdir()
        win.grant(folder, sid)
    private_saves = run.docs / h.GAME_NAME / 'Save'
    private_saves.mkdir(parents=True)
    library = private_saves.parent / 'Blueprint'
    if args.quick_blueprint:
        h.under_root(library, run.root)
        library.mkdir()
        h.regular(library, directory=True)
    # Native 29659 options header and a private locale. No player options are read or modified.
    private_saves.parent.joinpath('options.xml').write_text(
        '<Options><CurrentVersion><VersionNumber>6</VersionNumber></CurrentVersion>'
        f'<Video><ResolutionWidth>{SCREEN_WIDTH}</ResolutionWidth><ResolutionHeight>{SCREEN_HEIGHT}</ResolutionHeight><DisplayMode>3</DisplayMode></Video>'
        '<Gameplay><AutosavingInterval>0</AutosavingInterval></Gameplay>'
        '<Miscellaneous><Language>2052</Language><OpeningCinematic>0</OpeningCinematic></Miscellaneous></Options>', encoding='ascii')
    private_plugin = run.bep / 'plugins' / 'BlueprintPlusLiveProbe'
    private_plugin.mkdir(parents=True)
    run.selftest = private_plugin / test_dll.name
    run.main = run.bep / 'plugins' / 'TTenYX-BlueprintPlus' / candidate.name
    print(json.dumps({'state': 'PREPARING', 'request': request, 'private_root': str(run.root)}, ensure_ascii=False), flush=True)

    mapping = h.copy_plan(game, source_test, (candidate, test_dll))
    mapping.pop(h.MAIN_REL)
    mapping.pop(h.SELF_REL)
    mapping[run.main.relative_to(run.root).as_posix()] = candidate
    mapping[run.selftest.relative_to(run.root).as_posix()] = test_dll
    dspcore_cache = source_test.parents[1] / 'cache' / 'DSPModding-DSPCore' / '0.3.0'
    restored_from_old = []
    for pkg in PROFILE_PACKAGES:
        for area in ('plugins', 'patchers'):
            directory = source_test / 'BepInEx' / area / pkg
            if not directory.is_dir():
                h.need(area != 'plugins', f'TEST dependency is missing: {pkg}')
                continue
            for source in h.all_files(directory):
                rel = source.relative_to(source_test).as_posix()
                if source.name.lower().endswith('.old'):
                    if SANDBOX_ENABLE_DSPCORE_FROM_OLD and pkg == 'DSPModding-DSPCore':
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
    h.need(probe.sha(run.main) == candidate_sha and probe.sha(run.selftest) == probe_sha,
           'Private DLLs do not match the inspected builds')
    run.game.joinpath('Configs').mkdir(exist_ok=True)
    run.game.joinpath('Configs/path.txt').write_bytes(run.path_config())
    run.game.joinpath('doorstop_config.ini').write_bytes(run.doorstop_config())
    local_cfg = run.bep / 'config' / 'TTenYX.DSP.BlueprintPlus.cfg'
    local_cfg.parent.mkdir(parents=True, exist_ok=True)
    # Keep only TEST setup relevant to the baseline cases; don't copy any other mods' config.
    h.copy_bytes(probe.CONFIG, local_cfg)
    normalize_ui_fixture_config(local_cfg)
    baseline_cfg = config_state(local_cfg)
    cfg_expected = cfg_values(local_cfg)
    cfg_source = config_state(probe.CONFIG)
    h.need(baseline_cfg['decoration_true'], 'The copied TEST cfg must enable decorations')
    for name, raw in fixtures.items():
        private_plugin.joinpath(name).write_bytes(raw)
    private_plugin.joinpath('expected-save-root.txt').write_text(str(private_saves), encoding='utf-8')
    private_plugin.joinpath('expected-run.txt').write_text(request, encoding='ascii')
    env = {k: v for k, v in os.environ.items() if not k.upper().startswith(('DOORSTOP', 'BEPINEX', 'STEAM', 'BPTO_'))}
    for name in ('Roaming', 'Local'):
        run.temp.joinpath('AppData', name).mkdir(parents=True)
    env.update(TEMP=str(run.temp), TMP=str(run.temp), APPDATA=str(run.temp / 'AppData' / 'Roaming'),
               LOCALAPPDATA=str(run.temp / 'AppData' / 'Local'), BPTO_RUN_REQUEST=request)
    if args.quick_blueprint:
        env[QUICK_ENV] = '1'

    stamp = time.strftime('%Y%m%d-%H%M%S')
    out = probe.OUT / stamp
    out.mkdir(parents=True)
    receipt = {'stamp': stamp, 'out': str(out), 'request': request, 'isolated_root': str(run.root),
               'isolated_mode': mode, 'save_root': str(private_saves), 'spawned': False,
               'quick_blueprint': args.quick_blueprint,
               'probe_dir': str(private_plugin), 'private_config_before': baseline_cfg, 'config_before': cfg_source,
               'dll_sha256': candidate_sha, 'probe_sha256': probe_sha,
               'explicit_sha_pins': args.expected_dll_sha256 is not None,
               'expected_summary': expected, 'attempt_utc': h.utc(), 'preflight': proof,
               'replay': {'file': replay.name, 'sha256': probe.sha(replay)} if replay else None}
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
            probe.write_json(out / 'saves-before.json', {'protected': aggregate(before), 'active': baseline[1]})
            h.need(win.steam() == proof['steam'], 'Steam changed since preflight')
            h.cloud_evidence(proof['steam'])
            h.need(probe.sha(run.main) == candidate_sha and probe.sha(run.selftest) == probe_sha and
                   probe.sha(deployed) == candidate_sha,
                   'Private DLLs or deployed TEST candidate changed after the artifact preflight')
            h.new_json(run.claim, {'request': request, 'exe': str(run.exe), 'main_sha256': receipt['dll_sha256'],
                                   'quick_blueprint': args.quick_blueprint,
                                   'probe_sha256': receipt['probe_sha256'], 'config_sha256': baseline_cfg['sha256']})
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
        print(f'isolated DSPGAME PID {receipt["pid"]} · {out}', flush=True)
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
                win.TerminateProcess(child.hProcess, 2)  # never-resumed, owned suspended process only
                win.WaitForSingleObject(child.hProcess, 5000)
            win.CloseHandle(child.hThread)
            win.CloseHandle(child.hProcess)
    outputs = ('liveprobe.log', 'probe-done.txt', 'batch-settings-window.png', 'batch-settings-choices.png')
    if args.quick_blueprint:
        outputs += QUICK_SHOTS
    for source, name in ((run.beplog, 'LogOutput.log'), (run.playerlog, 'Player.log'),
                         *((private_plugin / name, name) for name in outputs)):
        if source.is_file():
            h.under_root(source, run.root)
            h.regular(source, single_link=True)
            shutil.copyfile(source, out / name)
    after = h.save_inventory(win, game)
    active = probe.effective_save_dir(probe.save_dir(), None)
    actual_after = probe.snapshot_saves(probe.save_dir(), active)
    probe.write_json(out / 'saves-after.json', {'protected': aggregate(after), 'active': actual_after})
    ok_saves = baseline is not None and baseline[0] == after and baseline[1] == actual_after
    done = (out / 'probe-done.txt').read_text(encoding='utf-8').strip() if (out / 'probe-done.txt').is_file() else 'missing'
    log_file = out / 'liveprobe.log'
    lines = log_file.read_text(encoding='utf-8', errors='replace').splitlines() if log_file.is_file() else []
    checks = [match.groups() for line in lines if (match := CHECK_LINE.fullmatch(line))]
    pass_count = sum(result == 'PASS' for result, _ in checks)
    fail_count = len(checks) - pass_count
    summaries = [line.partition('PROBE_SUMMARY ')[2] for line in lines if 'PROBE_SUMMARY ' in line]
    summary = summaries[-1].strip() if summaries else 'missing'
    exited = receipt.get('exited_naturally') or receipt.get('own_timeout_window_closed')
    quick_ok = True
    if args.quick_blueprint:
        authored_a = quick_fixture_a(lines, request)
        cleanup = quick_cleanup(h, run, library, fixtures, authored_a, exited)
        h.under_root(private_saves, run.root)
        private_save_empty = not any(h.all_files(private_saves, single_links=True))
        shots = {name: probe.sha(out / name) if quick_screen(out / name) else None for name in QUICK_SHOTS}
        quick_pass = sum(result == 'PASS' and text.startswith('quick ') for result, text in checks)
        pass_names = [text.partition(' :: ')[0] for result, text in checks if result == 'PASS']
        witnesses = {key: pass_names.count(name) == 1 for key, name in QUICK_WITNESSES.items()}
        completed = re.compile(r'^\d+[.,]\d ' + re.escape(QUICK_COMPLETE + request) + r'$')
        layout_complete = sum(completed.fullmatch(line) is not None for line in lines) == 1
        beplog = out / 'LogOutput.log'
        boot_log = beplog.read_text(encoding='utf-8', errors='replace') if beplog.is_file() else ''
        escape_installed = boot_log.count(QUICK_ESCAPE_MARKER) == 1
        build_stamps = BUILD_STAMP.findall(boot_log)
        quick_ok = (authored_a is not None and quick_pass == QUICK_CHECKS and not cleanup['remaining_at_exit'] and cleanup['library_empty'] and
                    private_save_empty and all(shots.values()) and len(set(shots.values())) == len(QUICK_SHOTS) and
                    layout_complete and escape_installed and all(witnesses.values()) and len(build_stamps) == 1)
        receipt.update(quick_cleanup=cleanup, quick_fixture_a=authored_a, private_save_empty=private_save_empty, quick_shots=shots,
                       quick_pass=quick_pass, quick_expected=QUICK_CHECKS, quick_layout_complete=layout_complete, quick_witnesses=witnesses,
                       quick_escape_installed=escape_installed, quick_thumbnail_clip_verified=witnesses['thumbnail_clip'],
                       build=build_stamps[0].lower() if len(build_stamps) == 1 else None, quick_accepted=quick_ok)
    private_probe_ok = run.selftest.is_file() and probe.sha(run.selftest) == probe_sha
    private_dlls_unchanged = private_probe_ok and run.main.is_file() and probe.sha(run.main) == candidate_sha
    if exited and private_probe_ok:
        shutil.rmtree(private_plugin)
    cfg_after = config_state(probe.CONFIG)
    cfg_actual = cfg_values(local_cfg)
    section = next(key[0] for key in cfg_expected if key[1] == 'DecorationBlueprint')
    # Strict value-level check: every pre-existing key keeps its exact value; only BepInEx's normal
    # first-run SaveOnConfigSet defaults absent from TEST cfg may appear on disk, with exact defaults.
    allowed_new = {
        (section, 'BlueprintBatchSettings'): 'true',
        (section, 'BatchSafeStationReplacement'): 'true',
        (section, 'AutoFoundationBuryVeins'): 'true',
        ('Editor', 'BlueprintSelectAllIncludeUnbuilt'): 'true',
    }
    for kk, vv in HOTKEY_DEFAULTS.items():
        allowed_new[('Hotkeys', kk)] = vv
    private_cfg_diffs = []
    for k, v in cfg_expected.items():
        if cfg_actual.get(k) != v:
            private_cfg_diffs.append(f'changed {k}: {cfg_actual.get(k)!r} != {v!r}')
    for k in cfg_actual:
        if k not in cfg_expected and allowed_new.get(k) != cfg_actual[k]:
            private_cfg_diffs.append(f'unexpected added {k}: {cfg_actual[k]!r}')
    private_cfg_ok = not private_cfg_diffs
    receipt.update(probe_summary=summary, probe_pass=pass_count, probe_fail=fail_count,
                   saves_unchanged=ok_saves, probe_remaining=private_plugin.exists(), private_dlls_unchanged=private_dlls_unchanged,
                   elapsed_sec=round(time.monotonic()-start, 1), config_after=cfg_after,
                   private_config_after=config_state(local_cfg), private_config_values_match=private_cfg_ok,
                   private_config_diffs=private_cfg_diffs,
                   sandbox_dspcore_restored_from_old=restored_from_old,
                   private_config_changed_keys=sorted('/'.join(key) for key in cfg_expected.keys() | cfg_actual.keys()
                                                      if cfg_expected.get(key) != cfg_actual.get(key)))
    if replay:
        receipt['replay_unchanged'] = probe.sha(replay) == receipt['replay']['sha256']
    active_request = any(line.endswith('request=' + request) for line in lines)
    accepted = (status == 0 and quick_ok and summaries == [expected] and done == expected and pass_count == expected_count and fail_count == 0
                and ok_saves and private_dlls_unchanged and not receipt['probe_remaining']
                and cfg_after == cfg_source and private_cfg_ok and active_request
                and (out / 'batch-settings-window.png').is_file() and (out / 'batch-settings-choices.png').is_file()
                and receipt.get('replay_unchanged', True))
    receipt['accepted'] = accepted
    probe.write_json(out / 'run-info.json', receipt)
    print(json.dumps(receipt, ensure_ascii=False, indent=2))
    print('\n'.join(lines[-35:]))
    return 0 if accepted else 2


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--preflight', action='store_true', help='only test protection and the inert token path, never launch DSP')
    parser.add_argument('--confirm-single-launch', action='store_true')
    parser.add_argument('--isolation', choices=('original','low-mic'), default='low-mic')
    parser.add_argument('--replay-blueprint', type=Path)
    parser.add_argument('--expected-dll-sha256', type=sha_pin, help='optional reviewed candidate SHA-256; use both pins together')
    parser.add_argument('--expected-probe-sha256', type=sha_pin, help='optional reviewed probe DLL SHA-256; use both pins together')
    parser.add_argument('--quick-blueprint', action='store_true',
                        help='also test the quick shelf with disposable blueprints under the private documents root')
    args = parser.parse_args()
    if (args.expected_dll_sha256 is None) != (args.expected_probe_sha256 is None):
        parser.error('--expected-dll-sha256 and --expected-probe-sha256 must be provided together')
    if not args.preflight and not args.confirm_single_launch:
        parser.error('a run requires --confirm-single-launch')
    h = load_harness()
    try:
        return run(args, h)
    except (h.Blocked, OSError, ValueError, KeyError) as e:
        print(f'ISOLATED PROBE BLOCKED: {e}', flush=True)
        return 2


if __name__ == '__main__':
    raise SystemExit(main())

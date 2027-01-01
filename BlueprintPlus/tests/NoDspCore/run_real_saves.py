r"""Isolated real-save runner for BlueprintPlus without DSPCore (Suite 2).

Scenarios (all zero DSPCore files, zero .old files, natural exit code 0):
  s1-pure     : S1 private copy, only BlueprintPlus + RealSaveProbe (0 third-party plugins).
  s1-fulltest : S1 private copy, broad TEST coexisting plugin set (explicit exclusions documented).
  s2-large    : S2 large save private copy, core 5 non-DSPCore packages + ConfigurationManager.

Saves and blueprint library are copied into the private sandbox; the runner hashes both the
private copies and the user's source saves/library before and after to prove zero writes.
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

SANDBOX_ROOT = Path(r'X:\BlueprintPlus-RealIso')
SCREEN_WIDTH, SCREEN_HEIGHT = 1600, 900
REAL_DOC = Path(r'D:\Game\DSP\Dyson Sphere Program')
REAL_SAVE = REAL_DOC / 'Save'
REAL_BP = REAL_DOC / 'Blueprint'
PROBE_ASSEMBLY = 'BlueprintPlus.RealSaveProbe'
PROBE_DLL_NAME = PROBE_ASSEMBLY + '.dll'
PRIVATE_PLUGIN_DIRNAME = 'BlueprintPlusRealSaveProbe'
BUILD_ROOT = Path(r'K:\nc_work\real_probe_combined')

CORE_FIVE = tuple(p for p in batch.PROFILE_PACKAGES if p != 'DSPModding-DSPCore')
CM_PACKAGE = 'starfi5h-ConfigurationManager'

# Plugins excluded from s1-fulltest and why (all documented in the acceptance report):
# - DSPModding-DSPCore: must be absent (subject under test runs without DSPCore).
# - TTenYX-BlueprintPlus: replaced by the candidate DLL under test.
# - starfi5h-SaveTheWindows: redirects GameConfig.gameSaveFolder away from private root.
# - TTenYX-QuickLaunchDSP: startup/menu automation interferes with scripted load.
# - from_dsp_bwiki-IcarusII: automated test driver (IC2) drives loads and scenes.
# - nebula-NebulaMultiplayerModApi: multiplayer networking (blocked by low-IL token).
# - DspBridge: opens localhost HTTP bridge socket.
# - TTenYX-TestLoadGuard: test-only scene/load guard.
FULLTEST_EXCLUDE = (
    'DSPModding-DSPCore', 'TTenYX-BlueprintPlus',
    'starfi5h-SaveTheWindows', 'TTenYX-QuickLaunchDSP', 'from_dsp_bwiki-IcarusII',
    'nebula-NebulaMultiplayerModApi', 'DspBridge', 'TTenYX-TestLoadGuard',
)

CHECK_SUMMARY = re.compile(r'^PROBE_SUMMARY pass=(\d+) fail=(\d+)$')
BUILD_STAMP = re.compile(r'BlueprintPlus [^\s]+ ready; build=([a-fA-F0-9]{8})\b')
SHA256 = re.compile(r'^[0-9a-f]{64}$')


def sha_pin(value):
    v = value.lower()
    if not SHA256.fullmatch(v):
        raise argparse.ArgumentTypeError('expected 64 hex SHA-256 characters')
    return v


def file_sha(path):
    h = hashlib.sha256()
    with open(path, 'rb') as f:
        while True:
            chunk = f.read(4 * 1024 * 1024)
            if not chunk:
                break
            h.update(chunk)
    return h.hexdigest()


def tree_sha_map(root, exts=None):
    out = {}
    for p in sorted(root.rglob('*')):
        if p.is_file() and (exts is None or p.suffix.lower() in exts):
            out[p.relative_to(root).as_posix()] = file_sha(p)
    return out


def fast_tree_manifest(root):
    items = []
    for r, ds, fs in os.walk(root):
        ds.sort()
        for f in sorted(fs):
            p = Path(r) / f
            try:
                st = p.stat()
                items.append(f'{p.relative_to(root).as_posix()}|{st.st_size}|{st.st_mtime_ns}')
            except OSError as e:
                items.append(f'ERR|{p}|{e}')
    return hashlib.sha256('\n'.join(items).encode('utf-8')).hexdigest(), len(items)


def find_save_source(scenario):
    if scenario in ('s1-pure', 's1-fulltest'):
        mod_dirs = [d for d in REAL_SAVE.iterdir() if d.is_dir() and 'MOD' in d.name.upper()]
        cands = [f for d in mod_dirs for f in d.glob('*.dsv')
                 if f.stat().st_size == 6222665 and f.with_suffix('.moddsv').is_file()]
        if len(cands) != 1:
            raise ValueError(f'Expected unique S1 fixture by size, found {len(cands)}')
        return cands[0]
    # S2 fixture: 222,870,076-byte real campaign factory save with no .moddsv sidecar of its own.
    # (Previous 105,879,850-byte candidate failed WorldReady because its localPlanet never became ready.)
    cands = [f for f in REAL_SAVE.rglob('*.dsv') if f.stat().st_size == 222870076]
    if len(cands) != 1:
        raise ValueError(f'Expected unique S2 fixture by size, found {len(cands)}')
    return cands[0]


def copy_private_library(library):
    library.mkdir(parents=True, exist_ok=True)
    copied_txt = 0
    for child in sorted(REAL_BP.iterdir(), key=lambda p: p.name):
        dst = library / child.name
        if child.is_file():
            if child.suffix.lower() == '.txt' or child.suffix.lower() in ('.png', '.json'):
                shutil.copy2(child, dst)
            continue
        if not child.is_dir():
            continue
        txts = sorted(child.rglob('*.txt'), key=lambda p: str(p.relative_to(child)).lower())
        if len(txts) <= 1200:
            for src in child.rglob('*'):
                if src.is_file():
                    rel = src.relative_to(child)
                    target = dst / rel
                    target.parent.mkdir(parents=True, exist_ok=True)
                    shutil.copy2(src, target)
                    if src.suffix.lower() == '.txt':
                        copied_txt += 1
        else:
            for src in txts[:250]:
                rel = src.relative_to(child)
                target = dst / rel
                target.parent.mkdir(parents=True, exist_ok=True)
                shutil.copy2(src, target)
                copied_txt += 1
    return copied_txt


def build_real_probe():
    if BUILD_ROOT.exists():
        shutil.rmtree(BUILD_ROOT)
    BUILD_ROOT.mkdir(parents=True)
    sources = {}
    for folder in (Path('K:/nc_work/base'), Path('K:/nc_work/a/src'), Path('K:/nc_work/b/src')):
        for f in folder.glob('*.cs'):
            sources[f.name] = f
    for f in HERE.glob('*.cs'):
        if f.name == 'LiveProbePlugin.NoCoreExtra.cs':
            continue
        sources[f.name] = f
    # Filter out any accidental non-nc leftovers; only Nc* and RealSaveProbe*
    sources = {k: v for k, v in sources.items() if k.startswith('Nc') or k.startswith('RealSaveProbe')}
    for name, src in sorted(sources.items()):
        shutil.copy2(src, BUILD_ROOT / name)

    feed = str(MOD.parents[1] / '.work' / 'offline-feed')
    lines = [
        '<Project Sdk="Microsoft.NET.Sdk">', '  <PropertyGroup>',
        '    <TargetFramework>netstandard2.1</TargetFramework>', '    <LangVersion>latest</LangVersion>',
        f'    <AssemblyName>{PROBE_ASSEMBLY}</AssemblyName>',
        '    <EnableDefaultCompileItems>false</EnableDefaultCompileItems>',
        '    <TreatWarningsAsErrors>true</TreatWarningsAsErrors>',
        f'    <RestoreAdditionalProjectSources>{feed}</RestoreAdditionalProjectSources>',
        '  </PropertyGroup>', '  <ItemGroup>',
    ]
    lines += [f'    <Compile Include="{name}" />' for name in sorted(sources)]
    lines += ['  </ItemGroup>', '  <ItemGroup>',
              '    <PackageReference Include="BepInEx.Core" Version="5.4.17" IncludeAssets="compile" PrivateAssets="all" />',
              '    <PackageReference Include="UnityEngine.Modules" Version="2022.3.62" IncludeAssets="compile" PrivateAssets="all" />',
              '    <PackageReference Include="DysonSphereProgram.GameLibs" Version="0.10.35.29659-r.0" IncludeAssets="compile" PrivateAssets="all" />',
              '  </ItemGroup>', '</Project>']
    proj = BUILD_ROOT / 'real_combined.csproj'
    proj.write_text('\n'.join(lines) + '\n', encoding='utf-8')
    r = __import__('subprocess').run(
        ['dotnet', 'build', str(proj), '-c', 'Release', '-t:Rebuild', '-m:1',
         '-p:UseSharedCompilation=false', '-p:NuGetAudit=false', '--ignore-failed-sources'],
        cwd=MOD, capture_output=True, text=True, encoding='utf-8', errors='replace', timeout=240)
    out = r.stdout + r.stderr
    print(out[-6000:])
    if r.returncode != 0:
        raise RuntimeError(f'RealSaveProbe combined build failed rc={r.returncode}')
    dll = BUILD_ROOT / 'bin' / 'Release' / 'netstandard2.1' / PROBE_DLL_NAME
    assert dll.is_file(), dll
    return dll


def packages_for(scenario, source_test):
    if scenario == 's1-pure':
        return ()
    if scenario == 's1-fulltest':
        all_dirs = sorted(d.name for d in (source_test / 'BepInEx' / 'plugins').iterdir() if d.is_dir())
        return tuple(d for d in all_dirs if d not in FULLTEST_EXCLUDE)
    return tuple(CORE_FIVE) + (CM_PACKAGE,)


def run_one(scenario, args, h, common):
    game, source_test = probe.GAME, probe.PROFILE
    candidate = common['candidate']
    test_dll = common['test_dll']
    candidate_sha, probe_sha = common['candidate_sha'], common['probe_sha']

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
        print(json.dumps({'state': 'PREFLIGHT_PASS_NO_GAME', 'scenario': scenario}, ensure_ascii=False, indent=2))
        return True

    src_save = find_save_source(scenario)
    src_side = src_save.with_suffix('.moddsv')
    src_save_sha = file_sha(src_save)
    src_side_sha = file_sha(src_side) if src_side.is_file() else None
    real_bp_manifest_before, real_bp_files_before = fast_tree_manifest(REAL_BP)

    packages = packages_for(scenario, source_test)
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
    private_saves.parent.joinpath('options.xml').write_text(
        '<Options><CurrentVersion><VersionNumber>6</VersionNumber></CurrentVersion>'
        f'<Video><ResolutionWidth>{SCREEN_WIDTH}</ResolutionWidth><ResolutionHeight>{SCREEN_HEIGHT}</ResolutionHeight><DisplayMode>3</DisplayMode></Video>'
        '<Gameplay><AutosavingInterval>0</AutosavingInterval></Gameplay>'
        '<Miscellaneous><Language>2052</Language><OpeningCinematic>0</OpeningCinematic></Miscellaneous></Options>', encoding='ascii')

    t_lib = time.monotonic()
    lib_txt_copied = copy_private_library(library)
    lib_copy_sec = round(time.monotonic() - t_lib, 1)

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
                if area == 'plugins':
                    raise ValueError(f'Missing package dir in TEST: {pkg}')
                continue
            for source in h.all_files(directory):
                if source.name.lower().endswith('.old'):
                    continue
                rel = source.relative_to(source_test).as_posix()
                mapping['TEST/' + rel] = source

    # Fulltest also loads TEST plugin .cfg files (excluding any .old); keep private BlueprintPlus cfg normalized separately.
    config_sources = []
    if scenario == 's1-fulltest':
        for source in h.all_files(source_test / 'BepInEx' / 'config'):
            if source.name.lower().endswith('.old'):
                continue
            if source.name.lower() == 'ttenyx.dsp.blueprintplus.cfg':
                continue
            rel = source.relative_to(source_test).as_posix()
            if 'dspcore' in rel.lower():
                continue
            mapping['TEST/' + rel] = source
            config_sources.append(source)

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
    batch.UI_FIXTURE_DEFAULTS.update(CollapseKeyHints='true', ShowKeyHints='true', SizeAnchorEditing='true')
    batch.normalize_ui_fixture_config(local_cfg)

    # Private copies of the user's save files (keep exact original filename so stem matches sidecar).
    dst_save = private_saves / src_save.name
    shutil.copy2(src_save, dst_save)
    copy_sidecar = src_side.is_file() and scenario in ('s1-pure', 's1-fulltest')
    if copy_sidecar:
        shutil.copy2(src_side, private_saves / src_side.name)
    private_saves_sha_before = tree_sha_map(private_saves, {'.dsv', '.moddsv'})
    private_lib_sha_before = tree_sha_map(library, None)

    (private_plugin / 'load-save.txt').write_text(src_save.stem, encoding='utf-8')
    (private_plugin / 'save-root.txt').write_text(str(private_saves), encoding='utf-8')
    (private_plugin / 'lib-root.txt').write_text(str(library), encoding='utf-8')
    (private_plugin / 'save-label.txt').write_text(scenario, encoding='utf-8')
    soak_sec = 40
    (private_plugin / 'soak-seconds.txt').write_text(str(soak_sec), encoding='utf-8')
    (private_plugin / 'expect-min-entities.txt').write_text('10', encoding='utf-8')
    (private_plugin / 'expect-moddsv.txt').write_text('1' if copy_sidecar else '0', encoding='utf-8')
    (private_plugin / 'expected-run.txt').write_text(request, encoding='ascii')

    bep_files = [str(p.relative_to(run.bep)).replace('\\', '/') for p in run.bep.rglob('*') if p.is_file()]
    ds_hits = [rel for rel in bep_files if 'dspcore' in rel.lower()]
    old_hits = [rel for rel in bep_files if rel.lower().endswith('.old')]
    h.need(not ds_hits, f'Forbidden DSPCore files in sandbox: {ds_hits[:10]}')
    h.need(not old_hits, f'Forbidden .old files in sandbox: {old_hits[:10]}')

    env = {k: v for k, v in os.environ.items() if not k.upper().startswith(('DOORSTOP', 'BEPINEX', 'STEAM', 'BPTO_'))}
    for name in ('Roaming', 'Local'):
        run.temp.joinpath('AppData', name).mkdir(parents=True, exist_ok=True)
    env.update(TEMP=str(run.temp), TMP=str(run.temp), APPDATA=str(run.temp / 'AppData' / 'Roaming'),
               LOCALAPPDATA=str(run.temp / 'AppData' / 'Local'), BPTO_RUN_REQUEST=request)

    stamp = time.strftime('%Y%m%d-%H%M%S')
    out_root = Path(args.out_root).resolve() if args.out_root else (HERE / 'out_real')
    out_root.mkdir(parents=True, exist_ok=True)
    tag = args.out_tag or ('real-' + scenario)
    out = out_root / f'{tag}-{stamp}-{request[:8]}'
    out.mkdir(parents=True)
    receipt = {
        'stamp': stamp, 'scenario': scenario, 'expect_bugs': args.expect_bugs, 'out': str(out), 'request': request,
        'isolated_root': str(run.root), 'isolated_mode': mode, 'save_root': str(private_saves),
        'probe_dir': str(private_plugin), 'spawned': False,
        'source_save_name': src_save.name, 'source_save_sha256': src_save_sha, 'source_sidecar_sha256': src_side_sha,
        'sidecar_copied': copy_sidecar,
        'private_lib_txt_copied': lib_txt_copied, 'lib_copy_sec': lib_copy_sec,
        'candidate_dll': str(candidate), 'dll_sha256': candidate_sha, 'probe_sha256': probe_sha,
        'packages_copied': list(packages), 'fulltest_excluded_packages': list(FULLTEST_EXCLUDE) if scenario == 's1-fulltest' else [],
        'patchers_copied_from': list(packages), 'test_patcher_area_globally_copied': False,
        'sandbox_dspcore_files': len(ds_hits), 'sandbox_old_files': len(old_hits),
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
                                   'probe_sha256': probe_sha, 'scenario': scenario})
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
        if win.WaitForSingleObject(child.hProcess, 420000) != 0:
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

    for src, dst_name in ((run.beplog, 'LogOutput.log'), (run.playerlog, 'Player.log')):
        if src.is_file():
            shutil.copyfile(src, out / dst_name)
    for name in ('realprobe.log', 'probe-done.txt', 'real-metrics.txt', 'realsave-inspector.png', 'realsave-world.png'):
        src = private_plugin / name
        if src.is_file():
            shutil.copyfile(src, out / name)
    extra_pngs = sorted(p.name for p in private_plugin.glob('*.png') if p.is_file())
    for name in extra_pngs:
        if not (out / name).is_file():
            shutil.copyfile(private_plugin / name, out / name)

    after = h.save_inventory(win, game)
    active_after = probe.effective_save_dir(probe.save_dir(), None)
    actual_after = probe.snapshot_saves(probe.save_dir(), active_after)
    probe.write_json(out / 'saves-after.json', {'protected': batch.aggregate(after), 'active': actual_after})
    ok_saves = baseline is not None and baseline[0] == after and baseline[1] == actual_after

    private_saves_sha_after = tree_sha_map(private_saves, {'.dsv', '.moddsv'})
    private_saves_unchanged = private_saves_sha_after == private_saves_sha_before
    private_lib_sha_after = tree_sha_map(library, None)
    private_lib_unchanged = private_lib_sha_after == private_lib_sha_before
    real_bp_manifest_after, real_bp_files_after = fast_tree_manifest(REAL_BP)
    real_bp_unchanged = real_bp_manifest_after == real_bp_manifest_before and real_bp_files_after == real_bp_files_before
    src_save_sha_after = file_sha(src_save)
    src_side_sha_after = file_sha(src_side) if src_side.is_file() else None
    source_save_files_unchanged = src_save_sha_after == src_save_sha and src_side_sha_after == src_side_sha

    exited = bool(receipt.get('exited_naturally'))
    private_dlls_unchanged = probe_dst.is_file() and probe.sha(probe_dst) == probe_sha and main_dst.is_file() and probe.sha(main_dst) == candidate_sha
    if exited and private_dlls_unchanged and private_plugin.is_dir():
        shutil.rmtree(private_plugin)

    log_lines = (out / 'realprobe.log').read_text(encoding='utf-8', errors='replace').splitlines() if (out / 'realprobe.log').is_file() else []
    pass_names = [l[5:].split(' -- ', 1)[0] for l in log_lines if l.startswith('PASS ')]
    fail_lines = [l for l in log_lines if l.startswith('FAIL ')]
    fail_names = [l[5:].split(' -- ', 1)[0] for l in fail_lines]
    pass_count, fail_count = len(pass_names), len(fail_names)
    summaries = [m.groups() for l in log_lines if (m := CHECK_SUMMARY.fullmatch(l))]
    done_txt = (out / 'probe-done.txt').read_text(encoding='utf-8').strip() if (out / 'probe-done.txt').is_file() else 'missing'
    summary_ok = len(summaries) == 1 and f'pass={summaries[0][0]} fail={summaries[0][1]}' == done_txt and \
        int(summaries[0][0]) == pass_count and int(summaries[0][1]) == fail_count

    metrics = {}
    if (out / 'real-metrics.txt').is_file():
        for l in (out / 'real-metrics.txt').read_text(encoding='utf-8', errors='replace').splitlines():
            if '=' in l:
                k, v = l.split('=', 1)
                metrics[k.strip()] = v.strip()

    beplog = out / 'LogOutput.log'
    boot_log = beplog.read_text(encoding='utf-8', errors='replace') if beplog.is_file() else ''
    build_stamps = BUILD_STAMP.findall(boot_log)
    hotkey_warn_spam = sum(1 for l in boot_log.splitlines() if 'Local hotkey' in l and 'failed' in l and 'Warning' in l)

    shots_ok = {
        'realsave-inspector.png': batch.quick_screen(out / 'realsave-inspector.png'),
        'realsave-world.png': batch.quick_screen(out / 'realsave-world.png'),
    }
    shot_sha = {n: file_sha(out / n) for n in shots_ok if (out / n).is_file()}

    bug_const_text = dict(re.findall(r'public const string (Bug\dName) = "([^"]+)";', (HERE / 'NcConst.cs').read_text(encoding='utf-8')))
    expected_bug_names = [bug_const_text[f'Bug{i}Name'] for i in (1, 2, 3, 4)]

    protection_ok = (status == 0 and exited and receipt.get('exit_code') == 0 and summary_ok and
                     ok_saves and private_saves_unchanged and private_lib_unchanged and real_bp_unchanged and
                     source_save_files_unchanged and private_dlls_unchanged and not private_plugin.exists() and
                     len(build_stamps) == 1 and all(shots_ok.values()))

    soak_sec_actual = float(metrics.get('soakWallSeconds', '0') or 0)
    tick_delta = int(metrics.get('gameTickDelta', '0') or 0)
    soak_ok = soak_sec_actual >= 35 and tick_delta > 0 and metrics.get('expectMinEntitiesPass') == '1'

    clean_ok = (status == 0 and exited and receipt.get('exit_code') == 0 and summary_ok and fail_count == 0 and
                pass_count >= 20 and protection_ok and soak_ok and hotkey_warn_spam == 0)
    bugs_ok = (status == 0 and exited and receipt.get('exit_code') == 0 and summary_ok and protection_ok and
               set(fail_names) == set(expected_bug_names) and len(fail_names) == 4)
    accepted = bugs_ok if args.expect_bugs else clean_ok

    receipt.update(
        probe_summary=f'pass={pass_count} fail={fail_count}', probe_pass=pass_count, probe_fail=fail_count,
        fail_names=fail_names, fail_details=fail_lines[:40], summary_consistent=summary_ok,
        pass_sample=pass_names[:25],
        saves_unchanged=ok_saves, private_saves_unchanged=private_saves_unchanged,
        private_blueprint_unchanged=private_lib_unchanged, real_blueprint_manifest_unchanged=real_bp_unchanged,
        real_blueprint_file_count=real_bp_files_after,
        source_save_files_unchanged=source_save_files_unchanged, private_dlls_unchanged=private_dlls_unchanged,
        build=build_stamps[0].lower() if len(build_stamps) == 1 else None,
        real_metrics=metrics, soak_wall_seconds=soak_sec_actual, soak_game_tick_delta=tick_delta, soak_ok=soak_ok,
        hotkey_warning_count=hotkey_warn_spam, shots_ok=shots_ok, shot_sha256=shot_sha,
        exited_naturally=exited, accepted=accepted, elapsed_sec=round(time.monotonic() - start, 1),
    )
    probe.write_json(out / 'run-info.json', receipt)
    keys = ('scenario', 'out', 'request', 'accepted', 'probe_summary', 'build', 'dll_sha256', 'soak_wall_seconds',
            'soak_game_tick_delta', 'saves_unchanged', 'private_saves_unchanged', 'private_blueprint_unchanged',
            'real_blueprint_manifest_unchanged', 'exited_naturally', 'fail_names')
    print(json.dumps({k: receipt[k] for k in keys}, ensure_ascii=False, indent=2), flush=True)
    if fail_lines and not args.expect_bugs:
        print('FAIL DETAILS:\n' + '\n'.join(fail_lines[:30]), flush=True)
    if 'error' in receipt:
        print('BLOCK ERROR:', receipt['error'], flush=True)
    return accepted


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--scenario', choices=('s1-pure', 's1-fulltest', 's2-large', 'all'))
    parser.add_argument('--preflight', action='store_true')
    parser.add_argument('--confirm-single-launch', action='store_true')
    parser.add_argument('--dll', help='candidate BlueprintPlus.dll')
    parser.add_argument('--probe-dll', help='prebuilt combined BlueprintPlus.RealSaveProbe.dll')
    parser.add_argument('--build-probe', action='store_true', help='rebuild combined probe from base + A + B sources')
    parser.add_argument('--expect-bugs', action='store_true')
    parser.add_argument('--out-tag')
    parser.add_argument('--out-root')
    parser.add_argument('--expected-dll-sha256', type=sha_pin)
    parser.add_argument('--expected-probe-sha256', type=sha_pin)
    parser.add_argument('--isolation', choices=('original', 'low-mic'), default='low-mic')
    args = parser.parse_args()

    if not args.preflight and not args.confirm_single_launch:
        parser.error('a live run requires --confirm-single-launch')

    candidate = Path(args.dll).resolve() if args.dll else (MOD / 'bin' / 'Release' / 'netstandard2.1' / 'BlueprintPlus.dll').resolve()
    default_probe = BUILD_ROOT / 'bin' / 'Release' / 'netstandard2.1' / PROBE_DLL_NAME
    if args.build_probe or not default_probe.is_file():
        test_dll = build_real_probe()
    else:
        test_dll = Path(args.probe_dll).resolve() if args.probe_dll else default_probe
    candidate_sha, probe_sha = probe.sha(candidate), probe.sha(test_dll)
    if args.expected_dll_sha256 and candidate_sha != args.expected_dll_sha256:
        raise SystemExit(f'Candidate SHA mismatch: {candidate_sha}')
    if args.expected_probe_sha256 and probe_sha != args.expected_probe_sha256:
        raise SystemExit(f'Probe SHA mismatch: {probe_sha}')
    print(f'RealSaveProbe combined probe: {test_dll} sha256={probe_sha}; candidate={candidate_sha}', flush=True)

    h = batch.load_harness()
    common = {'candidate': candidate, 'test_dll': test_dll, 'candidate_sha': candidate_sha, 'probe_sha': probe_sha}
    scenarios = ('s1-pure', 's1-fulltest', 's2-large') if args.scenario in (None, 'all') else (args.scenario,)
    if not args.preflight and not args.scenario:
        parser.error('--scenario is required for a live run')
    results = {}
    for sc in scenarios:
        results[sc] = run_one(sc, args, h, common)
    print('SCENARIO_RESULTS ' + json.dumps(results), flush=True)
    return 0 if all(results.values()) else 2


if __name__ == '__main__':
    raise SystemExit(main())

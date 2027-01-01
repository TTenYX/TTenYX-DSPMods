"""Run one fenced ItemExchanger probe with DSP Mod Save but without DSPCore.
The fixture and save round trip are private; no retry or R2 writes."""
import hashlib
import importlib.util
import json
import re
import struct
import zipfile
from pathlib import Path

HERE = Path(__file__).resolve().parent
MOD = HERE.parents[1]
VERSION = json.loads((MOD / 'manifest.json').read_text(encoding='utf-8'))['version_number']
PACKAGE = MOD / f'dist/ItemExchanger-{VERSION}.zip'
PACKAGE_FILES = {'ItemExchanger.dll', 'manifest.json', 'icon.png', 'README.md', 'README.en.md', 'CHANGELOG.md'}
DEPENDENCY = Path('CommonAPI-DSPModSave/DSPModSave.dll')
GUID = 'TTenYX.DSP.ItemExchanger'
LEGACY_GUID = 'TTenYX.DSP.FlowTradeMeter'


def shared_runner():
    # Prefer the local checkout; sparse worktrees can reuse the canonical
    # workspace checkout. The launcher is shared with DarkFogTarget.
    roots = (MOD.parent, *(parent / '1.我的MOD' for parent in MOD.parents))
    for root in roots:
        if not (root / 'SorterReverser/tools/run-isolated-test.py').is_file():
            continue
        for folder in ('HiveTarget', 'DarkFogTarget'):
            path = root / folder / 'tests/Live/run_isolated.py'
            if path.is_file():
                return path, folder.upper()
    raise FileNotFoundError('No shared HiveTarget/DarkFogTarget isolated launcher and SorterReverser write fence')


base, prefix = shared_runner()
spec = importlib.util.spec_from_file_location('private_replicator_test', base)
live = importlib.util.module_from_spec(spec)
spec.loader.exec_module(live)
live.__doc__ = __doc__
live.ROOT = Path('X:/ItemExchanger-Isolated')
live.HERE, live.MOD = HERE, MOD
live.MAIN = MOD / live.BUILD / 'ItemExchanger.dll'
live.PROBE = HERE / live.BUILD / 'ItemExchanger.Live.dll'
live.SHOTS = (
    'replicator-off', 'replicator-empty', 'replicator-empty-item', 'replicator-tween-open-mid',
    'replicator-tween-open-end', 'replicator-normal', 'replicator-help-tooltip',
    'replicator-nonmultiple', 'replicator-poor', 'replicator-hover', 'replicator-press',
    'replicator-off-selected', 'replicator-unlisted', 'replicator-locked', 'replicator-paused',
    'replicator-input-focus', 'replicator-tween-close-mid', 'replicator-sandbox-batch',
    'replicator-sandbox-direct-off', 'replicator-en', 'replicator-help-tooltip-en',
    'replicator-price-tier-white', 'replicator-price-tier-green', 'replicator-price-tier-blue',
    'replicator-price-tier-purple', 'replicator-price-tier-red', 'replicator-price-tier-orange',
    'replicator-price-tier-gold', 'monitor-price-tier-green', 'monitor-price-tier-gold',
    'monitor-layout-a-english', 'monitor-layout-a-idle', 'monitor-layout-a-empty-generate-shot', 'monitor-layout-a-off-sandbox',
    'monitor-header-speaker-shot',
    'monitor-cycle-exchange-poor', 'monitor-cycle-exchange-affordable', 'monitor-cycle-help-moved',
    'monitor-cycle-tip-auto', 'monitor-cycle-tip-period', 'monitor-cycle-tip-amount',
)

REQUIRED = frozenset((
    'fixed-world', 'isolated-pinned-binaries', 'loaded-monitor-keys', 'native-craft-mode',
    'native-craft-over-10', 'native-multiplier-10', 'native-multiplier-past-10',
    'old-shop-objects-absent', 'old-shop-removed', 'old-shop-types-removed',
    'replicator-button-color-restored', 'replicator-close-empty-end', 'replicator-empty',
    'replicator-empty-item', 'replicator-empty-item-tab', 'replicator-empty-state',
    'replicator-en', 'replicator-en-labels', 'replicator-en-native-localizer',
    'replicator-free-form-quantity', 'replicator-help-button-ready',
    'replicator-help-tip-dismiss', 'replicator-help-tip-en-dismiss',
    'replicator-help-tip-en-shown', 'replicator-help-tip-zh-shown', 'replicator-help-tooltip',
    'replicator-help-tooltip-en', 'replicator-hover', 'replicator-hover-press-no-trade',
    'replicator-hover-transition', 'replicator-input-antimisfire',
    'replicator-input-blur-reverts-invalid', 'replicator-input-focus',
    'replicator-input-focus-state', 'replicator-layout-aligned', 'replicator-locked',
    'replicator-locked-quote', 'replicator-locked-restored',
    'replicator-native-controls-unmoved', 'replicator-nonmultiple', 'replicator-normal',
    'replicator-normal-buy', 'replicator-normal-quote-ready', 'replicator-normal-stable',
    'replicator-off', 'replicator-off-base', 'replicator-off-selected', 'replicator-paused',
    'replicator-paused-no-trade', 'replicator-poor', 'replicator-poor-disabled-colors',
    'replicator-poor-quote', 'replicator-poor-recovered', 'replicator-press',
    'replicator-press-transition', 'replicator-recipe-quantity',
    'replicator-recipe-step-minus', 'replicator-recipe-step-plus',
    'replicator-reselect-restores', 'replicator-resumed-ready', 'replicator-sandbox-batch',
    'replicator-sandbox-batch-buy', 'replicator-sandbox-batch-quote',
    'replicator-sandbox-direct-off', 'replicator-sandbox-direct-off-buy',
    'replicator-sandbox-direct-off-poor', 'replicator-sandbox-direct-off-quote',
    'replicator-sandbox-free-form-batch', 'replicator-sandbox-free-form-buy',
    'replicator-switch-glides-not-snaps', 'replicator-toggle-label-white',
    'replicator-toggle-off', 'replicator-toggle-off-again',
    'replicator-toggle-preserves-quantity', 'replicator-tween-close-mid',
    'replicator-tween-close-mid-state', 'replicator-tween-open-end',
    'replicator-tween-open-end-state', 'replicator-tween-open-mid',
    'replicator-tween-open-mid-state', 'replicator-unlisted', 'replicator-unlisted-quote',
    'replicator-zh-restored',
    'replicator-price-tier-white-color', 'replicator-price-tier-white', 'replicator-price-tier-green-color',
    'replicator-price-tier-green', 'replicator-price-tier-blue-color', 'replicator-price-tier-blue',
    'replicator-price-tier-purple-color', 'replicator-price-tier-purple', 'replicator-price-tier-red-color',
    'replicator-price-tier-red', 'replicator-price-tier-orange-color', 'replicator-price-tier-orange',
    'replicator-price-tier-gold-color', 'replicator-price-tier-gold', 'monitor-price-tier-green-color',
    'monitor-price-tier-green', 'monitor-price-tier-gold-color', 'monitor-price-tier-gold',
    'dspcore-not-loaded', 'private-native-save', 'private-save-no-cross-world-state', 'private-save-roundtrip',
    'monitor-coreoff-fixture', 'monitor-coreoff-component-reuse', 'monitor-coreoff-fixture-restored',
    'monitor-coreoff-normal-off', 'monitor-coreoff-normal-enable-idle', 'monitor-coreoff-consume-preset',
    'monitor-coreoff-no-power', 'monitor-coreoff-consume-paid', 'monitor-coreoff-filter-blocked',
    'monitor-coreoff-empty-filter-consume', 'monitor-coreoff-unpriced-consume', 'monitor-coreoff-generate-preset',
    'monitor-coreoff-empty-filter-generate', 'monitor-coreoff-unpriced-generate', 'monitor-coreoff-poor-generate',
    'monitor-coreoff-generate-paid', 'monitor-coreoff-fill-and-block', 'monitor-coreoff-normal-disable',
    'monitor-coreoff-sandbox-native-off', 'monitor-coreoff-sandbox-native-free', 'monitor-coreoff-sandbox-mod-idle',
    'monitor-coreoff-sandbox-presets', 'monitor-coreoff-sandbox-no-free-exchange', 'monitor-coreoff-sandbox-custom-edited',
    'monitor-coreoff-sandbox-switch-keeps-settings', 'monitor-coreoff-sandbox-reopen-keeps-settings',
    'monitor-layout-a-english-content', 'monitor-layout-a-english', 'monitor-layout-a-idle-content', 'monitor-layout-a-idle',
    'monitor-layout-a-off-zh', 'monitor-layout-a-off-en', 'monitor-layout-a-controls-raycast', 'monitor-layout-a-native-filter-picker',
    'monitor-layout-a-empty-recycle', 'monitor-layout-a-empty-generate', 'monitor-layout-a-empty-generate-shot',
    'monitor-layout-a-metric-values', 'monitor-layout-a-native-restored', 'monitor-layout-a-sandbox-restored', 'monitor-layout-a-off-sandbox',
    'monitor-header-zh-band', 'monitor-header-en-band', 'monitor-header-off-band',
    'monitor-header-speaker-band', 'monitor-header-speaker-shot',
    'monitor-cycle-top-only-keeps-settings', 'monitor-cycle-idle-period-edit',
    'monitor-cycle-offscreen-legacy', 'monitor-cycle-ui-lock', 'monitor-cycle-amount-edit',
    'monitor-cycle-stop-unlocks', 'monitor-cycle-native-save-no-sidecar', 'monitor-cycle-native-save-roundtrip',
    'monitor-cycle-switch-off', 'monitor-cycle-switch-on', 'monitor-cycle-price-padding', 'monitor-cycle-active-control-rays',
    'monitor-cycle-balance-initial-poor', 'monitor-cycle-balance-exact-price', 'monitor-cycle-balance-affordable',
    'monitor-cycle-balance-crosses-back', 'monitor-cycle-exchange-en',
    'monitor-cycle-tip-auto-zh', 'monitor-cycle-tip-auto-en', 'monitor-cycle-tip-period-zh', 'monitor-cycle-tip-period-en',
    'monitor-cycle-tip-amount-zh', 'monitor-cycle-tip-amount-en', 'monitor-cycle-help-anchored',
    'monitor-cycle-help-follows-visible', 'monitor-cycle-help-reenter', 'monitor-cycle-help-scale',
    'monitor-cycle-help-screen-edge', 'monitor-cycle-help-closed', 'monitor-cycle-tip-restore-originals',
    'monitor-cycle-tip-native-rendered', 'monitor-cycle-visual-fixture-restored',
    'monitor-cycle-exchange-poor', 'monitor-cycle-exchange-affordable', 'monitor-cycle-help-moved',
    'monitor-cycle-tip-auto', 'monitor-cycle-tip-period', 'monitor-cycle-tip-amount',
))
prepare_base, collect_base = live.prepare, live.collect


def verify_package(h, expected_main):
    h.no_reparse_ancestors(PACKAGE)
    h.regular(PACKAGE, single_link=True)
    digest = h.sha(PACKAGE)
    with zipfile.ZipFile(PACKAGE) as z:
        names = z.namelist()
        h.need(len(names) == len(PACKAGE_FILES) and set(names) == PACKAGE_FILES, 'Expected a complete flat R2 pack')
        manifest = json.loads(z.read('manifest.json'))
        h.need(manifest['name'] == 'ItemExchanger' and manifest['version_number'] == VERSION and
               set(manifest['dependencies']) == {'xiaoye97-BepInEx-5.4.17', 'CommonAPI-DSPModSave-1.2.2'},
               'Expected independent DSP Mod Save dependency and no DSPCore')
        h.need(hashlib.sha256(z.read('ItemExchanger.dll')).hexdigest() == expected_main, 'Candidate zip and DLL differ')
    h.need(h.sha(PACKAGE) == digest, 'Package changed during verification')
    return digest


def prepare(h, win, run, game, test, sid, rec):
    rec['package_sha256'] = verify_package(h, rec['main_sha256'])
    env = prepare_base(h, win, run, game, test, sid, rec)
    plugins = run.bep / 'plugins'
    prepared = h.load_json(run.prepared)
    files = prepared['files']
    for kind, folder in [('main', 'TTenYX-ItemExchanger'), ('selftest', 'ItemExchanger.Live')]:
        path = getattr(run, kind)
        path.parent.rename(plugins / folder)
        dest = plugins / folder / path.name
        setattr(run, kind, dest)
        files[dest.relative_to(run.root).as_posix()] = files.pop(path.relative_to(run.root).as_posix())
    for name in ['RUN', 'MAIN', 'PROBE', 'GAME']:
        env['IEX_' + name] = env.pop(prefix + '_' + name)
    rec['game_sha256'] = env['IEX_GAME']
    source = Path('D:/Game/DSP/Dyson Sphere Program/Save/MOD测试存档')
    rec['fixture'] = {}
    for ext in ['.dsv', '.moddsv']:
        file = '物品兑换器' + ext
        dest = Path(rec['save_folder']) / file
        rec['fixture'][file] = files[dest.relative_to(run.root).as_posix()] = h.copy_bytes(source / file, dest)
    dep = plugins / DEPENDENCY
    dep.parent.mkdir()
    rec['dependency'] = env['IEX_SAVEMOD'] = h.copy_bytes(test / 'BepInEx/plugins' / DEPENDENCY, dep)
    files[dep.relative_to(run.root).as_posix()] = rec['dependency']
    h.need(set(plugins.rglob('*.dll')) == {run.main, run.selftest, dep} and
           not any((run.bep / 'patchers').rglob('*.dll')) and
           not any('dspcore' in Path(p).name.casefold() for p in files), 'Unexpected DSPCore or other private plugins')
    h.set_json(run.prepared, dict(prepared, **rec, files=files))
    return env


def read_ledger(h, file, guid, only_guid=False):
    # DSP Mod Save v1: magic, version, five reserved int64s, count, index, payloads.
    h.regular(file, single_link=True)
    h.need(51 <= file.stat().st_size <= 1024**2, 'Unexpected fixture sidecar size')
    raw = file.read_bytes()
    magic, version, entries = struct.unpack_from('<3si40xi', raw)
    h.need(magic == b'MOD' and version == 1 and 0 < entries <= 64, 'Invalid .moddsv header')
    pos = 51
    index = {}
    for _ in range(entries):
        h.need(pos < len(raw), 'Truncated .moddsv index')
        # GUIDs in these fixtures are ASCII and shorter than 128 bytes.
        n = raw[pos]
        pos += 1
        h.need(0 < n < 128 and pos + n + 16 <= len(raw), 'Invalid .moddsv index string')
        name = raw[pos:pos+n].decode('ascii')
        h.need(name not in index, 'Duplicate .moddsv key')
        index[name] = struct.unpack_from('<qq', raw, pos + n)
        pos += n + 16
    h.need(guid in index and (not only_guid or set(index) == {guid}) and
           all(pos <= start <= end <= len(raw) for start, end in index.values()), 'Invalid .moddsv index ranges or GUID')
    start, end = index[guid]
    h.need(start + 14 <= end, 'Truncated ItemExchanger ledger')
    v, points, nkeys = struct.unpack_from('<Hqi', raw, start)
    h.need(v == 1 and 0 <= nkeys <= 1024 and start + 14 + 8 * nkeys == end, 'Invalid ItemExchanger ledger payload')
    keys = struct.unpack_from(f'<{nkeys}q', raw, start + 14)
    return points, list(keys)


def verify_round_trip(h, run, rec, fields, log):
    save = Path(rec['save_folder'])
    stem = 'iex-core-off-' + run.request
    expected = {stem + '.dsv': fields['roundtrip_native_sha256'],
                stem + '.moddsv': fields['roundtrip_sidecar_sha256'],
                stem + '-no-sidecar.dsv': fields['roundtrip_no_sidecar_sha256']}
    actual_files = {p.relative_to(save).as_posix() for p in h.all_files(save) if p.suffix.lower() in ('.dsv', '.moddsv')}
    h.need(actual_files == set(rec['fixture']) | set(expected), 'Unexpected private save side effects')
    for name, digest in expected.items():
        h.regular(save / name, single_link=True)
        h.need(h.sha(save / name) == digest, 'Round-trip fixture changed: ' + name)
    h.need(expected[stem + '.dsv'] == expected[stem + '-no-sidecar.dsv'], 'Controls must use the same native save')
    points, keys = read_ledger(h, save / (stem + '.moddsv'), GUID, only_guid=True)
    h.need(points == 314159 and keys == [int(k) for k in fields['roundtrip_enabled_keys'].split(',')] and
           len(keys) >= 1 and len(keys) == len(set(keys)), 'New GUID ledger differs from the probe')
    old_points, old_keys = read_ledger(h, save / '物品兑换器.moddsv', LEGACY_GUID)
    h.need(log.count(f'migrated save data from legacy GUID {LEGACY_GUID}; balance={old_points}; enabledMonitors={len(old_keys)}') == 1 and
           f'File has mod {GUID} save data starting from' in log and
           f'{stem}-no-sidecar: Game mod save not exist' in log and set(old_keys) != set(keys),
           'Missing legacy/blank/new-GUID load evidence')
    rec.update(roundtrip=dict(guid=GUID, points=points, keys=keys, files=expected,
                              legacy_guid=LEGACY_GUID, legacy_points=old_points, legacy_keys=old_keys))


def verify_shot(h, shot, report_line):
    h.regular(shot, single_link=True)
    with shot.open('rb') as file:
        header = file.read(24)
        file.seek(-12, 2)
        trailer = file.read(12)
    h.need(len(header) == 24 and header[:16] == b'\x89PNG\r\n\x1a\n\0\0\0\rIHDR' and trailer[4:8] == b'IEND' and
           shot.stat().st_size > 10240, 'Incomplete PNG: ' + shot.name)
    width, height = struct.unpack('>II', header[16:24])
    h.need((width, height) == (1600, 900) and report_line == f'screen={width}x{height}',
           'Screenshot does not match full-screen report: ' + shot.name)


def check_muted_period_pixels(h, shot, detail):
    # A glow shader can flatten a nominal grey tint to solid white; check the frame itself.
    from statistics import median
    from PIL import Image
    match = re.search(r'periodFillTopDown=((?:[0-9]+\.[0-9]+,){3}[0-9]+\.[0-9]+);', detail)
    h.need(match is not None, 'Missing locked period fill geometry')
    x, y, w, height = map(float, match[1].split(','))
    h.need(0 <= x < x + w <= 1600 and 0 <= y < y + height <= 900 and w >= 80 and height >= 4,
           'Invalid locked period fill rectangle')
    bounds = round(x + .25*w), round(y + .30*height), round(x + .75*w), round(y + .70*height)
    with Image.open(shot) as png:
        sample = png.crop(bounds).convert('RGB')
        px = tuple(sample.getpixel((i, j)) for i in range(sample.width) for j in range(sample.height))
    rgb = [int(median(c)) for c in zip(*px)]
    h.need(45 <= rgb[0] <= rgb[1] <= rgb[2] <= 220 and rgb[2] - rgb[0] >= 10,
           'Locked period fill is not muted grey-blue: ' + str(rgb))
    return rgb


def verify(h, run, rec):
    log = run.beplog.read_text(encoding='utf-8-sig', errors='replace')
    playerlog = run.playerlog.read_text(encoding='utf-8-sig', errors='replace')
    combined_log = log + '\n' + playerlog
    report = run.evidence / 'selftest.log'
    lines = report.read_text(encoding='utf-8-sig').splitlines()
    for key in ('request', 'pid', 'main_sha256', 'self_sha256', 'game_sha256'):
        h.need(f'{key}={rec[key]}' in lines, 'identity mismatch: ' + key)
    h.need(f'dependency_sha256={rec["dependency"]}' in lines, 'DSP Mod Save identity mismatch')
    rows = [line[5:].split(' :: ', 1) for line in lines if line.startswith('PASS ')]
    h.need(all(len(row) == 2 for row in rows), 'Malformed assertions in selftest.log')
    passed = dict(rows)
    passes = len(rows)
    missing = sorted(REQUIRED.difference(passed))
    extra = sorted(passed.keys() - REQUIRED)
    failed = [line.split(' :: ', 1)[0][5:] for line in lines if line.startswith('FAIL ')]
    h.need(not (missing or extra or failed) and len(passed) == passes and
           lines[-1:] == [f'SUMMARY PASS={passes} FAIL=0'],
           f'see selftest.log; failed={failed}; missing={missing}; extra={extra}')
    stamp = next(line.split('=')[1] for line in lines if line.startswith('build='))
    h.need(re.fullmatch('[0-9a-f]{8}', stamp) and log.count(f'ItemExchanger v{VERSION} ready; build=' + stamp) == 1 and
           not re.search(r'ItemExchanger: .*failed|\b\w+Exception\b|Crash!!!|\[Error\s*:\s*(?:DSP Mod Save|ItemExchanger)', combined_log),
           'see LogOutput.log and Player.log')
    loaded_plugins = re.findall(r'\[Info\s*:\s*BepInEx\] Loading \[([^\r\n]+)\]', log)
    h.need(loaded_plugins == ['DSP Mod Save 1.2.2', f'ItemExchanger {VERSION}', 'ItemExchanger.Live 0.1.0'] and
           '1 patcher plugin loaded' in log and not re.search(r'dspcore', log, re.I), 'Unexpected plugin or preloader in live log')
    rec.update(dspcore_loaded=False, loaded_plugins=loaded_plugins)
    h.need(h.sha(run.main) == rec['main_sha256'] == h.sha(live.MAIN) and
           h.sha(run.selftest) == rec['self_sha256'] == h.sha(live.PROBE) and
           h.sha(run.bep / 'plugins' / DEPENDENCY) == rec['dependency'] and
           verify_package(h, rec['main_sha256']) == rec['package_sha256'], 'build or package changed')
    for path, sha in rec['fixture'].items():
        h.need(h.sha(Path(rec['save_folder']) / path) == sha, 'fixture changed')
    fields = dict(line.split('=', 1) for line in lines if re.match(r'^[a-z_0-9]+=', line))
    verify_round_trip(h, run, rec, fields, log)
    shots = [run.evidence / (name + '.png') for name in live.SHOTS]
    for shot in shots:
        verify_shot(h, shot, passed[shot.stem])
    rec['locked_period_screen_rgb'] = check_muted_period_pixels(h, run.evidence / 'monitor-cycle-exchange-poor.png',
        passed['monitor-cycle-active-control-rays'])
    rec.update(build=stamp, passes=passes, report=h.sha(report), screenshots={shot.name: h.sha(shot) for shot in shots})


def collect(h, win, run, out, rec, game, test, before):
    try:
        collect_base(h, win, run, out, rec, game, test, before)
    finally:
        if rec.get('private_plugins_removed') and 'dependency' in rec:
            dep = run.bep / 'plugins' / DEPENDENCY
            rec['private_plugins_removed'] = False
            h.under_root(dep, run.root)
            h.regular(dep, single_link=True)
            h.need(h.sha(dep) == rec['dependency'], 'Changed private dependency; not deleting')
            dep.unlink()
            dep.parent.rmdir()
            rec['private_plugins_removed'] = True
        if rec.get('exit_code') == 0 and 'roundtrip' in rec:
            for name, sha in rec['roundtrip']['files'].items():
                path = Path(rec['save_folder']) / name
                h.under_root(path, run.root)
                h.regular(path, single_link=True)
                h.need(h.sha(path) == sha, 'Changed round-trip file; not deleting')
                path.unlink()
            rec['roundtrip']['temporary_saves_removed'] = True


if __name__ == '__main__':
    live.prepare, live.verify, live.collect = prepare, verify, collect
    raise SystemExit(live.main())

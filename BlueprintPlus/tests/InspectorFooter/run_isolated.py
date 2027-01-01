"""Build the native blueprint footer regression in scratch, using the reviewed LiveProbe sandbox."""
from __future__ import annotations

import argparse
import hashlib
from pathlib import Path
import shutil
import subprocess
import sys
from tempfile import mkdtemp
import xml.etree.ElementTree as ET


HERE = Path(__file__).resolve().parent
MOD = HERE.parents[1]
SUITE = HERE.parent / 'LiveProbe'
PROJECT = 'BlueprintPlus.LiveProbe.csproj'
FOOTER = 'LiveProbePlugin.FooterFallback.cs'
LAYOUT_SHOTS = ('blueprint-browser-layout-top.png', 'blueprint-browser-layout-logistics.png', 'blueprint-browser-layout-keys.png')
LAYOUT_WITNESSES = {
    'layout_idle': 'quick inspector newly created tiles start transparent',
    'layout_inputs': 'quick inspector native fields retain their original hit targets',
    'layout_skins': 'quick inspector refresh leaves only passive thin dividers',
    'layout_backdrop': 'quick inspector browser keeps its native translucent backing',
    'layout_order': 'quick inspector sections follow the confirmed order',
    'layout_size': 'quick inspector width and height share a compact column',
    'layout_size_controls': 'quick inspector size controls stay reachable after logistics',
    'layout_anchors': 'quick inspector anchor grid preserves nine distinct targets',
    'layout_facilities': 'quick inspector first page shows eight facilities and a full recipe row',
    'layout_tiles': 'quick inspector eleven two-column slots and twenty markers remain clickable',
    'layout_modes': 'quick inspector logistics modes use the original supply demand and storage base colours',
    'layout_limits': 'quick inspector every slot shows 16-point digits with a caption to their left',
    'layout_shortcuts': 'quick inspector fifteen unboxed shortcuts align with descriptions',
    'layout_groups': 'quick inspector key rows leave two group breaks',
    'layout_shortcut_title': 'quick inspector renames the shortcut section',
    'layout_share': 'quick inspector share commands clear the key legend and fixed footer',
    'layout_folding': 'quick inspector folding and reopening preserves keys and dividers',
    'layout_restore': 'quick inspector restores private selection and pooled rows',
}


def replace_one(text, anchor, replacement):
    if text.count(anchor) != 1:
        raise ValueError(f'LiveProbe source contract changed: {anchor!r}')
    return text.replace(anchor, replacement, 1)


def sha(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


def prepare():
    work = MOD.parents[1] / '.work' / 'blueprintplus-inspector-footer'
    work.mkdir(parents=True, exist_ok=True)
    scratch = Path(mkdtemp(prefix='probe-', dir=work))
    project_text = (SUITE / PROJECT).read_text(encoding='utf-8-sig')
    for node in ET.fromstring(project_text).findall('./ItemGroup/Compile'):
        source = Path(node.attrib['Include'])
        if source.name != str(source) or source.suffix != '.cs':
            raise ValueError(f'Unsupported LiveProbe source path: {source}')
        shutil.copyfile(SUITE / source, scratch / source)
    project_text = replace_one(project_text, r'$(MSBuildThisFileDirectory)..\..\..\..\.work\offline-feed',
                               str(MOD.parents[1] / '.work' / 'offline-feed'))
    include = '<Compile Include="LiveProbePlugin.QuickTopEdge.cs" />'
    project_text = replace_one(project_text, include, include + f'\n    <Compile Include="{FOOTER}" />')
    (scratch / PROJECT).write_text(project_text, encoding='utf-8')
    shutil.copyfile(HERE / FOOTER, scratch / FOOTER)
    quick = scratch / 'LiveProbePlugin.QuickBlueprint.cs'
    anchor = '                QuickSnapshots(shelf, a, b, pathA);'
    call = '                foreach (int frames in FooterFallbackChecks(game, pathA, pathB, belt, pole)) yield return frames;\n'
    quick.write_text(replace_one(quick.read_text(encoding='utf-8-sig'), anchor, call + anchor), encoding='utf-8')
    subprocess.run(['dotnet', 'build', str(scratch / PROJECT), '-c', 'Release', '-t:Rebuild', '-m:1',
                    '-p:UseSharedCompilation=false', '-p:NuGetAudit=false', '--ignore-failed-sources'],
                   cwd=MOD, check=True, timeout=120)
    return scratch / 'bin' / 'Release' / 'netstandard2.1'


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    mode = parser.add_mutually_exclusive_group(required=True)
    mode.add_argument('--build-only', action='store_true', help='compile out of tree; never start the game')
    mode.add_argument('--confirm-single-launch', action='store_true', help='one isolated launch; never closes another DSPGAME')
    parser.add_argument('--expected-dll-sha256', help='reviewed main build SHA-256; required for a live run')
    parser.add_argument('--replay-blueprint', type=Path)
    parser.add_argument('--screenshot-size', choices=('1600x900', '3200x1800'), default='1600x900',
                        help='native game resolution for the isolated launch and its screenshots')
    args = parser.parse_args()
    pin = (args.expected_dll_sha256 or '').lower()
    if not args.build_only and (len(pin) != 64 or any(c not in '0123456789abcdef' for c in pin)):
        parser.error('a live run requires the reviewed --expected-dll-sha256')

    try:
        dll_dir = prepare()
        probe_pin = sha(dll_dir / 'BlueprintPlus.LiveProbe.dll')
        print(f'Footer probe: {dll_dir} sha256={probe_pin}', flush=True)
        if args.build_only:
            return 0
        # Start only via the existing private-save / low-integrity harness.
        sys.path.insert(0, str(SUITE))
        import run_isolated_batch_probe as runner
        runner.probe.BUILD = dll_dir
        runner.probe.OUT = HERE / 'out'
        runner.SCREEN_WIDTH, runner.SCREEN_HEIGHT = (int(v) for v in args.screenshot_size.split('x'))
        runner.SANDBOX_ENABLE_DSPCORE_FROM_OLD = True
        runner.UI_FIXTURE_DEFAULTS.update(ShowKeyHints='true', SizeAnchorEditing='true')
        runner.QUICK_CHECKS += 25 + len(LAYOUT_WITNESSES)
        runner.QUICK_SHOTS = (*runner.QUICK_SHOTS, 'blueprint-browser-footer.png', 'blueprint-browser-footer-logistics.png',
                              'blueprint-browser-inspector-hover.png', 'blueprint-browser-inspector-tooltip.png',
                              'blueprint-browser-inspector-logistics-tooltip.png', 'blueprint-browser-inspector-hint-tooltip.png',
                              *LAYOUT_SHOTS)
        runner.QUICK_WITNESSES.update(LAYOUT_WITNESSES)
        runner.QUICK_WITNESSES.update(
            footer_delete='quick footer full grid delete-button',
            footer_save='quick footer full grid save-changes-button',
            footer_clip='quick footer native viewport clips above both buttons',
            footer_wheel='quick footer body scrolls and the upper buttons are reachable afterward',
            footer_station='quick footer station fixture exposes native logistics rows',
            footer_station_clip='quick footer station logistics content is clipped above the native buttons',
            footer_station_hits='quick footer station rows do not intercept any native button samples',
        )
        sys.argv = [str(SUITE / 'run_isolated_batch_probe.py'), '--confirm-single-launch', '--quick-blueprint',
                    '--expected-dll-sha256', pin, '--expected-probe-sha256', probe_pin]
        if args.replay_blueprint:
            sys.argv.extend(('--replay-blueprint', str(args.replay_blueprint.resolve())))
        return runner.main()
    except (OSError, ValueError, KeyError, ET.ParseError, subprocess.SubprocessError) as exc:
        print(f'FOOTER PROBE BLOCKED: {exc}', file=sys.stderr)
        return 2


if __name__ == '__main__':
    raise SystemExit(main())

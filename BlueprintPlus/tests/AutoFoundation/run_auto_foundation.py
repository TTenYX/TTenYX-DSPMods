"""Run the focused Space auto-foundation vein-burial probe in the reviewed sandbox."""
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
EXTRA = 'LiveProbePlugin.AutoFoundation.cs'
EXTRA_CHECKS = 22


def replace_one(text, anchor, replacement):
    if text.count(anchor) != 1:
        raise ValueError(f'LiveProbe source contract changed: {anchor!r}')
    return text.replace(anchor, replacement, 1)


def sha(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


def prepare():
    work = MOD.parents[1] / '.work' / 'blueprintplus-auto-foundation'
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
    project_text = replace_one(project_text, include, include + f'\n    <Compile Include="{EXTRA}" />')
    (scratch / PROJECT).write_text(project_text, encoding='utf-8')
    shutil.copyfile(HERE / EXTRA, scratch / EXTRA)
    main = scratch / 'LiveProbePlugin.cs'
    anchor = ('                        RunBatchSettingsChecks();\n'
              '                        if (_batchShotTool != null) { _stage = 26; _frames = 0; return; }')
    replacement = ('                        RunBatchSettingsChecks();\n'
                   '                        RunAutoFoundationChecks();\n'
                   '                        RunAutoFoundationCollisionChecks();\n'
                   '                        if (_batchShotTool != null) { _stage = 26; _frames = 0; return; }')
    main.write_text(replace_one(main.read_text(encoding='utf-8-sig'), anchor, replacement), encoding='utf-8')
    subprocess.run(['dotnet', 'build', str(scratch / PROJECT), '-c', 'Release', '-t:Rebuild', '-m:1',
                    '-p:UseSharedCompilation=false', '-p:NuGetAudit=false', '--ignore-failed-sources'],
                   cwd=MOD, check=True, timeout=180)
    return scratch / 'bin' / 'Release' / 'netstandard2.1'


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    mode = parser.add_mutually_exclusive_group(required=True)
    mode.add_argument('--build-only', action='store_true', help='compile out of tree; never start the game')
    mode.add_argument('--confirm-single-launch', action='store_true', help='one isolated launch; never closes another DSPGAME')
    parser.add_argument('--expected-dll-sha256', help='reviewed main build SHA-256; required for a live run')
    args = parser.parse_args()
    pin = (args.expected_dll_sha256 or '').lower()
    if not args.build_only and (len(pin) != 64 or any(c not in '0123456789abcdef' for c in pin)):
        parser.error('a live run requires the reviewed --expected-dll-sha256')

    try:
        dll_dir = prepare()
        probe_pin = sha(dll_dir / 'BlueprintPlus.LiveProbe.dll')
        print(f'Auto-foundation probe: {dll_dir} sha256={probe_pin}', flush=True)
        if args.build_only:
            return 0

        sys.path.insert(0, str(SUITE))
        import run_isolated_batch_probe as runner
        import run_live_probe as probe

        runner.probe.BUILD = dll_dir
        runner.probe.OUT = HERE / 'out'
        runner.EXTRA_CHECKS = EXTRA_CHECKS
        wind = MOD.parents[1] / '7.蓝图Blueprints' / '01 蓝图-TTenYX蓝图包' / '[TTenYX]全流程蓝图包v11.X' / '【2】初期电力' / '0.电力建筑生产' / '风力涡轮机_8.5.txt'
        if wind.is_file():
            runner.EXTRA_FIXTURES = {'sample-wind.txt': wind.read_bytes()}
        assembler = MOD.parents[1] / '7.蓝图Blueprints' / '00 蓝图模板' / '[TTenYX] 蓝图制作工具包 2026-07-01' / '[无偏密铺模板]' / '[制造台][1i1o] [下i上o].txt'
        if assembler.is_file():
            runner.EXTRA_FIXTURES['sample-assembler.txt'] = assembler.read_bytes()
        receiver = MOD.parents[1] / '7.蓝图Blueprints' / '01 蓝图-TTenYX蓝图包' / '[TTenYX]全流程蓝图包v11.X' / '【5】建筑黑盒' / '低级过渡' / '7射线接收站.txt'
        if receiver.is_file():
            runner.EXTRA_FIXTURES['sample-receiver.txt'] = receiver.read_bytes()
        deployed = probe.PROFILE / 'BepInEx' / 'plugins' / 'TTenYX-BlueprintPlus' / 'BlueprintPlus.dll'
        candidate = probe.ROOT / 'bin' / 'Release' / 'netstandard2.1' / 'BlueprintPlus.dll'
        if not deployed.is_file():
            raise ValueError(f'TEST plugin DLL missing: {deployed}')
        backup_dir = MOD / 'tools' / '_test_env_backup' / ('auto-foundation-' + __import__('time').strftime('%Y%m%d-%H%M%S'))
        backup_dir.mkdir(parents=True, exist_ok=True)
        backup = backup_dir / 'BlueprintPlus.dll'
        shutil.copyfile(deployed, backup)
        old_sha = sha(deployed)
        shutil.copyfile(candidate, deployed)
        try:
            if sha(deployed) != pin:
                raise ValueError('candidate copy does not match the expected main build SHA-256')
            sys.argv = [str(SUITE / 'run_isolated_batch_probe.py'), '--confirm-single-launch',
                        '--expected-dll-sha256', pin, '--expected-probe-sha256', probe_pin]
            return runner.main()
        finally:
            # Leave the user's TEST profile as it was until the package is
            # deliberately deployed after all checks pass.
            shutil.copyfile(backup, deployed)
            if sha(deployed) != old_sha:
                print('WARNING: could not restore the previous TEST DLL hash', file=sys.stderr)
    except (OSError, ValueError, KeyError, ET.ParseError, subprocess.SubprocessError) as exc:
        print(f'AUTO-FOUNDATION PROBE BLOCKED: {exc}', file=sys.stderr)
        return 2


if __name__ == '__main__':
    raise SystemExit(main())

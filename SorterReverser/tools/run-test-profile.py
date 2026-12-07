#!/usr/bin/env python3
"""Run the SorterReverser self-test through the real TEST profile.

This launches the installed game normally (no restricted token) because the user
asked for TEST-profile self-tests. The fixture builds a disposable sandbox world,
suppresses the automatic exit save, and never loads the player's save. A save
inventory is compared before/after; any change aborts the next deployment.
"""
import argparse
import hashlib
import json
import os
from pathlib import Path
import runpy
import shutil
import subprocess
import sys
import time
from types import SimpleNamespace
import uuid

PROJECT = Path(__file__).resolve().parent.parent
API = runpy.run_path(str(PROJECT / 'tools' / 'run-isolated-test.py'))
need = API['need']
PROFILE = Path(os.environ['APPDATA']) / 'r2modmanPlus-local/DysonSphereProgram/profiles/TEST'
PLUGINS = PROFILE / 'BepInEx' / 'plugins'
SELF_DIR = PLUGINS / 'SorterReverser.SelfTest'
MAIN = PLUGINS / 'TTenYX-SorterReverser' / 'SorterReverser.dll'
GAME = Path(API['DEFAULT_GAME'])


def sha(path):
    with path.open('rb') as stream:
        return hashlib.file_digest(stream, 'sha256').hexdigest()


def fields(data):
    result = {}
    for line in data.decode('utf-8-sig').splitlines():
        key, sep, value = line.partition('=')
        if sep:
            result[key] = value
    return result


def deploy_self_test(expected):
    SELF_DIR.mkdir(parents=True, exist_ok=True)
    target = SELF_DIR / API['SELF_DLL']
    source = PROJECT / 'tests/SelfTest/bin/Release/netstandard2.1' / API['SELF_DLL']
    need(sha(source) == expected, f'Self-test build changed: {source}')
    backup = None
    if target.exists():
        backup = target.with_name(target.name + '.bak-' + time.strftime('%Y%m%d-%H%M%S'))
        shutil.copyfile(target, backup)
        need(sha(backup) == sha(target), 'Self-test backup mismatch')
    shutil.copyfile(source, target)
    need(sha(target) == expected, 'Installed self-test hash mismatch')
    return target, backup


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--request', default=uuid.uuid4().hex)
    parser.add_argument('--main-sha256', required=True)
    parser.add_argument('--self-sha256', required=True)
    parser.add_argument('--timeout', type=int, default=600)
    parser.add_argument('--fixture-save', action='store_true')
    parser.add_argument('--capture-icon', action='store_true', help='ask the fixture to save a panel screenshot')
    args = parser.parse_args()
    need(len(args.request) == 32 and all(c in '0123456789abcdef' for c in args.request), 'request must be 32 lower-case hex')
    win = API['Win']()
    win.no_game()
    need(PROFILE.is_dir() and (PROFILE / 'BepInEx/core/BepInEx.Preloader.dll').is_file(), 'TEST profile is incomplete')
    need(MAIN.is_file() and sha(MAIN) == args.main_sha256, f'Installed main plugin is not the expected build: {MAIN}')
    marker = SELF_DIR / 'RUN_TESTS'
    fixture_marker = SELF_DIR / 'RUN_FIXTURE_SAVE'
    need(not marker.exists(), 'A previous RUN_TESTS marker exists; inspect it first')
    need(not fixture_marker.exists(), 'A previous RUN_FIXTURE_SAVE marker exists; inspect it first')
    _, backup = deploy_self_test(args.self_sha256)
    game_exe = GAME / API['GAME_EXE']
    playerlog = PROJECT / 'artifacts' / f'test-profile-{args.request}.log'
    before = API['save_inventory'](win, GAME)
    marker.write_text(args.request, encoding='ascii')
    if args.fixture_save:
        fixture_marker.write_text(args.request, encoding='ascii')
    env = dict(os.environ)
    if args.fixture_save:
        env['SORTER_REVERSER_TEST_FIXTURE_SAVE'] = '1'
    if args.capture_icon:
        env['SORTER_REVERSER_CAPTURE_ICON'] = '1'
    process = subprocess.Popen([str(game_exe), '--doorstop-enable', 'true', '--doorstop-target',
                                str(PROFILE / 'BepInEx/core/BepInEx.Preloader.dll'),
                                '-screen-fullscreen', '0', '-logFile', str(playerlog)],
                               cwd=str(GAME), env=env)
    child = None
    report = None
    try:
        handle = win.OpenProcess(0x100000 | 0x1000, False, process.pid)
        need(handle, 'Cannot open the launched game for lifecycle control')
        child = SimpleNamespace(hProcess=handle, dwProcessId=process.pid)
        deadline = time.monotonic() + args.timeout
        state_file = SELF_DIR / f'state-{args.request}.txt'
        while time.monotonic() < deadline:
            need(process.poll() is None, f'Game exited early ({process.returncode})')
            if state_file.is_file():
                state = fields(state_file.read_bytes()).get('state')
                if state == 'FAIL':
                    raise API['Blocked']('Self-test reported FAIL; see the report')
                if state == 'PASS':
                    report_file = SELF_DIR / f'selftest-{args.request}.log'
                    data = report_file.read_bytes()
                    report = fields(data)
                    need(report.get('request') == args.request and report.get('outcome') == 'PASS' and
                         report.get('mode') == 'test-profile' and report.get('pid') == str(process.pid),
                         'Report is not bound to this TEST-profile run')
                    need(report.get('main_sha256') == args.main_sha256 and report.get('self_sha256') == args.self_sha256,
                         'Report hashes do not match the deployed files')
                    need(report.get('Assembly-CSharp SHA256') == API['PINNED'][API['MANAGED']], 'Game assembly differs')
                    need(report.get('isolation') in (None, 'PASS'), 'Unexpected isolation field')
                    need(int(report.get('live_pass', '0')) >= (19 if args.fixture_save else 18), 'Insufficient live assertions')
                    need('SUMMARY PASS=' in data.decode('utf-8-sig') and 'FAIL=0' in data.decode('utf-8-sig'),
                         'Summary is not fully passing')
                    break
            time.sleep(1)
        else:
            raise API['Blocked']('Timed out waiting for the TEST-profile self-test')
        win.close_unity_window(child)
        process.wait(timeout=60)
        need(process.returncode == 0, f'Game exit code {process.returncode}')
    finally:
        try:
            marker.unlink()
        except FileNotFoundError:
            pass
        try:
            fixture_marker.unlink()
        except FileNotFoundError:
            pass
        if process.poll() is None:
            process.terminate()
        if child is not None:
            win.CloseHandle(child.hProcess)
        win.no_game()
    after = API['save_inventory'](win, GAME)
    # DSP Mod Save can publish its sidecar after the fixture already deleted its
    # own save. Remove only this request's named files, then prove the rest is
    # unchanged.
    if args.fixture_save:
        _, configured = API['document_roots'](win, GAME)
        for name in (f'sorter-reverser-{args.request}.dsv', f'sorter-reverser-{args.request}.moddsv'):
            leftover = configured / API['GAME_NAME'] / 'Save' / name
            if leftover.is_file():
                leftover.unlink()
        after = API['save_inventory'](win, GAME)
    comparison = API['compare_save_inventory'](before, after)
    need(comparison['unchanged'], 'The real save folder changed during the TEST-profile self-test')
    if args.capture_icon:
        for suffix in ('.png', '.json'):
            source = SELF_DIR / f'panel-{args.request}{suffix}'
            if source.is_file():
                shutil.copyfile(source, PROJECT / 'artifacts' / f'icon-capture-{args.request}{suffix}')
    result = {'state': 'PASS', 'mode': 'test-profile', 'request': args.request, 'pid': process.pid,
              'main_sha256': args.main_sha256, 'self_sha256': args.self_sha256, 'live_pass': report['live_pass'],
              'player_log': str(playerlog), 'self_test_backup': str(backup) if backup else None,
              'save_inventory_unchanged': comparison['unchanged'],
              'save_inventory_changed_files': comparison['changed_files']}
    print(json.dumps(result, indent=2))


if __name__ == '__main__':
    try:
        main()
    except (API['Blocked'], OSError, ValueError, KeyError, subprocess.SubprocessError) as error:
        print(json.dumps({'state': 'BLOCKED', 'error': str(error) or type(error).__name__}), file=sys.stderr)
        sys.exit(2)

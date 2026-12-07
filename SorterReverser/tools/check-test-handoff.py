#!/usr/bin/env python3
"""Exercise the player-build gate with strictly synthetic receipts; never launch or deploy."""
import json
import os
from pathlib import Path
import runpy
import tempfile
from types import SimpleNamespace
import unittest

TOOLS = Path(__file__).resolve().parent
PROJECT = TOOLS.parent
api = runpy.run_path(str(TOOLS / 'run-isolated-test.py'))


class ReadOnlyHost:
    def no_game(self):
        pass

    def read_shared(self, path):
        return path.open('rb')


class HandoffChecks(unittest.TestCase):
    def setUp(self):
        self.host = ReadOnlyHost()
        scratch = PROJECT / 'artifacts'
        scratch.mkdir(exist_ok=True)
        self.directory = tempfile.TemporaryDirectory(prefix='synthetic-handoff-', dir=scratch)
        self.addCleanup(self.directory.cleanup)
        self.root = Path(self.directory.name)
        self.run = api['Run'](self.root, '8' * 32)
        self.game = self.root / 'source-game'
        self.test = self.root / 'source-test'
        self.outputs = (self.root / 'outputs' / api['MAIN_DLL'], self.root / 'outputs' / api['SELF_DLL'])
        self.main_bytes = b'synthetic test main, not a DLL'
        self.self_bytes = b'synthetic test self-test, not a DLL'
        self.put(self.outputs[0], self.main_bytes)
        self.put(self.run.main, self.main_bytes)
        self.put(self.outputs[1], self.self_bytes)
        self.put(self.run.selftest, self.self_bytes)
        managed = api['MANAGED']
        for path in (self.game / managed, self.run.game / managed):
            self.put(path, b'synthetic test managed, not a DLL')
        pinned = api['verify_player_build'].__globals__['PINNED']
        old_hash = pinned[managed]
        pinned[managed] = api['sha'](self.game / managed)
        self.addCleanup(pinned.__setitem__, managed, old_hash)
        files = {api['MAIN_REL']: api['sha'](self.run.main), api['SELF_REL']: api['sha'](self.run.selftest)}
        self.prepared = {'schema': 1, 'request': self.run.request, 'root': str(self.run.root),
                         'game_source': str(self.game), 'test_source': str(self.test), 'isolation_mode': 'original',
                         'inputs': list(map(str, self.outputs)), 'files': files}
        self.dump(self.run.root / 'owner.json', {'project': str(PROJECT), 'request': self.run.request,
                                                 'root': str(self.run.root), 'owner': 'SorterReverser'})
        self.dump(self.run.prepared, self.prepared)
        self.state = {'request': self.run.request, 'state': 'STARTING', 'game': str(self.run.game),
                      'profile': str(self.run.profile), 'documents': str(self.run.docs),
                      'attempt_utc': 'SYNTHETIC RECEIPT', 'fixture_save': True,
                      'steam': {'pid': 321, 'image': str(self.root / 'steam.exe'), 'started_filetime': 100},
                      'steam_cloud_log': '[AppID 1366540] Starting sync (AC Exit,Sync Disabled,)',
                      'graphics_preflight': dict(api['GUI_PREFLIGHT_PASS']), 'isolation_mode': 'original',
                      'main_sha256': files[api['MAIN_REL']], 'self_sha256': files[api['SELF_REL']]}
        self.dump(self.run.claim, self.state)
        self.state.update(state='PASS', spawned=True, exit_code=0, close_requested=True,
                          pid=123, image=str(self.run.exe), started_filetime=100,
                          steam_cloud_log_before_spawn=self.state['steam_cloud_log'])
        self.save_inventory = {'roots': {'synthetic': True}, 'files': {'synthetic': {'size': 80, 'mtime_ns': 100}}}
        self.dump(self.run.evidence / 'protected-saves-before.json', self.save_inventory)
        self.dump(self.run.evidence / 'protected-saves-after.json', self.save_inventory)
        self.state['protected_saves'] = api['compare_save_inventory'](self.save_inventory, self.save_inventory)
        self.put(self.run.plugin_state, f'request={self.run.request}\nstate=PASS\n'.encode())
        self.save = self.run.docs / api['GAME_NAME'] / 'Save' / f'sorter-reverser-{self.run.request}.dsv'
        self.put(self.save, b'VFSAVE' + b'\0' * 64)
        self.state['private_save'] = api['verify_private_save'](self.host, self.run)
        self.labels = sorted(api['PLAYER_TEST_ASSERTIONS'])
        self.write_report()

    @staticmethod
    def put(path, data):
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_bytes(data)

    def dump(self, path, value):
        self.put(path, json.dumps(value).encode())

    def write_report(self, extra_cases=0):
        lines = [f'request={self.run.request}', f'build={api["GAME_BUILD"]}', f'pid={self.state["pid"]}',
                 f'Assembly-CSharp SHA256={api["verify_player_build"].__globals__["PINNED"][api["MANAGED"]]}',
                 'outcome=PASS', 'isolation=PASS', f'main_sha256={self.state["main_sha256"]}',
                 f'self_sha256={self.state["self_sha256"]}', f'data_path={self.run.game / "DSPGAME_Data"}',
                 f'save_folder={self.save.parent}', f'live_pass={len(self.labels)}', 'DETACHED SUMMARY PASS=18 FAIL=0']
        lines.extend(f'PASS {label} :: synthetic' for label in self.labels)
        lines.append(f'SUMMARY PASS={18 + len(self.labels) + extra_cases} FAIL=0')
        self.put(self.run.report, ('\n'.join(lines) + '\n').encode())
        self.state['report'] = api['parse_result'](self.host, self.run, self.prepared, self.state, 23)
        self.dump(self.run.receipt, self.state)

    def verify(self):
        return api['verify_player_build'](self.host, self.run, self.game, self.test, self.outputs)

    def test_exact_closed_run_can_unlock_deployment(self):
        self.assertEqual(self.verify()['state'], 'VERIFIED_FOR_PLAYER_TEST')

    def test_prepared_is_not_pass(self):
        self.state.update(state='PREPARED', spawned=False)
        self.dump(self.run.receipt, self.state)
        with self.assertRaisesRegex(api['Blocked'], 'closed, passing isolated run'):
            self.verify()

    def test_missing_graphics_preflight_is_not_pass(self):
        self.state.pop('graphics_preflight')
        self.dump(self.run.receipt, self.state)
        with self.assertRaisesRegex(api['Blocked'], 'passing restricted GUI preflight'):
            self.verify()

    def test_failed_graphics_probe_keeps_fresh_game_request_unconsumed(self):
        self.run.claim.unlink()  # Only this synthetic scratch fixture.
        self.state.update(state='PREPARED', spawned=False)
        self.dump(self.run.receipt, self.state)
        before = self.run.receipt.read_bytes()
        self.host.steam = lambda: self.state['steam']
        launch_globals = api['launch'].__globals__
        saved = {key: launch_globals[key] for key in ('cloud_evidence', 'artifacts', 'check_ready', 'probe_prepared_gui')}
        self.addCleanup(launch_globals.update, saved)
        def fail_probe(*_):
            raise api['Blocked']('synthetic GUI startup failure')
        launch_globals.update(cloud_evidence=lambda _: self.state['steam_cloud_log'], artifacts=lambda _: self.outputs,
                              check_ready=lambda *_: None, probe_prepared_gui=fail_probe)
        with self.assertRaisesRegex(api['Blocked'], 'synthetic GUI startup failure'):
            api['launch'](self.host, self.run, self.game, self.test, SimpleNamespace(confirm_single_launch=True, fixture_save=True, isolation='original'))
        self.assertFalse(self.run.claim.exists())
        self.assertFalse(self.run.marker.exists())
        self.assertEqual(self.run.receipt.read_bytes(), before)

    def test_missing_prelaunch_cloud_evidence_is_not_pass(self):
        self.state.pop('steam_cloud_log_before_spawn')
        self.dump(self.run.receipt, self.state)
        with self.assertRaisesRegex(api['Blocked'], 'app-specific disabled Cloud check'):
            self.verify()

    def test_launch_checks_existing_game_before_reading_steam_or_claiming(self):
        def game_running():
            raise api['Blocked']('synthetic running game must be left alone')
        self.host.no_game = game_running
        # No Steam queries or file access through launch should be reached.
        with self.assertRaisesRegex(api['Blocked'], 'running game must be left alone'):
            api['launch'](self.host, self.run, self.game, self.test, SimpleNamespace(confirm_single_launch=True, isolation='original'))
        self.assertFalse(self.run.marker.exists())

    def test_online_steam_is_not_a_prelaunch_gate(self):
        # Stop before any claim or process request; the fake host has no networking API.
        self.host.steam = lambda: self.state['steam']
        launch_globals = api['launch'].__globals__
        saved = {key: launch_globals[key] for key in ('cloud_evidence', 'artifacts', 'check_ready')}
        self.addCleanup(launch_globals.update, saved)
        launch_globals['cloud_evidence'] = lambda _: self.state['steam_cloud_log']
        launch_globals['artifacts'] = lambda _: self.outputs
        def reached(*_):
            raise api['Blocked']('private file preflight reached without a TCP requirement')
        launch_globals['check_ready'] = reached
        with self.assertRaisesRegex(api['Blocked'], 'private file preflight reached'):
            api['launch'](self.host, self.run, self.game, self.test, SimpleNamespace(confirm_single_launch=True, isolation='original'))
        self.assertFalse(self.run.marker.exists())

    def test_changed_build_is_not_pass(self):
        self.put(self.outputs[0], b'new candidate')
        with self.assertRaisesRegex(api['Blocked'], 'Unverified deployment binary'):
            self.verify()

    def test_summary_without_required_live_label_is_not_pass(self):
        self.labels.remove('PRIVATE_SAVE_RELOAD_FLOW')
        self.labels.append('SYNTHETIC_UNKNOWN_ASSERTION')
        self.write_report()
        with self.assertRaisesRegex(api['Blocked'], 'PRIVATE_SAVE_RELOAD_FLOW'):
            self.verify()

    def test_case_totals_must_reconcile(self):
        self.write_report(extra_cases=1)
        with self.assertRaisesRegex(api['Blocked'], 'case counts did not reconcile'):
            self.verify()

    def test_native_fixture_file_must_match(self):
        self.put(self.save, b'synthetic bad magic ' + b'\0' * 64)
        with self.assertRaisesRegex(api['Blocked'], 'native DSP format'):
            self.verify()

    def test_native_fixture_must_be_unchanged_after_exit(self):
        self.put(self.save, b'VFSAVE' + b'x' * 64)
        with self.assertRaisesRegex(api['Blocked'], 'changed after the verified exit'):
            self.verify()

    def test_changed_protected_save_refuses_deployment(self):
        modified = {'roots': {'synthetic': True}, 'files': {'synthetic': {'size': 81, 'mtime_ns': 101}}}
        self.dump(self.run.evidence / 'protected-saves-after.json', modified)
        self.state['protected_saves'] = api['compare_save_inventory'](self.save_inventory, modified)
        self.dump(self.run.receipt, self.state)
        with self.assertRaisesRegex(api['Blocked'], 'no unchanged protected-save evidence'):
            self.verify()

    def managed_failure(self, fixture_state='FAIL', wrong_pid=False):
        report = self.run.report.read_text(encoding='utf-8')
        report = report.replace('outcome=PASS', 'outcome=FAIL').replace(
            f'\nSUMMARY PASS={18 + len(self.labels)} FAIL=0', '\nSUMMARY PASS=18 FAIL=1')
        if wrong_pid:
            report = report.replace('pid=123', 'pid=321')
        self.put(self.run.report, report.encode())
        self.put(self.run.plugin_state, f'request={self.run.request}\nstate={fixture_state}\n'.encode())

    def cleanup_host(self, foreign=False, crash=False):
        child = SimpleNamespace(hProcess=7, dwProcessId=123)
        signals = []
        self.host.processes = lambda: {child.dwProcessId: 'dspgame.exe', **({99: 'dspgame.exe'} if foreign else {})}
        self.host.child_exit = lambda _: 0 if signals else None
        self.host.image = lambda _: str(self.run.exe)
        self.host.start_ticks = lambda _: self.state['started_filetime']
        self.host.modules = lambda _: [str(self.run.game / name) for name in
                                       (api['GAME_EXE'], 'winhttp.dll', 'UnityPlayer.dll', api['MONO_MODULE'], api['STEAM_MODULE'])]
        self.host.close_unity_window = lambda candidate: signals.append(candidate.dwProcessId)
        managed = (self.run.game / 'DSPGAME_Data/Managed').as_posix().encode()
        self.put(self.run.playerlog, b"Mono path[0] = '" + managed + b"'\r\n" + (b'Crash!!!' if crash else b''))
        return child, signals

    def test_bound_managed_failure_closes_owned_instance_without_accepting_run(self):
        self.managed_failure()
        child, signals = self.cleanup_host()
        self.state.update(state='BLOCKED', exit_code=None, close_requested=False)
        api['close_after_managed_failure'](self.host, self.run, self.prepared, child, self.state)
        api['close_after_managed_failure'](self.host, self.run, self.prepared, child, self.state)
        self.assertEqual(signals, [child.dwProcessId])
        self.assertEqual(self.state['state'], 'BLOCKED')
        self.assertEqual(self.state['exit_code'], 0)
        self.assertEqual(self.state['managed_failure']['failed'], 1)

    def test_blocked_isolation_failure_never_closes_unproven_world(self):
        self.managed_failure(fixture_state='BLOCKED')
        child, signals = self.cleanup_host()
        self.state.update(exit_code=None, close_requested=False)
        api['close_after_managed_failure'](self.host, self.run, self.prepared, child, self.state)
        self.assertEqual(signals, [])

    def test_failure_report_from_other_process_never_closes(self):
        self.managed_failure(wrong_pid=True)
        child, signals = self.cleanup_host()
        self.state.update(exit_code=None, close_requested=False)
        with self.assertRaisesRegex(api['Blocked'], 'differs at pid'):
            api['close_after_managed_failure'](self.host, self.run, self.prepared, child, self.state)
        self.assertEqual(signals, [])

    def test_native_crash_marker_never_uses_normal_closer(self):
        self.managed_failure()
        child, signals = self.cleanup_host(crash=True)
        self.state.update(exit_code=None, close_requested=False)
        with self.assertRaisesRegex(api['Blocked'], 'Crash!!!'):
            api['close_after_managed_failure'](self.host, self.run, self.prepared, child, self.state)
        self.assertEqual(signals, [])

    def test_unknown_mono_path_never_receives_signal(self):
        self.managed_failure()
        child, signals = self.cleanup_host()
        private_path = (self.run.game / 'DSPGAME_Data/Managed').as_posix().encode()
        self.put(self.run.playerlog, b"Mono path[0] = 'D:/regular/Managed'\nUnrelated mention: " + private_path)
        self.state.update(exit_code=None, close_requested=False)
        with self.assertRaisesRegex(api['Blocked'], 'did not prove private Unity paths'):
            api['close_after_managed_failure'](self.host, self.run, self.prepared, child, self.state)
        self.assertEqual(signals, [])

    def test_foreign_game_instance_never_receives_signal(self):
        self.managed_failure()
        child, signals = self.cleanup_host(foreign=True)
        self.state.update(exit_code=None, close_requested=False)
        with self.assertRaisesRegex(api['Blocked'], 'Foreign DSPGAME'):
            api['close_after_managed_failure'](self.host, self.run, self.prepared, child, self.state)
        self.assertEqual(signals, [])

    def test_protected_tree_includes_empty_nested_folders_and_ancestors(self):
        self.host.system_documents = lambda: self.root / 'synthetic-fallback-docs'
        local = self.root / 'synthetic-configured-docs'
        self.put(self.game / 'Configs' / 'path.txt', local.as_posix().encode())
        save = local / api['GAME_NAME'] / 'Save'
        empty, populated = save / 'empty-dir', save / 'nested' / 'with-game'
        empty.mkdir(parents=True)
        entry = populated / 'named.dsv'
        self.put(entry, b'synthetic')
        directories, files, *_ = api['protection_paths'](self.host, self.game, self.test)
        self.assertIn(empty, directories)
        self.assertIn(entry, files)
        access = api['protected_access_paths']([empty, populated / 'not-created'], [entry])
        for folder in (save, empty, populated, populated.parent, save.parent):
            self.assertEqual(access[os.path.normcase(str(folder))][1], api['PROBE_DIR'])
        self.assertEqual(access[os.path.normcase(str(entry))][1], api['PROBE_FILE'])

    def test_protected_directory_junction_checks_both_entries_and_both_parent_chains(self):
        import _winapi

        link = self.root / 'lexical' / 'save-link'
        target = self.root / 'physical' / 'tree' / 'actual-saves'
        link.parent.mkdir()
        target.mkdir(parents=True)
        _winapi.CreateJunction(str(target), str(link))
        self.addCleanup(link.rmdir)
        access = api['protected_access_paths']([link / 'absent'], [])
        for folder in (link, link.parent, target, target.parent, target.parent.parent):
            self.assertEqual(access[os.path.normcase(str(folder))][1], api['PROBE_DIR'])

    def test_named_save_detects_same_size_same_timestamp_file_identity_change(self):
        self.host.system_documents = lambda: self.root / 'synthetic-fallback-docs'
        local = self.root / 'synthetic-configured-docs'
        self.put(self.game / 'Configs' / 'path.txt', local.as_posix().encode())
        named = local / api['GAME_NAME'] / 'Save' / 'fixture-named.dsv'
        self.put(named, b'same data')
        initial = named.stat()
        self.assertGreater(initial.st_ino, 0)
        before = api['save_inventory'](self.host, self.game)
        new_file = named.with_suffix('.tmp')
        self.put(new_file, b'same data')
        os.utime(new_file, ns=(initial.st_atime_ns, initial.st_mtime_ns))
        self.assertNotEqual(new_file.stat().st_ino, initial.st_ino)
        os.replace(new_file, named)  # Synthetic scratch file only.
        self.assertEqual(named.stat().st_mtime_ns, initial.st_mtime_ns)
        actual = api['compare_save_inventory'](before, api['save_inventory'](self.host, self.game))
        self.assertFalse(actual['unchanged'])
        self.assertEqual(actual['changed_files'], [str(named)])

    def test_root_auto_hash_detects_same_size_same_timestamp_replacement(self):
        self.host.system_documents = lambda: self.root / 'synthetic-fallback-docs'
        local = self.root / 'synthetic-configured-docs'
        self.put(self.game / 'Configs' / 'path.txt', local.as_posix().encode())
        auto = local / api['GAME_NAME'] / 'Save' / '_lastexit_.dsv'
        self.put(auto, b'abcd')
        original = auto.stat()
        before = api['save_inventory'](self.host, self.game)
        self.put(auto, b'dcba')
        os.utime(auto, ns=(original.st_atime_ns, original.st_mtime_ns))
        self.assertEqual(auto.stat().st_mtime_ns, original.st_mtime_ns)
        actual = api['compare_save_inventory'](before, api['save_inventory'](self.host, self.game))
        self.assertFalse(actual['unchanged'])
        self.assertEqual(actual['changed_files'], [str(auto)])


if __name__ == '__main__':
    unittest.main(verbosity=2)

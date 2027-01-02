"""Offline-only unit tests for verify_then_deploy_test.py.

Everything runs in temporary directories with mocked process polling, isolated
runner calls and R2 apply/verify: these tests never start DSPGAME, never touch the
machine's real AutoMiner/dist or r2modman profile, and never write pending-test.json
outside the fixture directory.
"""
from __future__ import annotations

from contextlib import contextmanager
import contextlib
import io
import json
from pathlib import Path
import tempfile
import types
import unittest
from unittest.mock import Mock, patch
import zipfile

import verify_then_deploy_test as vtd

DLL_BYTES = b'MZ synthetic AutoMiner release assembly for offline fixtures'
OTHER_DLL_BYTES = b'MZ other assembly bytes'


class VerifyThenDeployTests(unittest.TestCase):
    def setUp(self) -> None:
        tmp = tempfile.TemporaryDirectory(prefix='autominer-vtd-offline-')
        self.addCleanup(tmp.cleanup)
        self.root = Path(tmp.name)
        self.dist_dir = (self.root / 'dist').resolve()
        self.dist_dir.mkdir(parents=True)
        dist_patch = patch.object(vtd, 'DIST', self.dist_dir)
        dist_patch.start()
        self.addCleanup(dist_patch.stop)

        self.main_dll = self.root / 'Release' / 'AutoMiner.dll'
        self.main_dll.parent.mkdir(parents=True)
        self.main_dll.write_bytes(DLL_BYTES)

        self.zip = self.dist_dir / 'AutoMiner-0.4.3-dev-offline.zip'
        self._write_zip(self.zip, DLL_BYTES)
        self.zip_sha = vtd.file_sha(self.zip)
        self.dll_sha = vtd.file_sha(self.main_dll)

        self.running: set[str] = set()
        self.live_calls: list[tuple[str, Path, float]] = []
        self.close_manager_calls: list[str] = []
        self.ad_logs: list[str] = []
        self.live_rc = 0
        self.live_stdout = ''
        self.r2_run_calls: list[tuple[str, Path, str]] = []
        self.clock = 1000.0
        self.lock_events: list[str] = []

        self.evidence_dir = self.make_evidence()
        self.live_stdout = f'starting\nPrivate AutoMiner evidence: {self.evidence_dir}\nPASS\n'

        self.fake_r2 = types.SimpleNamespace(run=Mock(side_effect=self._r2_run))
        self.pending_path = self.root / 'pending-test.json'

        @contextmanager
        def fake_locked():
            self.lock_events.append('enter')
            try:
                yield
            finally:
                self.lock_events.append('exit')

        self.fake_ad = types.SimpleNamespace(
            locked=fake_locked,
            layout=lambda: 'fixture-layout',
            log=lambda msg: self.ad_logs.append(msg),
            PENDING=self.pending_path,
        )
        self.deps = vtd.Deps(
            process_names=lambda: set(self.running),
            run_isolated=self._fake_run_isolated,
            get_r2=lambda: self.fake_r2,
            get_ad=lambda: self.fake_ad,
            close_manager=self._fake_close_manager,
            sleep=lambda _seconds: None,
            monotonic=self._monotonic,
        )

    def _write_zip(self, path: Path, dll_bytes: bytes) -> None:
        with zipfile.ZipFile(path, 'w', zipfile.ZIP_DEFLATED) as zf:
            zf.writestr('AutoMiner.dll', dll_bytes)
            zf.writestr('manifest.json', '{"name":"AutoMiner","version_number":"0.4.3"}')

    def make_evidence(self, folder: str = 'req-live-1', *, state: str = 'PASS',
                      summary: str = 'SUMMARY PASS=32 FAIL=0', pass_lines: int | None = None,
                      fail_lines: int = 0, configs_unchanged: bool = True,
                      probe_removed: bool = True, saves_unchanged: bool = True,
                      extra_log: str = '', write_run_info: bool = True,
                      write_selftest: bool = True, write_log: bool = True) -> Path:
        d = self.root / folder
        d.mkdir(parents=True, exist_ok=True)
        if pass_lines is None:
            pass_lines = 32 if summary == 'SUMMARY PASS=32 FAIL=0' else 0
        lines = [f'PASS fixture case {i} :: ok=True' for i in range(pass_lines)]
        lines.extend(f'FAIL broken assertion {i} :: bad' for i in range(fail_lines))
        lines.append(summary)
        report_bytes = ('\n'.join(lines) + '\n').encode('utf-8')
        if write_selftest:
            (d / 'selftest.log').write_bytes(report_bytes)
        if write_log:
            (d / 'LogOutput.log').write_text(
                '[Info   : AutoMiner] AutoMiner 0.4.3 ready; build=6f340578\n' + extra_log,
                encoding='utf-8')
        if write_run_info:
            info = {
                'state': state,
                'errors': [] if state == 'PASS' else ['assertion failed'],
                'exited_naturally': True,
                'exit_code': 0,
                'main_sha256': self.dll_sha,
                'private_probe_removed': probe_removed,
                'configs_unchanged': configs_unchanged,
                'protected_saves': {'unchanged': saves_unchanged, 'roots_unchanged': saves_unchanged},
                'report_sha256': vtd.hashlib.sha256(report_bytes).hexdigest(),
            }
            (d / 'run-info.json').write_text(json.dumps(info), encoding='utf-8')
        return d

    def _r2_run(self, zip_path, zip_sha, layout, mode):
        self.r2_run_calls.append((mode, Path(zip_path), zip_sha))
        self.assertEqual(layout, 'fixture-layout')
        if mode == 'apply':
            return {'result': 'updated', 'package': 'TTenYX-AutoMiner', 'version': '0.4.3',
                    'backup_transaction': 'txn-fixture-1',
                    'files_sha256': {'AutoMiner.dll': self.dll_sha}}
        if mode == 'verify':
            return {'result': 'verified', 'all_files_match_zip': True,
                    'files_sha256': {'AutoMiner.dll': self.dll_sha}}
        raise AssertionError(f'unexpected mode {mode}')

    def _fake_run_isolated(self, dll_sha: str, stdout_log: Path, timeout: float):
        self.live_calls.append((dll_sha, Path(stdout_log), timeout))
        Path(stdout_log).write_text(self.live_stdout, encoding='utf-8')
        return self.live_rc, self.live_stdout

    def _fake_close_manager(self, exe: str, log) -> None:
        self.close_manager_calls.append(exe)
        log(f'fake close {exe}')
        self.running.discard(exe.casefold())

    def _monotonic(self) -> float:
        self.clock += 1.0
        return self.clock

    def make_opts(self, **overrides) -> types.SimpleNamespace:
        opts = types.SimpleNamespace(
            zip=self.zip, zip_sha256=self.zip_sha, dll_sha256=self.dll_sha,
            mode='wait', max_wait_minutes=30.0, min_pass=32, no_deploy=False,
            state_dir=self.root / 'state', require_no_warn=[], main_dll=self.main_dll,
        )
        for key, value in overrides.items():
            setattr(opts, key, value)
        return opts

    def status(self, opts) -> dict:
        return json.loads((Path(opts.state_dir) / 'status.json').read_text(encoding='utf-8'))

    def run_exec(self, opts) -> int:
        with contextlib.redirect_stdout(io.StringIO()), contextlib.redirect_stderr(io.StringIO()):
            return vtd.execute(opts, self.deps)

    # 1. Normal live PASS -> apply + verify both executed under lock, receipt written.
    def test_live_pass_then_apply_and_verify(self) -> None:
        self.running.add('dspgame.exe')
        real_names = self.deps.process_names

        def names_with_exit():
            names = real_names()
            # Simulate natural exit after first poll (remaining polls see it gone).
            self.running.discard('dspgame.exe')
            return names

        self.deps.process_names = names_with_exit
        opts = self.make_opts()
        rc = self.run_exec(opts)
        self.assertEqual(rc, 0)
        self.assertEqual(len(self.live_calls), 1)
        self.assertEqual(self.live_calls[0][0], self.dll_sha)
        self.assertEqual([c[0] for c in self.r2_run_calls], ['apply', 'verify'])
        self.assertTrue(any('verified ' in line for line in self.ad_logs))
        self.assertIn('enter', self.lock_events)
        st = self.status(opts)
        self.assertEqual(st['stage'], 'done')
        self.assertTrue(st['ok'] and st['live_ok'] and st['deploy_ok'])

    # 2. Live failure (SUMMARY nonzero FAIL / too few PASS / FAIL lines / runner failure / missing marker) -> no apply.
    def test_live_fail_never_calls_apply(self) -> None:
        cases = {
            'summary_has_fail': lambda: self.make_evidence('case_fail', summary='SUMMARY PASS=30 FAIL=2', pass_lines=30, fail_lines=2),
            'below_min_pass': lambda: self.make_evidence('case_low', summary='SUMMARY PASS=20 FAIL=0', pass_lines=20),
            'run_info_state_fail': lambda: self.make_evidence('case_state', state='FAIL'),
            'count_mismatch': lambda: self.make_evidence('case_count', summary='SUMMARY PASS=32 FAIL=0', pass_lines=31),
        }
        for label, builder in cases.items():
            with self.subTest(case=label):
                self.r2_run_calls.clear()
                self.evidence_dir = builder()
                self.live_rc = 0 if label != 'run_info_state_fail' else 1
                self.live_stdout = f'Private AutoMiner evidence: {self.evidence_dir}\n'
                opts = self.make_opts(state_dir=self.root / f'state-{label}')
                rc = self.run_exec(opts)
                self.assertEqual(rc, 1)
                self.assertEqual(self.r2_run_calls, [])
                self.assertEqual(self.status(opts)['stage'], 'live_failed')
                self.assertFalse(self.status(opts)['deploy_ok'])

        # Runner prints no evidence directory at all.
        self.r2_run_calls.clear()
        self.live_rc = 2
        self.live_stdout = 'Traceback: exploded before evidence\n'
        opts = self.make_opts(state_dir=self.root / 'state-no-marker')
        self.assertEqual(self.run_exec(opts), 1)
        self.assertEqual(self.r2_run_calls, [])
        self.assertIn('缺少', self.status(opts)['error'])

    # 3. Invalid package / hash parameters rejected before any live run or deploy.
    def test_invalid_zip_or_hash_rejected(self) -> None:
        outside = self.root / 'outside.zip'
        self._write_zip(outside, DLL_BYTES)
        mismatch_dll_zip = self.dist_dir / 'other-dll.zip'
        self._write_zip(mismatch_dll_zip, OTHER_DLL_BYTES)

        bad_main = self.root / 'Release' / 'rebuilt.dll'
        bad_main.write_bytes(b'different release bytes')

        for label, override in (
            ('zip_outside_dist', {'zip': outside}),
            ('zip_missing', {'zip': self.dist_dir / 'nope.zip'}),
            ('bad_sha_format', {'zip_sha256': 'not-hex'}),
            ('zip_sha_mismatch', {'zip_sha256': '0' * 64}),
            ('dll_sha_mismatch', {'dll_sha256': '0' * 64}),
            ('main_dll_drift', {'main_dll': bad_main}),
            ('zip_dll_differs_from_main', {'zip': mismatch_dll_zip, 'zip_sha256': vtd.file_sha(mismatch_dll_zip)}),
        ):
            with self.subTest(case=label):
                opts = self.make_opts(state_dir=self.root / f'state-param-{label}', **override)
                rc = self.run_exec(opts)
                self.assertEqual(rc, 2)
                self.assertEqual(self.live_calls, [])
                self.assertEqual(self.r2_run_calls, [])

    # 4. Config/probe/save guards, sprite warning, AutoMiner error log, report hash tamper -> block deploy.
    def test_guard_violations_and_sprite_warning_block_deploy(self) -> None:
        variants = {
            'configs_changed': dict(configs_unchanged=False),
            'probe_not_removed': dict(probe_removed=False),
            'saves_changed': dict(saves_unchanged=False),
            'sprite_fallback_warning': dict(extra_log='[Warning : AutoMiner] AutoMiner map native sprites partly unavailable: x\n'),
            'autominer_error_log': dict(extra_log='[Error   : AutoMiner] NullReferenceException in map\n'),
        }
        for label, kwargs in variants.items():
            with self.subTest(case=label):
                self.r2_run_calls.clear()
                d = self.make_evidence(f'guard-{label}', **kwargs)
                self.live_rc = 0
                self.live_stdout = f'Private AutoMiner evidence: {d}\n'
                opts = self.make_opts(state_dir=self.root / f'state-guard-{label}')
                self.assertEqual(self.run_exec(opts), 1)
                self.assertEqual(self.r2_run_calls, [])

        # --require-no-warn custom substring
        self.r2_run_calls.clear()
        d = self.make_evidence('guard-custom-warn', extra_log='custom native fallback happened\n')
        self.live_stdout = f'Private AutoMiner evidence: {d}\n'
        opts = self.make_opts(state_dir=self.root / 'state-custom-warn', require_no_warn=['custom native fallback'])
        self.assertEqual(self.run_exec(opts), 1)
        self.assertEqual(self.r2_run_calls, [])

        # selftest.log replaced after run-info.json was sealed -> report_sha256 mismatch
        self.r2_run_calls.clear()
        d = self.make_evidence('guard-report-tamper')
        (d / 'selftest.log').write_text(
            ''.join(f'PASS swapped {i}\n' for i in range(32)) + 'SUMMARY PASS=32 FAIL=0\n', encoding='utf-8')
        self.live_stdout = f'Private AutoMiner evidence: {d}\n'
        opts = self.make_opts(state_dir=self.root / 'state-report-tamper')
        self.assertEqual(self.run_exec(opts), 1)
        self.assertTrue(any('report_sha256' in p for p in self.status(opts)['live_problems']))
        self.assertEqual(self.r2_run_calls, [])

    # 5. Missing files -> failure, never deploy.
    def test_missing_evidence_files_block_deploy(self) -> None:
        for label, kwargs in (
            ('no_run_info', dict(write_run_info=False)),
            ('no_selftest', dict(write_selftest=False)),
            ('no_log', dict(write_log=False)),
        ):
            with self.subTest(case=label):
                self.r2_run_calls.clear()
                d = self.make_evidence(f'missing-{label}', **kwargs)
                self.live_rc = 0
                self.live_stdout = f'Private AutoMiner evidence: {d}\n'
                opts = self.make_opts(state_dir=self.root / f'state-missing-{label}')
                self.assertEqual(self.run_exec(opts), 1)
                self.assertEqual(self.r2_run_calls, [])

        self.r2_run_calls.clear()
        self.live_stdout = f'Private AutoMiner evidence: {self.root / "does-not-exist"}\n'
        opts = self.make_opts(state_dir=self.root / 'state-missing-dir')
        self.assertEqual(self.run_exec(opts), 1)
        self.assertEqual(self.r2_run_calls, [])

    # Additional safety behaviours.
    def test_mode_now_and_wait_timeout_never_touch_user_game(self) -> None:
        self.running.add('dspgame.exe')
        opts_now = self.make_opts(mode='now', state_dir=self.root / 'state-now')
        self.assertEqual(self.run_exec(opts_now), 4)
        self.assertEqual(self.live_calls, [])
        self.assertEqual(self.r2_run_calls, [])
        self.assertIn('dspgame.exe', self.running)
        self.assertEqual(self.close_manager_calls, [])

        # Keep monotonic increasing (never a frozen clock in a busy-poll loop).
        opts_wait = self.make_opts(mode='wait', max_wait_minutes=0.0, state_dir=self.root / 'state-timeout')
        self.assertEqual(self.run_exec(opts_wait), 4)
        self.assertIn('dspgame.exe', self.running)
        self.assertEqual(self.close_manager_calls, [])

    def test_binary_replaced_while_waiting_aborts(self) -> None:
        calls = {'n': 0}
        original_main = self.main_dll.read_bytes()

        def names():
            calls['n'] += 1
            if calls['n'] == 1:
                return {'dspgame.exe'}
            if calls['n'] == 2:
                self.main_dll.write_bytes(OTHER_DLL_BYTES)
            return set()

        self.deps.process_names = names
        try:
            opts = self.make_opts()
            self.assertEqual(self.run_exec(opts), 4)
            self.assertEqual(self.live_calls, [])
            self.assertEqual(self.r2_run_calls, [])
        finally:
            self.main_dll.write_bytes(original_main)

    def test_no_deploy_flag_runs_only_isolated_verification(self) -> None:
        opts = self.make_opts(no_deploy=True)
        self.assertEqual(self.run_exec(opts), 0)
        self.assertEqual(len(self.live_calls), 1)
        self.assertEqual(self.r2_run_calls, [])
        self.assertTrue(self.status(opts)['deploy_skipped'])

    def test_pending_queue_is_never_clobbered_and_identical_queue_cleared(self) -> None:
        # Different package pending -> refuse and keep its file intact.
        self.pending_path.write_text(json.dumps(
            {'name': 'Other-Package.zip', 'sha256': 'a' * 64, 'id': 'other'}), encoding='ascii')
        opts = self.make_opts(state_dir=self.root / 'state-pending-other')
        self.assertEqual(self.run_exec(opts), 5)
        self.assertTrue(self.pending_path.exists())
        self.assertEqual(self.r2_run_calls, [])

        # Identical package pending -> clear under lock so old watcher exits, then install once.
        self.pending_path.write_text(json.dumps(
            {'name': self.zip.name, 'sha256': self.zip_sha, 'id': 'mine'}), encoding='ascii')
        opts2 = self.make_opts(state_dir=self.root / 'state-pending-same')
        self.assertEqual(self.run_exec(opts2), 0)
        self.assertFalse(self.pending_path.exists())
        self.assertEqual([c[0] for c in self.r2_run_calls], ['apply', 'verify'])

    def test_user_restarts_game_after_pass_skips_deploy(self) -> None:
        self.live_rc = 0
        base_stdout = self.live_stdout

        def run_then_user_starts_game(dll_sha, log_path, timeout):
            result = self._fake_run_isolated(dll_sha, log_path, timeout)
            self.running.add('dspgame.exe')
            return result

        self.deps.run_isolated = run_then_user_starts_game
        self.live_stdout = base_stdout
        opts = self.make_opts()
        self.assertEqual(self.run_exec(opts), 5)
        self.assertEqual(self.r2_run_calls, [])
        self.assertIn('DSPGAME', self.status(opts)['error'])

    def test_idle_r2manager_closed_normally_before_apply(self) -> None:
        self.running.add('r2modman.exe')
        self.assertEqual(self.run_exec(self.make_opts()), 0)
        self.assertEqual(self.close_manager_calls, ['r2modman.exe'])
        self.assertEqual([c[0] for c in self.r2_run_calls], ['apply', 'verify'])


if __name__ == '__main__':
    unittest.main()

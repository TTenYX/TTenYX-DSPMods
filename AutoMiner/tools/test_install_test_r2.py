"""Offline fixtures only; never read the machine's game, manager or live profile."""
import importlib.util
import json
import os
from pathlib import Path
import stat
import subprocess
import sys
import tempfile
import unittest
from unittest.mock import patch
import zipfile
import auto_deploy_after_exit as deploy

SCRIPT = Path(__file__).with_name('Install-Test-R2.py')
spec = importlib.util.spec_from_file_location('autominer_r2', SCRIPT)
r2 = importlib.util.module_from_spec(spec)
spec.loader.exec_module(r2)

RECORD = ('- name: Another-Plugin\r\n  enabled: false\r\n'
          '- manifestVersion: 1\r\n  name: TTenYX-AutoMiner\r\n  displayName: AutoMiner\r\n'
          '  authorName: TTenYX\r\n  installMode: managed\r\n'
          f'  description: >-\r\n    R2 fixture\r\n  versionNumber:\r\n    major: {r2.RECORD_VERSION["major"]}\r\n    minor: {r2.RECORD_VERSION["minor"]}\r\n    patch: {r2.RECORD_VERSION["patch"]}\r\n'
          '  dependencies:\r\n    - xiaoye97-BepInEx-5.4.17\r\n  enabled: true\r\n').encode()


class InstallerTests(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory(prefix='autominer-r2-offline-')
        self.addCleanup(temp.cleanup)
        self.appdata = Path(temp.name)
        self.layout = r2.Layout(self.appdata / 'r2modmanPlus-local' / 'DysonSphereProgram')
        self.layout.cache.mkdir(parents=True)
        self.layout.plugins.mkdir(parents=True)
        self.layout.mods.write_bytes(RECORD)
        self.unrelated = self.layout.plugins / 'Another-Plugin' / 'Unrelated.dll'
        self.unrelated.parent.mkdir()
        self.unrelated.write_bytes(b'unrelated')
        self.other_version = self.layout.owner / '0.0.9' / 'AutoMiner.dll'
        self.other_version.parent.mkdir(parents=True)
        self.other_version.write_bytes(b'keep this other cache version')
        self.zip = self.appdata / 'AutoMiner build.zip'
        self.files = {'manifest.json': json.dumps({'name': 'AutoMiner', 'version_number': r2.VERSION,
                                                   'dependencies': [r2.DEP]}).encode(),
                      'icon.png': b'\x89PNG\r\n\x1a\n\0\0\0\x0dIHDR' + (256).to_bytes(4, 'big') * 2,
                      'README.md': b'# AutoMiner', 'CHANGELOG.md': b'# Changes', r2.DLL: b'MZ synthetic assembly'}
        self.make_zip()

    def make_zip(self, extras=()):
        with zipfile.ZipFile(self.zip, 'w', zipfile.ZIP_DEFLATED) as z:
            for name, data in (*self.files.items(), *extras):
                z.writestr(name, data)
        self.pin = r2.sha(self.zip.read_bytes())

    def invoke(self, mode='apply', quiet=lambda: None):
        return r2.run(self.zip, self.pin, self.layout, mode, quiet)

    def old_trees(self):
        for name, path in self.layout.targets.items():
            path.mkdir()
            (path / r2.DLL).write_bytes(f'old {name}'.encode())
            (path / 'obsolete.dll.old').write_bytes(b'legacy')

    def test_package_py_output_and_cli_read_only(self):
        root = self.appdata / 'build-project'
        tools = root / 'tools'
        tools.mkdir(parents=True)
        assets = root / 'bin' / 'Release' / 'netstandard2.1'
        assets.mkdir(parents=True)
        package = tools / 'package.py'
        package.write_bytes(SCRIPT.with_name('package.py').read_bytes())
        screenshot = b'fixture for the repository screenshot'
        preview = root / 'assets' / 'autominer-ui.png'
        preview.parent.mkdir()
        preview.write_bytes(screenshot)
        self.files['README.md'] += b'\n\n![Screenshot](assets/autominer-ui.png)\n'
        for name, data in self.files.items():
            target = assets / name if name == r2.DLL else root / name
            if name == 'manifest.json':
                data = json.dumps(dict(json.loads(data), description='Offline fixture')).encode()
            target.write_bytes(data)
        self.zip = self.appdata / 'built via package.py.zip'
        built = subprocess.run([sys.executable, '-B', str(package), str(self.zip)],
                               check=True, capture_output=True, text=True)
        self.pin = built.stdout.split()[1]
        with zipfile.ZipFile(self.zip) as archive:
            self.assertEqual(screenshot, archive.read('assets/autominer-ui.png'))
            self.assertEqual(self.files['README.md'], archive.read('README.md'))
        env = {**os.environ, 'APPDATA': str(self.appdata)}
        args = [sys.executable, '-B', str(SCRIPT), str(self.zip), '--expected-sha256', self.pin]
        plan = subprocess.run(args, env=env, check=True, capture_output=True, text=True)
        self.assertEqual('would-update', json.loads(plan.stdout)['result'])
        missing = subprocess.run([*args, '--verify-only'], env=env, capture_output=True, text=True)
        self.assertEqual(1, missing.returncode, missing.stderr)
        self.assertFalse(self.layout.backups.exists())
        r2.run(self.zip, self.pin, self.layout, 'apply', lambda: None)  # Fixture with the real packager's output.
        verified = subprocess.run([*args, '--verify-only'], env=env, check=True, capture_output=True, text=True)
        self.assertTrue(json.loads(verified.stdout)['all_files_match_zip'])

    def test_complete_refresh_backup_idempotence_and_all_files(self):
        self.old_trees()
        (self.layout.targets['profile'] / 'copy').mkdir()
        (self.layout.targets['profile'] / 'copy' / 'AUTOMINER.DLL').write_bytes(b'old in-package copy')
        self.make_zip([('assets/deep/marker.txt', b'new asset')])
        report = self.invoke()
        self.assertEqual('updated', report['result'])
        self.assertEqual(RECORD, self.layout.mods.read_bytes())
        self.assertEqual(b'unrelated', self.unrelated.read_bytes())
        self.assertEqual(b'keep this other cache version', self.other_version.read_bytes())
        backup = Path(report['backup_transaction'])
        for key, path in self.layout.targets.items():
            self.assertEqual(set(self.files) | {'assets/deep/marker.txt'},
                             {p.relative_to(path).as_posix() for p in path.rglob('*') if p.is_file()})
            for name, data in self.files.items():
                self.assertEqual(data, (path / name).read_bytes())
            self.assertEqual(b'new asset', (path / 'assets' / 'deep' / 'marker.txt').read_bytes())
            self.assertEqual(f'old {key}'.encode(), (backup / f'{key}-previous' / r2.DLL).read_bytes())
        self.assertTrue((backup / 'profile-previous' / 'copy' / 'AUTOMINER.DLL').exists())
        self.assertEqual('verified', self.invoke()['result'])
        self.assertEqual([backup], list(self.layout.backups.iterdir()))
        (self.layout.targets['cache'] / 'README.md').write_bytes(b'Tampered non-DLL')
        self.assertEqual(['README.md'], self.invoke('verify')['changes_from_preflight']['cache']['different'])
        second = Path(self.invoke()['backup_transaction'])
        self.assertFalse((second / 'profile-previous').exists())

    def test_bad_hash_dll_only_and_unsafe_archive_paths_do_not_write(self):
        pin = self.pin
        self.pin = 'f' * 64
        with self.assertRaisesRegex(r2.Refusal, 'ZIP SHA-256 mismatch'):
            self.invoke()
        self.pin = pin
        with zipfile.ZipFile(self.zip, 'w') as z:
            z.writestr(r2.DLL, self.files[r2.DLL])
        self.pin = r2.sha(self.zip.read_bytes())
        with self.assertRaisesRegex(r2.Refusal, 'ZIP needs nonempty'):
            self.invoke()
        for name in ('../bad.dll', '/assets/picture.png', 'C:/escaped', r'assets\escaped',
                     'assets/readme.txt:stream', 'assets/NUL.txt', 'assets/tail.', 'assets/A/A.dll',
                     'autominer.dll', 'OtherInstaller.exe'):
            with self.subTest(name=name):
                if '\\' in name:
                    # zipfile's Windows writer normalizes separators; restore the
                    # raw name to represent an archive produced on another OS.
                    entry = zipfile.ZipInfo(name)
                    entry.filename = name
                    name = entry
                self.make_zip([(name, b'not allowed')])
                with self.assertRaises(r2.Refusal):
                    self.invoke()
        self.make_zip([('assets/A/item.png', b'a'), ('assets/a/item2.png', b'b')])
        with self.assertRaisesRegex(r2.Refusal, 'Conflicting Windows ZIP path'):
            self.invoke()
        linked = zipfile.ZipInfo('assets/link.png')
        linked.create_system = 3
        linked.external_attr = (stat.S_IFLNK | 0o777) << 16
        self.make_zip([(linked, b'target')])
        with self.assertRaisesRegex(r2.Refusal, 'Unsafe ZIP entry'):
            self.invoke()
        self.assertFalse(self.layout.backups.exists())

    def test_reject_ineligible_records_without_edit(self):
        for record in (b'[]', RECORD + RECORD, RECORD.replace(b'managed', b'other'),
                       RECORD.replace(f'minor: {r2.RECORD_VERSION["minor"]}\r\n'.encode(), b'minor: 99999\r\n'),
                       RECORD.replace(b'authorName: TTenYX', b'authorName: Other'),
                       RECORD.replace(b'enabled: true', b'enabled: false'), RECORD.replace(b'enabled: true', b'enabled: yes'),
                       RECORD.replace(b'enabled: true', b'enabled: "true"'), RECORD + b'  enabled: true\r\n',
                       RECORD.replace(r2.DEP.encode(), b'some-other-dependency')):
            with self.subTest(record=record):
                self.layout.mods.write_bytes(record)
                with self.assertRaisesRegex(r2.Refusal, 'Use R2 in TEST'):
                    self.invoke()
                self.assertEqual(record, self.layout.mods.read_bytes())
        self.layout.mods.unlink()
        with self.assertRaisesRegex(r2.Refusal, 'mods.yml is missing'):
            self.invoke()
        self.assertFalse(self.layout.backups.exists())

    def test_external_copies_never_removed(self):
        self.old_trees()
        for name, data in [('AutoMiner - Copy.dll', b'different bytes'), ('totally-renamed.dll', self.files[r2.DLL]),
                           ('totally-renamed.dll', b'old profile'),
                           ('legacy-renamed.dll', b'MZ another version\x01' + r2.PLUGIN_MARKER + b'\x05old!!')]:
            with self.subTest(name=name):
                copy = self.unrelated.parent / name
                copy.write_bytes(data)
                with self.assertRaisesRegex(r2.Refusal, 'Duplicate or unexpected AutoMiner DLL'):
                    self.invoke()
                self.assertEqual(data, copy.read_bytes())
                copy.unlink()
        self.assertFalse(self.layout.backups.exists())

    def test_process_gate_only_on_apply(self):
        r2.refuse_running({'Other Electron.exe', 'something unrelated.exe'})
        for name in ('DSPGAME.exe', 'DspGame.EXE', 'r2modman.exe', 'r2modman Setup.exe', 'Thunderstore Mod Manager.exe'):
            with self.subTest(name=name):
                with self.assertRaisesRegex(r2.Refusal, 'Close DSPGAME'):
                    self.invoke(quiet=lambda: r2.refuse_running({name}))
        self.assertEqual('would-update', self.invoke('plan', quiet=lambda: self.fail('process gate used for plan'))['result'])
        self.assertFalse(self.layout.backups.exists())

    def prepare_worker(self):
        for key, value in dict(DIST=self.appdata, PENDING=self.appdata/'request.json',
                               LOCK=self.appdata/'lock', LOG=self.appdata/'import.log').items():
            self.enterContext(patch.object(deploy, key, value))
        self.enterContext(patch.object(deploy, 'layout', return_value=self.layout))
        self.enterContext(patch.object(deploy.time, 'sleep', return_value=None))
        self.enterContext(patch.object(deploy.r2, 'process_names', return_value=set()))
        request = dict(name=self.zip.name, sha256=self.pin, dll=r2.sha(self.files[r2.DLL]), id='new')
        deploy.PENDING.write_text(json.dumps(request), encoding='ascii')

    @unittest.skipUnless(os.name == 'nt', 'Windows workspace lock')
    def test_silent_worker_waits_for_game_only_requests_r2_exit_and_verifies(self):
        self.prepare_worker()
        active = iter([{'DSPGAME.EXE', 'r2modman.exe'}, {'r2modman.exe'}, {'r2modman.exe'}])
        deploy.r2.process_names.side_effect = lambda: next(active, set())
        with patch.object(deploy.subprocess, 'run') as child:
            deploy.watch('new')
            child.assert_called_once()
            self.assertEqual(child.call_args.args[0][1:], ['/IM', 'r2modman.exe'])
            self.assertEqual(child.call_args.kwargs['creationflags'], subprocess.CREATE_NO_WINDOW)
        self.assertFalse(deploy.PENDING.exists())
        self.assertIn('verified', deploy.LOG.read_text(encoding='utf-8'))
        self.assertEqual('verified', self.invoke('verify')['result'])

    @unittest.skipUnless(os.name == 'nt', 'Windows workspace lock')
    def test_silent_worker_rejects_superseded_and_changed_packages(self):
        self.prepare_worker()
        deploy.watch('old')
        self.assertTrue(deploy.PENDING.exists())
        self.zip.write_bytes(b'changed')
        with self.assertRaisesRegex(deploy.r2.Refusal, 'ZIP SHA-256 mismatch'):
            deploy.watch('new')
        self.assertFalse(self.layout.backups.exists())

    @unittest.skipUnless(os.name == 'nt', 'native Windows process scanner')
    def test_native_process_snapshot(self):
        self.assertIn(Path(sys.executable).name.casefold(), {name.casefold() for name in r2.process_names()})

    def test_running_manager_mid_swap_leaves_recovery_lock(self):
        self.old_trees()
        previous = self.layout.targets['cache']

        def gate():
            if not previous.exists():
                r2.refuse_running({'r2modman.exe'})

        with self.assertRaisesRegex(r2.Refusal, 'Rollback incomplete'):
            self.invoke(quiet=gate)
        self.assertFalse(previous.exists())
        transactions = list(self.layout.backups.glob('*-*-*'))
        self.assertEqual(1, len(transactions))
        self.assertEqual(b'old cache', (transactions[0] / 'cache-previous' / r2.DLL).read_bytes())
        self.assertTrue((self.layout.backups / '.install-lock').is_dir())
        with self.assertRaisesRegex(r2.Refusal, 'interrupted run holds'):
            self.invoke()

    def test_changes_during_stage_stop_before_promotion(self):
        self.old_trees()
        stage = r2.stage_tree

        def stage_and_change(path, files):
            stage(path, files)
            self.layout.mods.write_bytes(RECORD + b'\r\n')

        with patch.object(r2, 'stage_tree', stage_and_change):
            with self.assertRaisesRegex(r2.Refusal, 'TEST state changed during staging'):
                self.invoke()
        self.assertEqual(b'old cache', (self.layout.targets['cache'] / r2.DLL).read_bytes())
        self.assertEqual(b'old profile', (self.layout.targets['profile'] / r2.DLL).read_bytes())
        self.assertFalse((self.layout.backups / '.install-lock').exists())

    def test_rollback_on_second_tree_rename_failure(self):
        self.old_trees()
        move = r2.move_tree

        def fail_profile_stage(old, new):
            if old.name == 'profile-stage':
                raise OSError('Injected Windows rename failure')
            move(old, new)

        with patch.object(r2, 'move_tree', fail_profile_stage):
            with self.assertRaisesRegex(r2.Refusal, 'restored as before'):
                self.invoke()
        self.assertEqual(RECORD, self.layout.mods.read_bytes())
        for key, folder in self.layout.targets.items():
            self.assertEqual(f'old {key}'.encode(), (folder / r2.DLL).read_bytes())
            self.assertTrue((folder / 'obsolete.dll.old').exists())
        self.assertFalse((self.layout.backups / '.install-lock').exists())

    @unittest.skipUnless(os.name == 'nt', 'native directory junctions')
    def test_refuse_reparse_target(self):
        outside = self.appdata / 'outside'
        outside.mkdir()
        marker = outside / 'marker.txt'
        marker.write_text('untouched', encoding='utf-8')
        junction = self.layout.targets['profile']
        subprocess.run(['cmd.exe', '/d', '/c', 'mklink', '/J', str(junction), str(outside)],
                       check=True, capture_output=True)
        try:
            with self.assertRaisesRegex(r2.Refusal, 'reparse points'):
                self.invoke()
            self.assertEqual('untouched', marker.read_text(encoding='utf-8'))
            self.assertFalse(self.layout.backups.exists())
        finally:
            junction.rmdir()


if __name__ == '__main__':
    unittest.main(verbosity=2)

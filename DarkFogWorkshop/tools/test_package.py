"""python -X utf8 -B tools/test_package.py — synthetic files; never run a real worker."""
from contextlib import redirect_stdout
import io
import json
from pathlib import Path
import tempfile
import unittest
from unittest.mock import patch
import zipfile

import package as p
import auto_deploy_after_exit as d


class TestImport(unittest.TestCase):
    def setUp(self):
        base = Path(self.enterContext(tempfile.TemporaryDirectory())).resolve()
        root = base / p.NAME
        state, r2 = base / 'state', base / 'r2'
        profile = r2 / 'profiles/TEST'
        common = dict(WORK=base, STATE=state, TICKET=state / 'latest.json', ZIP=root / 'dist' / p.ZIP.name)
        self.enterContext(patch.multiple(p, ROOT=root, LOG=state / 'test.log', **common))
        self.enterContext(patch.multiple(d, R2=r2, PROFILE=profile, MODS=profile / 'mods.yml',
                                        CACHE=r2 / 'cache' / p.PKG / p.VERSION,
                                        PLUGIN=profile / 'BepInEx/plugins' / p.PKG, **common))
        self.start = self.enterContext(patch.object(p.subprocess, 'Popen'))
        self.start.return_value.wait.return_value = 0
        self.close = self.enterContext(patch.object(d, 'close_r2'))
        self.probe = self.enterContext(patch.object(d, 'blockers', return_value={}))
        self.sleep = self.enterContext(patch.object(d.time, 'sleep'))
        self.enterContext(redirect_stdout(io.StringIO()))
        self.dll = root / 'bin/Release/netstandard2.1' / p.DLL
        for folder in (d.PLUGIN, d.CACHE, self.dll.parent, p.ZIP.parent, root / 'tools'):
            folder.mkdir(parents=True)
        (root / 'tools/auto_deploy_after_exit.py').touch()
        for f in p.FILES:
            (self.dll if f == p.DLL else root / f).write_bytes(b'MZold-' + f.encode())
        (root / 'manifest.json').write_text(json.dumps(dict(name=p.NAME, version_number=p.VERSION)))
        self.enterContext(patch.object(d, 'ONLINE_DLL', p.sha(self.dll.read_bytes())))
        old = p.pack(d.ONLINE_DLL)
        self.online = p.ZIP.with_name('TTenYX-' + p.ZIP.name)
        self.online.write_bytes(old)
        self.enterContext(patch.object(d, 'ONLINE_SHA', p.sha(old)))
        for f, data in p.unpack(old, d.ONLINE_DLL).items():
            (d.CACHE / f).write_bytes(data)
            (d.PLUGIN / (f + '.old')).write_bytes(data)
        d.MODS.write_bytes(('''- manifestVersion: 1
  name: Other
  description: 其他
  enabled: false
- manifestVersion: 1
  name: TTenYX-DarkFogWorkshop
  authorName: TTenYX
  displayName: DarkFogWorkshop
  versionNumber: {major: 1, minor: 1, patch: 8}
  installMode: managed
  enabled: false
  onlineSource: true
- manifestVersion: 1
  name: Last
  onlineSource: true''').replace('\n', '\r\n').encode())
        self.before = d.snapshot()[0]

    def queue(self, content=b'MZnew'):
        self.dll.write_bytes(content)
        p.queue(p.sha(content))
        self.assertEqual(Path(self.start.call_args.args[0][0]).name, 'pythonw.exe')
        return json.loads(d.TICKET.read_bytes())['id']

    def test_wait_latest_backup_and_repeat(self):
        old, current = self.queue(), self.queue(b'MZlatest')
        d.watch(old)
        self.assertFalse(self.probe.called)
        manager = {1: 'r2modman.exe'}
        sequence = iter([{**manager, 2: d.GAME}, manager, manager, manager, {}, {}, {}])
        self.probe.side_effect = lambda: next(sequence, {})
        d.watch(current)
        self.close.assert_called_once_with(manager)
        self.assertEqual(self.sleep.call_count, 5)
        self.assertEqual((d.PLUGIN / p.DLL).read_bytes(), b'MZlatest')
        self.assertEqual(d.MODS.read_bytes(), self.before[d.MODS].replace(
            b'enabled: false\r\n  onlineSource: true', b'enabled: true\r\n  onlineSource: false'))
        self.assertEqual(p.sha(self.online.read_bytes()), d.ONLINE_SHA)
        d.watch(self.queue(b'MZlatest'))
        backup, = (d.STATE / 'backups').iterdir()
        with zipfile.ZipFile(backup) as z:
            for path, data in self.before.items():
                self.assertEqual(z.read(path.relative_to(d.R2).as_posix()), data)
        d.watch(self.queue(b'MZnewer'))
        self.assertEqual((d.CACHE / p.DLL).read_bytes(), b'MZnewer')

    def test_sha_and_version_before_queue(self):
        with self.assertRaisesRegex(RuntimeError, 'SHA-256'):
            p.queue('0' * 64)
        (p.ROOT / 'manifest.json').write_text('{"name":"DarkFogWorkshop","version_number":"1.1.9"}')
        with self.assertRaisesRegex(RuntimeError, 'package/version'):
            p.queue(d.ONLINE_DLL)
        self.assertFalse(self.start.called)
        self.assertFalse(p.ZIP.exists())

    def test_reject_unapproved_dist(self):
        request = self.queue()
        p.ZIP.write_bytes(self.online.read_bytes())
        with self.assertRaisesRegex(RuntimeError, 'unapproved'):
            d.watch(request)
        self.assertEqual(d.snapshot()[0], self.before)

    def test_unknown_files(self):
        request = self.queue()
        extra = d.PLUGIN / 'user.cfg'
        extra.write_bytes(b'important')
        with self.assertRaisesRegex(RuntimeError, 'unknown files'):
            d.watch(request)
        self.assertEqual(extra.read_bytes(), b'important')
        self.assertFalse((d.STATE / 'backups').exists())

    def test_duplicate_entry(self):
        with self.assertRaisesRegex(RuntimeError, 'ambiguous'):
            d.patch_entry(self.before[d.MODS] + b'\n' + self.before[d.MODS])

    def test_unknown_same_name(self):
        request = self.queue()
        for path in (d.PLUGIN / (p.DLL + '.old'), d.CACHE / p.DLL):
            path.write_bytes(b'MZunknown')
        with self.assertRaisesRegex(RuntimeError, 'known online'):
            d.watch(request)
        self.assertEqual((d.CACHE / p.DLL).read_bytes(), b'MZunknown')

    def test_rollback_after_yaml(self):
        request = self.queue()
        def fail_receipt(path, data):
            if path == d.TICKET:
                raise OSError('receipt failure')
            p.atomic(path, data)
        with patch.object(d, 'atomic', side_effect=fail_receipt), self.assertRaisesRegex(OSError, 'receipt'):
            d.watch(request)
        self.assertEqual(d.snapshot()[0], self.before)
        self.assertIn('ROLLBACK verified', p.LOG.read_text(encoding='utf-8'))

    def test_concurrent_edit(self):
        request = self.queue()
        real_backup = d.backup
        def alter_mods(before, req):
            real_backup(before, req)
            d.MODS.write_bytes(before[d.MODS] + b'\r\n# user edit')
        with patch.object(d, 'backup', side_effect=alter_mods), self.assertRaisesRegex(RuntimeError, 'TEST changed'):
            d.watch(request)
        self.assertTrue(d.MODS.read_bytes().endswith(b'# user edit'))
        self.assertEqual((d.CACHE / p.DLL).read_bytes(), self.before[d.CACHE / p.DLL])


if __name__ == '__main__':
    unittest.main(verbosity=2)

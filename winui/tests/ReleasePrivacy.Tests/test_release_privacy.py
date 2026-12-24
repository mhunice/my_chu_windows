"""Synthetic release-privacy regression tests; never reads real user data.
Run: python -B -m unittest discover -s winui/tests/ReleasePrivacy.Tests -v
"""
import contextlib
import importlib.util
import io
import json
from pathlib import Path
import stat
import tempfile
import unittest
import zipfile

SCRIPT = Path(__file__).resolve().parents[3] / 'scripts' / 'audit_windows_release.py'
spec = importlib.util.spec_from_file_location('release_privacy', SCRIPT)
privacy = importlib.util.module_from_spec(spec)
spec.loader.exec_module(privacy)


class ReleasePrivacyTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.root = Path(self.temp.name)

    def tearDown(self):
        self.temp.cleanup()

    def archive(self, entries):
        path = self.root / 'test.zip'
        with zipfile.ZipFile(path, 'w') as archive:
            for name, content in entries:
                archive.writestr(name, content)
        return path

    def run_cli(self, *args):
        output = io.StringIO()
        with contextlib.redirect_stdout(output):
            code = privacy.main(list(map(str, args)))
        return code, json.loads(output.getvalue()), output.getvalue()

    def test_good_runtime_and_assets(self):
        archive = self.archive([
            ('MyCHU/MyChu.WinUI.exe', b'MZ synthetic'),
            ('MyCHU/resources.pri', b'PRI synthetic'),
            ('MyCHU/runtime.nativepri', b'synthetic'),
            ('MyCHU/MyChu.WinUI.runtimeconfig.json', b'{}'),
            ('MyCHU/MyChu.WinUI.deps.json', b'{}'),
            ('MyCHU/Assets/Map/campuses.json', b'{}'),
            ('MyCHU/Assets/Dorm/catalog.json', b'{}'),
            ('MyCHU/Assets/Holidays/2026.json', b'{}'),
            ('MyCHU/Assets/open_source/catalog.json', b'{}'),
            ('MyCHU/en-US/Microsoft.UI.Xaml.dll.mui', b'synthetic'),
            ('MyCHU/Microsoft.UI.Xaml/Assets/icon.png', b'not allowed'),
        ])
        audit = privacy.Audit()
        audit.archive(archive)
        self.assertEqual({'not-allowlisted'}, {category for _, category in audit.findings})
        self.assertEqual(1, len(audit.findings))

    def test_sdk_resources_require_exact_content_and_path(self):
        # Synthetic fixture hash; never weakens the production allowlist.
        key = 'workloads.json'
        original = privacy.SDK_HASHES[key]
        try:
            privacy.SDK_HASHES[key] = privacy.hashlib.sha256(b'{}').hexdigest()
            audit = privacy.Audit()
            audit.archive(self.archive([('MyCHU/workloads.json', b'{}')]))
            self.assertFalse(audit.findings)
            audit = privacy.Audit()
            audit.archive(self.archive([('MyCHU/workloads.json', b'{"changed":true}')]))
            self.assertIn('sdk-resource-hash-mismatch', {c for _, c in audit.findings})
            audit = privacy.Audit()
            audit.archive(self.archive([('elsewhere/workloads.json', b'{}')]))
            self.assertIn('unapproved-json', {c for _, c in audit.findings})
        finally:
            privacy.SDK_HASHES[key] = original

    def test_user_state_and_secrets_blocked(self):
        entries = [(name, b'synthetic') for name in (
            'credentials.bin', 'mail-session.bin', 'mobile-campus-token.txt',
            'session.json', 'WebView2/Default/Network/Cookies',
            'Login Data', 'EBWebView/Default/Preferences', 'private.pfx',
            'private.key', 'private.pem', 'trace.log', 'cache.db', 'cache.sqlite',
            'crash.dmp', 'MyChu.WinUI.pdb', 'unapproved.json',
        )]
        audit = privacy.Audit()
        audit.archive(self.archive(entries))
        self.assertGreaterEqual(len(audit.findings), len(entries))

    def test_good_directory(self):
        (self.root / 'app.exe').write_bytes(b'MZ synthetic')
        (self.root / 'resources.pri').write_bytes(b'PRI synthetic')
        (self.root / 'Assets' / 'Map').mkdir(parents=True)
        (self.root / 'Assets' / 'Map' / 'public.json').write_text('{}')
        code, report, _ = self.run_cli('--directory', self.root)
        self.assertEqual(0, code)
        self.assertTrue(report['ok'])

    def test_utf8_utf16_secret_detection_no_values_in_output(self):
        secret = 'SYNTHETIC-PRIVATE-TEST-VALUE'
        values = self.root / 'private.json'
        values.write_text(json.dumps([secret]), encoding='utf-8')
        archive = self.archive([
            ('Assets/Map/one.json', json.dumps({'x': secret}).encode()),
            ('resources.pri', secret.encode('utf-16le')),
            ('Assets/Map/' + secret + '.json', b'{}'),
        ])
        code, report, output = self.run_cli('--archive', archive, '--deny-values-file', values)
        self.assertEqual(1, code)
        self.assertFalse(report['ok'])
        self.assertEqual(2, sum(f['category'] == 'denied-content' for f in report['findings']))
        self.assertNotIn(secret, output)

    def test_private_key_marker_without_configuration(self):
        audit = privacy.Audit()
        audit.archive(self.archive([('resources.pri', b'-----BEGIN PRIVATE KEY-----')]))
        self.assertIn('private-material-marker', {c for _, c in audit.findings})

    def test_zip_slip_windows_paths_and_duplicates(self):
        archive = self.archive([
            ('../app.exe', b''), ('C:/app.exe', b''), ('a\\..\\app.exe', b''),
            ('app.exe:stream', b''), ('app.exe', b''), ('APP.EXE', b''),
        ])
        audit = privacy.Audit()
        audit.archive(archive)
        categories = {c for _, c in audit.findings}
        self.assertIn('unsafe-path', categories)
        self.assertIn('duplicate-entry', categories)

    def test_symlink_in_archive(self):
        archive = self.root / 'link.zip'
        with zipfile.ZipFile(archive, 'w') as output:
            entry = zipfile.ZipInfo('app.exe')
            entry.create_system = 3
            entry.external_attr = (stat.S_IFLNK | 0o777) << 16
            output.writestr(entry, 'somewhere')
        audit = privacy.Audit()
        audit.archive(archive)
        self.assertIn('link-or-reparse-point', {c for _, c in audit.findings})

    def test_installer_requires_exact_payload(self):
        payload = self.archive([('MyCHU/app.exe', b'MZ synthetic')])
        installer = self.root / 'setup.exe'
        installer.write_bytes(b'MZ prefix' + payload.read_bytes() + b'suffix')
        code, report, _ = self.run_cli('--installer', installer, '--payload', payload)
        self.assertEqual(0, code)
        installer.write_bytes(b'MZ wrong payload')
        code, report, _ = self.run_cli('--installer', installer, '--payload', payload)
        self.assertEqual(1, code)
        self.assertIn('exact-payload-not-embedded', {f['category'] for f in report['findings']})
        code, _, _ = self.run_cli('--installer', installer)
        self.assertEqual(1, code)

    def test_invalid_private_configuration_is_sanitized(self):
        values = self.root / 'private.json'
        values.write_text('{SYNTHETIC-DO-NOT-ECHO invalid')
        code, _, output = self.run_cli('--payload', 'absent.zip', '--deny-values-file', values)
        self.assertEqual(2, code)
        self.assertNotIn('SYNTHETIC-DO-NOT-ECHO', output)

    def test_invalid_archive_and_empty_archive_fail_closed(self):
        bad = self.root / 'bad.zip'
        bad.write_bytes(b'not a zip')
        self.assertEqual(1, self.run_cli('--archive', bad)[0])
        self.assertEqual(1, self.run_cli('--archive', self.archive([]))[0])

    def test_empty_directory_fails_closed(self):
        self.assertEqual(1, self.run_cli('--directory', self.root)[0])

    def test_chunk_boundary_detection(self):
        secret = 'synthetic-boundary-secret'
        audit = privacy.Audit([secret])
        data = b'x' * (privacy.CHUNK - 5) + secret.encode('utf-16le')
        audit.scan(io.BytesIO(data), 'resources.pri')
        self.assertIn(('resources.pri', 'denied-content'), audit.findings)


if __name__ == '__main__':
    unittest.main()

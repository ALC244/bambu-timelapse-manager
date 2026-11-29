"""Offline Linux bridge tests. All Docker and curl calls are mocked."""
import contextlib
import io
import json
import os
import runpy
import sys
import tempfile
import unittest
from pathlib import Path
from unittest.mock import patch

SOURCE = Path(sys.argv.pop(1)).resolve()


class BridgeFixture(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.TemporaryDirectory(prefix='btm-tests-')
        self.previous = os.getcwd()
        os.chdir(self.tmp.name)
        Path('.env').write_text('PRINTER_HOST=printer.local\nACCESS_CODE="fake-test-secret"\n')
        self.bridge = runpy.run_path(str(SOURCE), run_name='bridge_test')

    def tearDown(self):
        os.chdir(self.previous)
        self.tmp.cleanup()

class BridgeTests(BridgeFixture):
    def test_redacts_bare_secret_before_output(self):
        self.assertNotIn('fake-test-secret', self.bridge['redact']('server said fake-test-secret'))

    def test_emitted_json_is_redacted_recursively(self):
        output = io.StringIO()
        with contextlib.redirect_stdout(output):
            self.bridge['emit']({'value': ['fake-test-secret']})
        self.assertNotIn('fake-test-secret', output.getvalue())

    def test_curl_uses_stdin_and_only_ftps_listing(self):
        captured = {}
        def fake_run(args, **kwargs):
            captured.update(args=args, **kwargs)
            return type('Result', (), {'returncode': 0, 'stdout': '', 'stderr': ''})()
        with patch('subprocess.run', side_effect=fake_run):
            self.bridge['curl_listing']('/timelapse/')
        self.assertNotIn('fake-test-secret', ' '.join(captured['args']))
        self.assertIn('fake-test-secret', captured['input'])
        self.assertIn('ftps://printer.local:990/timelapse/', captured['args'])
        self.assertNotIn('DELE', ' '.join(captured['args']))

    def test_unsupported_mlsd_falls_back_to_list(self):
        responses = [type('Result', (), {'returncode': 1, 'stdout': '', 'stderr': 'MLSD unsupported'})(),
                     type('Result', (), {'returncode': 0, 'stdout': 'listing', 'stderr': ''})()]
        with patch('subprocess.run', side_effect=responses) as mock:
            self.assertEqual('listing', self.bridge['listing']('/timelapse/'))
        self.assertIn('MLSD', mock.call_args_list[0].args[0])
        self.assertNotIn('MLSD', mock.call_args_list[1].args[0])

    def test_auth_error_masks_actual_secret(self):
        response = type('Result', (), {'returncode': 67, 'stdout': '', 'stderr': 'denied fake-test-secret'})()
        with patch('subprocess.run', return_value=response):
            with self.assertRaises(RuntimeError) as error:
                self.bridge['curl_listing']('/timelapse/')
        self.assertNotIn('fake-test-secret', str(error.exception))

    def test_unknown_action_never_invokes_docker(self):
        with patch.object(sys, 'argv', ['bridge', 'delete']), patch('subprocess.run') as mock:
            with self.assertRaises(RuntimeError):
                self.bridge['main']()
        mock.assert_not_called()

    def test_restart_targets_sync_only(self):
        response = type('Result', (), {'returncode': 0, 'stdout': '', 'stderr': ''})()
        with patch.object(sys, 'argv', ['bridge', 'sync']), patch('subprocess.run', return_value=response) as mock, contextlib.redirect_stdout(io.StringIO()):
            self.bridge['main']()
        self.assertEqual(['docker', 'compose', 'restart', 'bambu-timelapse-sync'], mock.call_args.args[0])

    def test_recursive_parser_skips_links_and_parents(self):
        entries = list(self.bridge['parse_listing']('type=pdir; ..\ntype=dir; cache\ntype=file;size=123; movie.mp4'))
        self.assertEqual([('cache', True, 0), ('movie.mp4', False, 123)], entries)


class ConfigurationTests(BridgeFixture):
    def setUp(self):
        super().setUp()
        Path('compose.yaml').write_text('services: {}\n')
        self.started = 0
        self.fail_once = False
        self.dry_run = 'true'
        self.keep_remote = 'true'
        self.container_mode = 'true'
        self.source = '/mnt/c/Video Test'
        self.original_is_dir = Path.is_dir
        self.directory_mock = patch.object(Path, 'is_dir', lambda path: str(path) == self.source or self.original_is_dir(path))
        self.directory_mock.start()
        self.process_mock = patch('subprocess.run', side_effect=self.fake_process)
        self.process_mock.start()

    def tearDown(self):
        self.process_mock.stop()
        self.directory_mock.stop()
        super().tearDown()

    def fake_process(self, args, **kwargs):
        result = ''
        if args[:2] == ['wslpath', '-u']:
            result = self.source
        elif args[:2] == ['wslpath', '-w']:
            result = r'C:\Video Test'
        elif args[:4] == ['docker', 'compose', 'config', '--format']:
            env = self.bridge['read_env']()
            source = env.get('BTM_VIDEO_DIRECTORY_WSL', '/mnt/c/old') if Path('compose.override.yaml').exists() else '/mnt/c/old'
            override = json.loads(Path('compose.override.yaml').read_text().split('\n', 1)[1]) if Path('compose.override.yaml').exists() else {}
            mode = override.get('services', {}).get('bambu-storage-cleanup', {}).get('environment', {}).get('DRY_RUN', self.dry_run)
            services = {}
            for name in self.bridge['SERVICES']:
                services[name] = {'environment': {'PRINTER_HOST': env.get('PRINTER_HOST'), 'ACCESS_CODE': env.get('ACCESS_CODE'),
                    'DRY_RUN': mode, 'KEEP_REMOTE': self.keep_remote},
                    'volumes': [{'type': 'bind', 'source': source, 'target': '/data', 'read_only': name.endswith('cleanup')}]}
            result = json.dumps({'services': services})
        elif args[:3] == ['docker', 'compose', 'up']:
            self.started += 1
            if self.fail_once and self.started == 1:
                return type('Result', (), {'returncode': 1, 'stdout': '', 'stderr': 'simulated Docker failure'})()
            if Path('compose.override.yaml').exists():
                override = json.loads(Path('compose.override.yaml').read_text().split('\n', 1)[1])
                self.container_mode = override['services']['bambu-storage-cleanup'].get('environment', {}).get('DRY_RUN', self.dry_run)
            else:
                self.container_mode = self.dry_run
        elif args[:3] == ['docker', 'compose', 'ps']:
            result = 'fake-container'
        elif args[:2] == ['docker', 'inspect']:
            result = json.dumps([{'Config': {'Env': ['DRY_RUN=' + self.container_mode]}}])
        else:
            raise AssertionError('Unexpected process ' + repr(args[:4]))
        return type('Result', (), {'returncode': 0, 'stdout': result, 'stderr': ''})()

    def apply(self, **changes):
        request = {'printerHost': 'printer.example', 'accessCode': '', 'videoDirectory': r'C:\Video Test',
                   'revision': self.bridge['revision']()}
        request.update(changes)
        with patch.object(sys, 'stdin', io.StringIO(json.dumps(request))):
            return self.bridge['configure']()

    def test_configuration_read_does_not_reveal_code_or_write_files(self):
        before = set(Path('.').iterdir())
        config = self.bridge['configuration']()
        self.assertTrue(config['hasAccessCode'])
        self.assertNotIn('fake-test-secret', json.dumps(config))
        self.assertEqual(before, set(Path('.').iterdir()))

    def test_applies_shared_destination_and_preserves_cleanup(self):
        original = Path('compose.yaml').read_bytes()
        self.apply(accessCode='ABCD1234')
        env = self.bridge['read_env']()
        self.assertEqual('ABCD1234', env['ACCESS_CODE'])
        self.assertEqual(self.source, env['BTM_VIDEO_DIRECTORY_WSL'])
        self.assertEqual(original, Path('compose.yaml').read_bytes())
        override = json.loads(Path('compose.override.yaml').read_text().split('\n', 1)[1])
        self.assertTrue(override['services']['bambu-storage-cleanup']['volumes'][0]['read_only'])
        self.assertEqual(1, self.started)
        self.assertEqual(0o600, Path('.env').stat().st_mode & 0o777)
        self.assertEqual(0o700, Path('.btm-backups').stat().st_mode & 0o777)

    def test_empty_code_preserves_existing_code(self):
        self.apply()
        self.assertEqual('fake-test-secret', self.bridge['read_env']()['ACCESS_CODE'])

    def test_stale_revision_never_changes_files(self):
        before = Path('.env').read_bytes()
        with self.assertRaises(RuntimeError):
            self.apply(revision='stale')
        self.assertEqual(before, Path('.env').read_bytes())
        self.assertEqual(0, self.started)

    def test_does_not_overwrite_custom_override(self):
        Path('compose.override.yaml').write_text('custom configuration')
        with self.assertRaises(RuntimeError):
            self.apply()
        self.assertEqual('custom configuration', Path('compose.override.yaml').read_text())

    def test_active_cleanup_is_rejected_without_changes(self):
        self.dry_run = 'false'
        before = Path('.env').read_bytes()
        with self.assertRaises(RuntimeError):
            self.apply()
        self.assertEqual(before, Path('.env').read_bytes())
        self.assertFalse(Path('compose.override.yaml').exists())

    def test_remote_deletion_enabled_is_rejected(self):
        self.keep_remote = 'false'
        with self.assertRaises(RuntimeError):
            self.apply()
        self.assertEqual(0, self.started)

    def test_explicit_mode_change_preserves_base_and_read_only_backups(self):
        original = Path('compose.yaml').read_bytes()
        self.apply(cleanupDryRun=False)
        override = json.loads(Path('compose.override.yaml').read_text().split('\n', 1)[1])
        cleanup = override['services']['bambu-storage-cleanup']
        self.assertEqual('false', cleanup['environment']['DRY_RUN'])
        self.assertTrue(cleanup['volumes'][0]['read_only'])
        self.assertEqual(original, Path('compose.yaml').read_bytes())
        self.assertEqual('false', self.bridge['compose_model']()['services']['bambu-storage-cleanup']['environment']['DRY_RUN'])
        self.apply(cleanupDryRun=True)
        self.assertTrue(self.bridge['configuration']()['cleanupDryRun'])

    def test_mode_change_failure_restores_previous_mode(self):
        self.fail_once = True
        with self.assertRaises(RuntimeError):
            self.apply(cleanupDryRun=False)
        self.assertFalse(Path('compose.override.yaml').exists())
        self.assertTrue(self.bridge['configuration']()['cleanupDryRun'])
        self.assertEqual(2, self.started)

    def test_mode_change_requires_a_boolean(self):
        with self.assertRaises(RuntimeError):
            self.apply(cleanupDryRun='false')
        self.assertEqual(0, self.started)

    def test_unverified_container_mode_rolls_back_before_reporting_success(self):
        with patch.dict(self.bridge['configure'].__globals__, running_cleanup_mode=lambda: None):
            with self.assertRaises(RuntimeError):
                self.apply(cleanupDryRun=False)
        self.assertFalse(Path('compose.override.yaml').exists())
        self.assertEqual('true', self.container_mode)
        self.assertEqual(2, self.started)

    def test_explicit_mode_still_rejects_stale_revision(self):
        with self.assertRaises(RuntimeError):
            self.apply(cleanupDryRun=False, revision='stale')
        self.assertEqual(0, self.started)

    def test_regular_configuration_preserves_managed_dry_run_override(self):
        self.dry_run = 'false'
        self.apply(cleanupDryRun=True)
        self.apply()
        self.assertTrue(self.bridge['configuration']()['cleanupDryRun'])

    def test_docker_failure_restores_files_and_reapplies_previous_config(self):
        self.fail_once = True
        original = Path('.env').read_bytes()
        with self.assertRaises(RuntimeError):
            self.apply(accessCode='ABCD1234')
        self.assertEqual(original, Path('.env').read_bytes())
        self.assertFalse(Path('compose.override.yaml').exists())
        self.assertEqual(2, self.started)

    def test_env_update_preserves_unrelated_settings_and_deduplicates(self):
        text = '# comment\nOTHER=value\nPRINTER_HOST=one\nPRINTER_HOST=two\n'
        result = self.bridge['update_env'](text, {'PRINTER_HOST': 'printer.local'})
        self.assertIn('OTHER=value', result)
        self.assertIn('# comment', result)
        self.assertEqual(1, result.count('PRINTER_HOST='))


unittest.main(verbosity=2)

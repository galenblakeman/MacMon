import base64
import hashlib
import importlib.util
import pathlib
import tempfile
import unittest
from unittest.mock import patch

spec = importlib.util.spec_from_file_location('fetch_shared', pathlib.Path(__file__).resolve().parents[1] / 'fetch-shared-packages.py')
fetch_shared = importlib.util.module_from_spec(spec)
spec.loader.exec_module(fetch_shared)


class SharedArchiveTests(unittest.TestCase):
    def manifest(self):
        return dict(archiveRelease='https://example.invalid/pinned', packages=[
            dict(id=name, version='1.0.0', sha256=hashlib.sha256(data).hexdigest(),
                 contentHash=base64.b64encode(hashlib.sha512(data).digest()).decode())
            for name, data in [('First', b'first'), ('Second', b'second')]])

    def test_exact_archives_are_staged(self):
        with tempfile.TemporaryDirectory() as root:
            fetch_shared.stage_packages(self.manifest(), root,
                lambda url: b'first' if url.endswith('First.1.0.0.nupkg') else b'second')
            self.assertEqual((pathlib.Path(root) / 'Second.1.0.0.nupkg').read_bytes(), b'second')

    def test_modified_archive_leaves_no_partial_set(self):
        with tempfile.TemporaryDirectory() as root:
            with self.assertRaises(ValueError):
                fetch_shared.stage_packages(self.manifest(), root,
                    lambda url: b'first' if url.endswith('First.1.0.0.nupkg') else b'modified')
            self.assertEqual(list(pathlib.Path(root).iterdir()), [])

    def test_existing_package_identity_is_not_overwritten(self):
        with tempfile.TemporaryDirectory() as root:
            target = pathlib.Path(root) / 'First.1.0.0.nupkg'
            target.write_bytes(b'existing')
            with self.assertRaises(ValueError):
                fetch_shared.stage_packages(self.manifest(), root, lambda _: b'first')
            self.assertEqual(target.read_bytes(), b'existing')

    def test_unpublished_identities_use_pinned_bootstrap_without_downloading_assets(self):
        manifest = self.manifest()
        manifest.update(archiveRelease=None, repository='https://github.com/example/WinMon.git')
        with tempfile.TemporaryDirectory() as directory, patch.object(fetch_shared.subprocess, 'run') as run, patch.object(fetch_shared, 'download') as download:
            root = pathlib.Path(directory)
            fetch_shared.prepare_packages(root, manifest)
            self.assertEqual(run.call_count, 2)
            self.assertEqual(run.call_args_list[0].args[0][:5], ['git', 'clone', '--filter=blob:none', '--no-checkout', manifest['repository']])
            self.assertEqual(run.call_args_list[1].args[0][:2], ['bash', str(root / 'tools/bootstrap-shared.sh')])
            download.assert_not_called()

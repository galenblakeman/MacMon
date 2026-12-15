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
        return dict(archiveBaseUrl='https://example.invalid/pinned', packages=[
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

    def test_content_hash_mismatch_leaves_no_partial_set(self):
        manifest = self.manifest()
        manifest['packages'][1]['contentHash'] = 'incorrect SHA-512'
        with tempfile.TemporaryDirectory() as root:
            with self.assertRaises(ValueError):
                fetch_shared.stage_packages(manifest, root,
                    lambda name: b'first' if name.startswith('First.') else b'second')
            self.assertEqual(list(pathlib.Path(root).iterdir()), [])

    def test_late_identity_conflict_does_not_stage_earlier_packages(self):
        with tempfile.TemporaryDirectory() as root:
            target = pathlib.Path(root) / 'Second.1.0.0.nupkg'
            target.write_bytes(b'preserved')
            with self.assertRaises(ValueError):
                fetch_shared.stage_packages(self.manifest(), root,
                    lambda name: b'first' if name.startswith('First.') else b'second')
            self.assertEqual(target.read_bytes(), b'preserved')
            self.assertEqual(list(pathlib.Path(root).iterdir()), [target])

    def test_repeated_staging_preserves_matching_identity(self):
        with tempfile.TemporaryDirectory() as root:
            fetch = lambda name: b'first' if name.startswith('First.') else b'second'
            fetch_shared.stage_packages(self.manifest(), root, fetch)
            target = pathlib.Path(root) / 'First.1.0.0.nupkg'
            before = target.stat()
            fetch_shared.stage_packages(self.manifest(), root, fetch)
            self.assertEqual(target.stat().st_ino, before.st_ino)
            self.assertEqual(target.stat().st_mtime_ns, before.st_mtime_ns)

    def test_local_canonical_feed_is_verified_and_staged(self):
        with tempfile.TemporaryDirectory() as directory:
            root = pathlib.Path(directory)
            source = root / 'canonical'
            source.mkdir()
            (source / 'First.1.0.0.nupkg').write_bytes(b'first')
            (source / 'Second.1.0.0.nupkg').write_bytes(b'second')
            with patch.object(fetch_shared, 'download') as download:
                fetch_shared.prepare_packages(root, self.manifest(), source)
                download.assert_not_called()
            target = root / 'artifacts/local-feed/Second.1.0.0.nupkg'
            self.assertEqual(target.read_bytes(), b'second')

    def test_remote_uses_the_manifest_base_url(self):
        manifest = self.manifest()
        with tempfile.TemporaryDirectory() as directory, patch.object(
            fetch_shared, 'download', side_effect=[b'first', b'second']
        ) as download:
            fetch_shared.prepare_packages(pathlib.Path(directory), manifest)
            self.assertEqual([call.args[0] for call in download.call_args_list], [
                manifest['archiveBaseUrl'] + '/First.1.0.0.nupkg',
                manifest['archiveBaseUrl'] + '/Second.1.0.0.nupkg',
            ])

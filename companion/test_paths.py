import os
from pathlib import Path
import tempfile
import unittest
from unittest.mock import patch

from paths import prepare_paths

class PackagePathsTests(unittest.TestCase):
    def test_payload_persists_and_changed_build_keeps_runtime(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            payload = root / 'bundle/payload'
            managed = payload / 'bridge/versions/TerrariaBridge_test.dll'
            managed.parent.mkdir(parents=True)
            managed.write_bytes(b'first build')
            catalog = payload / 'companion/features.json'
            catalog.parent.mkdir()
            catalog.write_text('[]')
            with patch('paths.sys.frozen', True, create=True), patch('paths.sys._MEIPASS', str(root/'bundle'), create=True), patch.dict(os.environ, LOCALAPPDATA=str(root/'local')):
                base, runtime = prepare_paths()
                manifest = base.parent / 'bridge/current-bridge.txt'
                first = Path(manifest.read_text())
                self.assertEqual(first.read_bytes(), b'first build')
                (runtime/'bridge-token.txt').write_text('retain this session')
                self.assertEqual(prepare_paths(), (base, runtime))
                managed.write_bytes(b'new build')
                newer, newer_runtime = prepare_paths()
                self.assertNotEqual(newer, base)
                self.assertEqual(newer_runtime, runtime)
                self.assertEqual(first.read_bytes(), b'first build')
                self.assertEqual((runtime/'bridge-token.txt').read_text(), 'retain this session')

if __name__ == '__main__':
    unittest.main()

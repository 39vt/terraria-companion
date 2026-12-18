import json
import subprocess
import tempfile
import time
import unittest
from pathlib import Path

from client import BridgeClient

ROOT = Path(__file__).resolve().parent.parent

class BridgeIntegrationTests(unittest.TestCase):
    def test_actual_bridge_authentication_catalog_status_and_world_guard(self):
        config = ROOT/'companion/config.json'
        if not config.exists():
            self.skipTest('Run scripts/setup.ps1 to configure Terraria.')
        install = json.loads(config.read_text(encoding='utf-8-sig'))['install_path']
        with tempfile.TemporaryDirectory() as directory:
            runtime = Path(directory)
            token = 'integration-test-' + '0'*48
            process = subprocess.Popen([str(ROOT/'bridge/TerrariaCompanion.exe'),install,token,str(runtime),'--transport-test'], stdout=subprocess.PIPE, stderr=subprocess.PIPE)
            try:
                client = BridgeClient(runtime)
                deadline = time.monotonic()+8
                while True:
                    try:
                        status = client.request('status')
                        if status.get('ok'):
                            break
                    except (OSError, ValueError):
                        pass
                    if process.poll() is not None:
                        self.fail(process.communicate()[1].decode(errors='replace'))
                    if time.monotonic()>deadline:
                        self.fail('C# transport did not become ready')
                    time.sleep(.05)
                self.assertTrue(status['connected'])
                self.assertFalse(status['in_world'])
                catalog = client.request('features')
                self.assertEqual(len(catalog['features']),78)
                result = client.request('set','god_mode',True)
                self.assertFalse(result['ok'])
                self.assertIn('Enter a world',result['error'])
                (runtime/'bridge-token.txt').write_text('wrong-token')
                result = client.request('status')
                self.assertFalse(result['ok'])
                self.assertEqual(result['error'],'Authentication failed')
            finally:
                if process.poll() is None:
                    process.terminate()
                process.communicate(timeout=5)

if __name__ == '__main__':
    unittest.main()

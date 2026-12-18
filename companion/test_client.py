import json
import socket
import tempfile
import threading
import unittest
from pathlib import Path

from client import BridgeClient

class ClientTests(unittest.TestCase):
    def test_authenticated_request_and_response(self):
        with tempfile.TemporaryDirectory() as directory:
            runtime=Path(directory)
            (runtime/'bridge-token.txt').write_text('local-test-token')
            server=socket.socket()
            server.bind(('127.0.0.1',0)); server.listen(1)
            (runtime/'bridge-port.txt').write_text(str(server.getsockname()[1]))
            received=[]
            def serve():
                connection,_=server.accept()
                with connection:
                    request=json.loads(connection.makefile('rb').readline())
                    received.append(request)
                    connection.sendall(b'{"ok":true,"settings":{"god_mode":true}}\n')
                server.close()
            worker=threading.Thread(target=serve); worker.start()
            result=BridgeClient(runtime).request('set','god_mode',True)
            worker.join(2)
            self.assertTrue(result['ok'])
            self.assertEqual(received,[dict(token='local-test-token',op='set',key='god_mode',value=True)])

    def test_missing_token_is_error(self):
        with tempfile.TemporaryDirectory() as directory:
            with self.assertRaises(FileNotFoundError):
                BridgeClient(directory).request('status')

    def test_non_object_response_is_rejected(self):
        with tempfile.TemporaryDirectory() as directory:
            runtime=Path(directory)
            (runtime/'bridge-token.txt').write_text('test-token')
            server=socket.socket()
            server.bind(('127.0.0.1',0)); server.listen(1)
            (runtime/'bridge-port.txt').write_text(str(server.getsockname()[1]))
            def serve():
                connection,_=server.accept()
                with connection:
                    connection.makefile('rb').readline()
                    connection.sendall(b'[]\n')
                server.close()
            worker=threading.Thread(target=serve); worker.start()
            with self.assertRaisesRegex(ValueError,'Invalid bridge response'):
                BridgeClient(runtime).request('status')
            worker.join(2)

if __name__=='__main__': unittest.main()

import json
import socket
from pathlib import Path

class BridgeClient:
    def __init__(self, runtime=None, timeout=4.0):
        self.runtime = Path(runtime or Path(__file__).parent / 'runtime')
        self.timeout = timeout

    def request(self, op, key=None, value=None):
        token = (self.runtime / 'bridge-token.txt').read_text().strip()
        port_file = self.runtime / 'bridge-port.txt'
        port = int(port_file.read_text().strip()) if port_file.exists() else 18777
        message = {'token': token, 'op': op}
        if key is not None:
            message.update(key=key, value=value)
        with socket.create_connection(('127.0.0.1', port), self.timeout) as connection:
            connection.settimeout(self.timeout)
            connection.sendall(json.dumps(message).encode('utf-8') + b'\n')
            chunks = bytearray()
            while b'\n' not in chunks:
                block = connection.recv(8192)
                if not block:
                    raise ConnectionError('Bridge closed without a response')
                chunks.extend(block)
                if len(chunks) > 2_000_000:
                    raise ValueError('Bridge response exceeded size limit')
            response = json.loads(chunks.split(b'\n', 1)[0])
            if not isinstance(response, dict):
                raise ValueError('Invalid bridge response')
            return response

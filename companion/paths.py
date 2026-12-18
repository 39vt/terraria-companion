import hashlib
import os
from pathlib import Path
import shutil
import sys

def prepare_paths():
    if not getattr(sys, 'frozen', False):
        base = Path(__file__).resolve().parent
        return base, base / 'runtime'

    payload = Path(sys._MEIPASS) / 'payload'
    files = sorted(path for path in payload.rglob('*') if path.is_file())
    digest = hashlib.sha256()
    for path in files:
        digest.update(path.relative_to(payload).as_posix().encode())
        digest.update(path.read_bytes())
    home = Path(os.environ['LOCALAPPDATA']) / 'TerrariaCompanion'
    root = home / 'builds' / digest.hexdigest()[:24]

    for source in files:
        target = root / source.relative_to(payload)
        if not target.exists():
            target.parent.mkdir(parents=True, exist_ok=True)
            temporary = target.with_name(target.name + '.' + str(os.getpid()) + '.tmp')
            shutil.copyfile(source, temporary)
            os.replace(temporary, target)
    bridge = root / 'bridge'
    managed = list((bridge / 'versions').glob('TerrariaBridge_*.dll'))
    if len(managed) != 1:
        raise RuntimeError('The bundled bridge is incomplete.')
    manifest = bridge / 'current-bridge.txt'
    expected = str(managed[0])
    if not manifest.exists() or manifest.read_text(encoding='utf-8') != expected:
        manifest.write_text(expected, encoding='utf-8')
    runtime = home / 'runtime'
    runtime.mkdir(parents=True, exist_ok=True)
    return root / 'companion', runtime

BASE, RUNTIME = prepare_paths()

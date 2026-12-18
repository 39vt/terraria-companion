from pathlib import Path
import sys

root = Path(SPECPATH).parent
managed = Path((root / 'bridge/current-bridge.txt').read_text().strip())
datas = [
    (str(root / 'bridge' / name), 'payload/bridge')
    for name in ('Attach.exe', 'CompanionBootstrap.dll', '0Harmony.dll')
]
datas += [(str(managed), 'payload/bridge/versions')]
datas += [(str(root / 'companion' / name), 'payload/companion')
          for name in ('features.json', 'items.json', 'npcs.json', 'buffs.json')]
datas += [(str(root / 'packaging/THIRD_PARTY_NOTICES.txt'), 'payload')]
datas += [(str(Path(sys.base_prefix) / 'LICENSE.txt'), 'payload/licenses/Python')]
datas += [(str(root / 'tools/harmony/LICENSE'), 'payload/licenses/Harmony')]

a = Analysis([str(root / 'companion/app.py')], pathex=[str(root / 'companion')],
             binaries=[], datas=datas, hiddenimports=[], hookspath=[], hooksconfig={},
             runtime_hooks=[], excludes=['unittest'], noarchive=False, optimize=1)
pyz = PYZ(a.pure)
exe = EXE(pyz, a.scripts, a.binaries, a.datas, [], name='TerrariaCompanion',
          debug=False, bootloader_ignore_signals=False, strip=False, upx=False,
          console=False, disable_windowed_traceback=False)

# terraria companion

small in-game menu for vanilla terraria 1.4.6.2. 78 controls. single-player.

open `terrariacompanion.exe`, connect, then press `insert` in-game.

## build

requires windows x64, python 3.10, .net framework 4.8, xna 4, visual studio c++ build tools and a windows sdk.

```powershell
python -m pip install -r requirements.txt
.\scripts\setup.ps1 -terraria 'c:\games\terraria'
.\build_exe.ps1
```

output: `dist/terrariacompanion.exe`. no python installation needed to run it.

settings and extracted files: `%localappdata%/terrariacompanion`.

## source

```powershell
.\scripts\export.ps1
```

upload the contents of `github-source` to github. the zip is in `dist`.

terraria, recovered game source, local settings and build output are excluded.

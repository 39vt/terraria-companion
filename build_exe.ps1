$ErrorActionPreference = 'Stop'
Set-Location -LiteralPath $PSScriptRoot
& (Join-Path $PSScriptRoot 'bridge/build_attach.ps1')
if ($LASTEXITCODE -ne 0) { throw 'Bridge build failed' }
& python -m PyInstaller --noconfirm --clean --distpath (Join-Path $PSScriptRoot 'dist') --workpath (Join-Path $PSScriptRoot 'build/package') (Join-Path $PSScriptRoot 'packaging/TerrariaCompanion.spec')
if ($LASTEXITCODE -ne 0) { throw 'Single-file packaging failed' }
Get-Item -LiteralPath (Join-Path $PSScriptRoot 'dist/TerrariaCompanion.exe') | Select-Object FullName, Length

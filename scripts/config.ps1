$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$install = $env:TERRARIA_DIR
$config = Join-Path $root 'companion/config.json'
if (!$install -and (Test-Path -LiteralPath $config)) { $install = (Get-Content -LiteralPath $config -Raw | ConvertFrom-Json).install_path }
if (!$install -or !(Test-Path -LiteralPath (Join-Path $install 'Terraria.exe'))) { throw 'Run scripts/setup.ps1 -Terraria <game-directory> first.' }
$csc = Join-Path $env:WINDIR 'Microsoft.NET/Framework/v4.0.30319/csc.exe'
$gac = Join-Path $env:WINDIR 'Microsoft.NET/assembly/GAC_32'
$harmony = Join-Path $root 'tools/harmony/lib/net452/0Harmony.dll'
$refs = @((Join-Path $install 'Terraria.exe'), (Join-Path $root 'tools/references/ReLogic.dll'), $harmony, 'System.Web.Extensions.dll', 'System.Drawing.dll', 'System.Windows.Forms.dll')
$refs += (Get-ChildItem -LiteralPath (Join-Path $env:WINDIR 'Microsoft.NET/assembly/GAC_MSIL/System.Runtime') -Recurse -Filter System.Runtime.dll | Select-Object -First 1).FullName
foreach ($name in @('Microsoft.Xna.Framework', 'Microsoft.Xna.Framework.Game', 'Microsoft.Xna.Framework.Graphics')) {
    $dll = Get-ChildItem -LiteralPath (Join-Path $gac $name) -Recurse -Filter ($name + '.dll') | Select-Object -First 1
    if (!$dll) { throw "Missing XNA reference: $name" }
    $refs += $dll.FullName
}

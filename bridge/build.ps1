. (Join-Path (Split-Path -Parent $PSScriptRoot) 'scripts/config.ps1')
$arguments = @('/nologo','/target:exe','/platform:x86','/optimize+',('/out:' + (Join-Path $PSScriptRoot 'TerrariaCompanion.exe')))
$arguments += $refs | ForEach-Object { '/reference:' + $_ }
$arguments += (Join-Path $PSScriptRoot 'Launcher.cs'), (Join-Path $PSScriptRoot 'Companion.cs'), (Join-Path $PSScriptRoot 'LiveDiagnostics.cs'), (Join-Path $PSScriptRoot 'OverlayMenu.cs')
$arguments += (Join-Path $PSScriptRoot 'AdditionalFeatures.cs')
& $csc $arguments
if ($LASTEXITCODE -ne 0) { throw 'Bridge compilation failed' }
$harmonyDestination=Join-Path $PSScriptRoot '0Harmony.dll'
if(!(Test-Path -LiteralPath $harmonyDestination) -or (Get-FileHash -LiteralPath $harmony).Hash -ne (Get-FileHash -LiteralPath $harmonyDestination).Hash) {
    Copy-Item -LiteralPath $harmony -Destination $harmonyDestination -Force
}

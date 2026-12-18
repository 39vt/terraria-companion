param([Parameter(Mandatory = $true)][string]$Terraria)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$Terraria = (Resolve-Path -LiteralPath $Terraria).Path
$game = Join-Path $Terraria 'Terraria.exe'
if ((Get-FileHash -LiteralPath $game -Algorithm SHA256).Hash.ToLowerInvariant() -ne 'b328576badf48c4247d2c841dbce2c69f768d5e85491d21f72fc36c2d2d3bb01') { throw 'Unsupported Terraria build. Requires vanilla 1.4.6.2.' }
$tools = Join-Path $root 'tools'
New-Item -ItemType Directory -Path (Join-Path $tools 'references') -Force | Out-Null
$harmony = Join-Path $tools 'harmony/lib/net452/0Harmony.dll'
if (!(Test-Path -LiteralPath $harmony)) {
    $archive = Join-Path $tools 'harmony.zip'
    Invoke-WebRequest -Uri 'https://api.nuget.org/v3-flatcontainer/lib.harmony/2.3.3/lib.harmony.2.3.3.nupkg' -OutFile $archive
    if ((Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash.ToLowerInvariant() -ne '87b63ddb92f04fcb89c30b7ebae473c948dd65e80569eb94aef08b163bc3bf63') { throw 'Harmony download checksum mismatch.' }
    Expand-Archive -LiteralPath $archive -DestinationPath (Join-Path $tools 'harmony') -Force
}
$csc = Join-Path $env:WINDIR 'Microsoft.NET/Framework/v4.0.30319/csc.exe'
$extract = Join-Path $tools 'extract-reference.exe'
& $csc /nologo /target:exe /platform:x86 ("/out:$extract") (Join-Path $PSScriptRoot 'extract.cs')
if ($LASTEXITCODE -ne 0) { throw 'Reference helper compilation failed.' }
& $extract $game (Join-Path $tools 'references/ReLogic.dll')
if ($LASTEXITCODE -ne 0) { throw 'Reference extraction failed.' }
[IO.File]::WriteAllText((Join-Path $root 'companion/config.json'), (@{install_path = $Terraria} | ConvertTo-Json))
Write-Output 'ready'

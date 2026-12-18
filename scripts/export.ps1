$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$output = Join-Path $root 'github-source'
if (Test-Path -LiteralPath $output) { throw 'github-source already exists. Move or rename it before exporting again.' }
$files = @('readme.md', '.gitignore', '.gitattributes', 'requirements.txt', 'build_exe.ps1', 'Start Companion.bat', 'packaging/TerrariaCompanion.spec', 'packaging/THIRD_PARTY_NOTICES.txt', '.github/workflows/check.yml', 'bridge/TerrariaCompanion.exe.config')
foreach ($folder in @('bridge', 'scripts', 'companion')) {
    $extensions = if ($folder -eq 'companion') { @('.py') } else { @('.cs', '.cpp', '.ps1') }
    $files += Get-ChildItem -LiteralPath (Join-Path $root $folder) -File | Where-Object { $_.Extension -in $extensions -and $_.Name -ne 'capture_ui.py' } | ForEach-Object { $folder + '/' + $_.Name }
}
$files += @('features.json', 'items.json', 'npcs.json', 'buffs.json') | ForEach-Object { 'companion/' + $_ }
foreach ($file in $files) {
    $target = Join-Path $output $file
    New-Item -ItemType Directory -Path (Split-Path -Parent $target) -Force | Out-Null
    Copy-Item -LiteralPath (Join-Path $root $file) -Destination $target
}
New-Item -ItemType Directory -Path (Join-Path $root 'dist') -Force | Out-Null
$archive = Join-Path $root 'dist/terraria-companion-source.zip'
Add-Type -AssemblyName System.IO.Compression.FileSystem
[IO.Compression.ZipFile]::CreateFromDirectory($output, $archive)
Get-Item -LiteralPath $output, $archive | Select-Object FullName

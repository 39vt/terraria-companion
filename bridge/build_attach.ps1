$ErrorActionPreference='Stop'
& (Join-Path $PSScriptRoot 'build.ps1')
. (Join-Path (Split-Path -Parent $PSScriptRoot) 'scripts/config.ps1')
$versions=Join-Path $PSScriptRoot 'versions'
New-Item -ItemType Directory -Path $versions -Force | Out-Null
$bridge=Join-Path $versions ('TerrariaBridge_'+[DateTime]::UtcNow.ToString('yyyyMMddHHmmssfff')+'.dll')
$arguments=@('/nologo','/target:library','/platform:x86','/optimize+',('/out:'+$bridge))
$arguments+=$refs|ForEach-Object{'/reference:'+$_}
$arguments+=(Join-Path $PSScriptRoot 'Launcher.cs'),(Join-Path $PSScriptRoot 'Companion.cs'),(Join-Path $PSScriptRoot 'AttachEntry.cs'),(Join-Path $PSScriptRoot 'LiveDiagnostics.cs'),(Join-Path $PSScriptRoot 'OverlayMenu.cs')
$arguments+=(Join-Path $PSScriptRoot 'AdditionalFeatures.cs')
& $csc $arguments
if($LASTEXITCODE -ne 0){throw 'Managed bridge compilation failed'}
[IO.File]::WriteAllText((Join-Path $PSScriptRoot 'current-bridge.txt'),$bridge)
& $csc /nologo /platform:x86 /optimize+ /target:exe ('/out:'+(Join-Path $PSScriptRoot 'Attach.exe')) (Join-Path $PSScriptRoot 'Attach.cs')
if($LASTEXITCODE -ne 0){throw 'Attach client compilation failed'}
if((Test-Path -LiteralPath (Join-Path $PSScriptRoot 'CompanionBootstrap.dll')) -and (Get-Item -LiteralPath (Join-Path $PSScriptRoot 'CompanionBootstrap.dll')).LastWriteTimeUtc -ge (Get-Item -LiteralPath (Join-Path $PSScriptRoot 'Bootstrap.cpp')).LastWriteTimeUtc) { return }
$programFiles=${env:ProgramFiles(x86)}
$vswhere=Join-Path $programFiles 'Microsoft Visual Studio/Installer/vswhere.exe'
$vs=& $vswhere -latest -products '*' -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
if(!$vs){throw 'Install Visual Studio C++ build tools and a Windows SDK.'}
$vc=(Get-ChildItem -LiteralPath (Join-Path $vs 'VC/Tools/MSVC') -Directory | Sort-Object {[version]$_.Name} -Descending | Select-Object -First 1).FullName
$sdk=Join-Path $programFiles 'Windows Kits/10'
$sdkVersion=(Get-ChildItem -LiteralPath (Join-Path $sdk 'Include') -Directory | Sort-Object {[version]$_.Name} -Descending | Select-Object -First 1).Name
$native=@('/nologo','/LD','/MT','/O2','/EHsc',('/I'+$vc+'\include'),('/I'+$sdk+'\Include\'+$sdkVersion+'\um'),('/I'+$sdk+'\Include\'+$sdkVersion+'\shared'),('/I'+$sdk+'\Include\'+$sdkVersion+'\ucrt'),('/Fo'+(Join-Path $PSScriptRoot 'Bootstrap.obj')),(Join-Path $PSScriptRoot 'Bootstrap.cpp'),'/link',('/LIBPATH:'+$vc+'\lib\x86'),('/LIBPATH:'+$sdk+'\Lib\'+$sdkVersion+'\um\x86'),('/LIBPATH:'+$sdk+'\Lib\'+$sdkVersion+'\ucrt\x86'),'/EXPORT:StartCompanion=_StartCompanion@4',('/OUT:'+(Join-Path $PSScriptRoot 'CompanionBootstrap.dll')))
& ($vc+'\bin\Hostx64\x86\cl.exe') $native
if($LASTEXITCODE -ne 0){throw 'Native bootstrap compilation failed'}

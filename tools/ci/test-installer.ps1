# Silent install -> run -> silent uninstall. Verifies files appear/disappear and user data (backups!) is kept.
param(
    [Parameter(Mandatory)][string]$Setup,
    [Parameter(Mandatory)][string]$InstallDir
)
$ErrorActionPreference = 'Stop'
$log = Join-Path $env:RUNNER_TEMP 'install.log'
$p = Start-Process -FilePath $Setup -PassThru -Wait -ArgumentList @('/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', '/CURRENTUSER', "/DIR=$InstallDir", "/LOG=$log")
if ($p.ExitCode -ne 0) { if (Test-Path $log) { Get-Content $log -Tail 40 }; throw "Installer exit code $($p.ExitCode)" }

$exe = Join-Path $InstallDir 'SonicHotspotPersianManager.exe'
if (-not (Test-Path $exe)) { throw 'Executable missing after install' }
& "$PSScriptRoot\smoke-run.ps1" -Exe $exe -Seconds 12

$unins = Get-ChildItem $InstallDir -Filter 'unins*.exe' | Select-Object -First 1
if (-not $unins) { throw 'Uninstaller missing' }
Start-Process -FilePath $unins.FullName -Wait -ArgumentList @('/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART')
$deadline = (Get-Date).AddSeconds(40)
while ((Test-Path $exe) -and ((Get-Date) -lt $deadline)) { Start-Sleep -Milliseconds 500 }
if (Test-Path $exe) { throw 'Executable still present after uninstall' }

$data = Join-Path $env:LOCALAPPDATA 'SonicHotspot'
if (-not (Test-Path $data)) { throw 'User data folder missing: uninstalling the app must never delete backups' }
Write-Host 'Installer test passed: install, run, uninstall OK; user data kept.'

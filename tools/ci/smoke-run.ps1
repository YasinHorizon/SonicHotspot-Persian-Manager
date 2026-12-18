# Starts the app, waits, checks it is still alive (and responding), then stops it.
param(
    [Parameter(Mandatory)][string]$Exe,
    [int]$Seconds = 10
)
$ErrorActionPreference = 'Stop'
if (-not (Test-Path $Exe)) { throw "Executable not found: $Exe" }
$p = Start-Process -FilePath $Exe -PassThru
Start-Sleep -Seconds $Seconds
if ($p.HasExited) { throw "Application exited early (exit code $($p.ExitCode)): $Exe" }
$p.Refresh()
Write-Host ("Running OK. Window title: '{0}'  Responding: {1}  Memory: {2} MB" -f $p.MainWindowTitle, $p.Responding, [math]::Round($p.WorkingSet64 / 1MB))
$responding = $p.Responding
Stop-Process -Id $p.Id -Force
if (-not $responding) { throw "Application window is not responding" }

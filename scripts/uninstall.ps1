#Requires -RunAsAdministrator
<#
.SYNOPSIS
  OPTIONAL, ELEVATED. Removes the helper scheduled task and the Program Files copy. Does not touch PawnIO.
  Remove the per-user autostart first from a normal prompt:  TaskbarMonitor.exe --autostart=off
#>
param([string]$InstallDir = (Join-Path $env:ProgramFiles 'TaskbarMonitor'))
$ErrorActionPreference = 'Stop'
$TaskName = 'TaskbarMonitor CPU Temperature Helper'

if (Get-ScheduledTask -TaskName $TaskName -ErrorAction SilentlyContinue) {
    Stop-ScheduledTask -TaskName $TaskName -ErrorAction SilentlyContinue
    Unregister-ScheduledTask -TaskName $TaskName -Confirm:$false
    Write-Host "Removed scheduled task."
}
Get-Process TaskbarMonitor, TaskbarMonitor.CpuTempHelper -ErrorAction SilentlyContinue | Stop-Process -Force
$lnkPath = Join-Path $env:ProgramData 'Microsoft\Windows\Start Menu\Programs\TaskbarMonitor.lnk'
if (Test-Path $lnkPath) { Remove-Item $lnkPath -Force; Write-Host "Removed Start menu shortcut." }
if (Test-Path $InstallDir) { Remove-Item -Recurse -Force $InstallDir; Write-Host "Removed $InstallDir" }

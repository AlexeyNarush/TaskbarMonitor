#Requires -RunAsAdministrator
<#
.SYNOPSIS
  OPTIONAL, ELEVATED. Copies the build to Program Files and (optionally) registers the CPU temperature
  helper as a per-user logon task that runs with highest privileges.

.DESCRIPTION
  Review before running. This script:
    1. Copies artifacts\publish\TaskbarMonitor to "%ProgramFiles%\TaskbarMonitor" (admin-only writable,
       so an unprivileged process cannot swap the binary that later runs elevated).
    2. Adds a "TaskbarMonitor" Start menu shortcut (all users).
    3. Unless -NoHelperTask: registers scheduled task "TaskbarMonitor CPU Temperature Helper"
       (At logon of <User>, Run with highest privileges, no time limit, single instance).
  It does NOT install PawnIO or any other driver, does not change Defender, Memory Integrity, driver
  signing or any security policy, and makes no network requests. PawnIO must be installed separately
  by you from its official source if you want CPU temperature.

  The main app is never elevated. Enable its autostart afterwards from a NORMAL (non-admin) prompt:
    & "$env:ProgramFiles\TaskbarMonitor\TaskbarMonitor.exe" --autostart=on
#>
param(
    # Default: the release zip layout (exe one folder up from scripts\), else the repo build output.
    [string]$SourceDir = $(if (Test-Path (Join-Path (Split-Path -Parent $PSScriptRoot) 'TaskbarMonitor.exe')) {
                               Split-Path -Parent $PSScriptRoot
                           } else {
                               Join-Path (Split-Path -Parent $PSScriptRoot) 'artifacts\publish\TaskbarMonitor'
                           }),
    [string]$InstallDir = (Join-Path $env:ProgramFiles 'TaskbarMonitor'),
    [string]$User = "$env:USERDOMAIN\$env:USERNAME",
    [switch]$NoHelperTask
)
$ErrorActionPreference = 'Stop'
$TaskName = 'TaskbarMonitor CPU Temperature Helper'

if (-not (Test-Path (Join-Path $SourceDir 'TaskbarMonitor.exe'))) { throw "Build not found in $SourceDir. Run scripts\build.ps1 first." }
if (-not $InstallDir.StartsWith($env:ProgramFiles, [StringComparison]::OrdinalIgnoreCase)) {
    Write-Warning "InstallDir is outside Program Files. The elevated helper must live in an admin-only folder."
}

# Stop running copies so files can be replaced.
Get-ScheduledTask -TaskName $TaskName -ErrorAction SilentlyContinue | Stop-ScheduledTask -ErrorAction SilentlyContinue
Get-Process TaskbarMonitor, TaskbarMonitor.CpuTempHelper -ErrorAction SilentlyContinue | Stop-Process -Force

# Replace the previous install completely so files from older versions (e.g. the framework-dependent
# TaskbarMonitor.dll of 0.x builds) can't linger next to the new single-file exe.
# Safety: only ever empty a folder that is literally named TaskbarMonitor.
if ((Split-Path -Leaf $InstallDir) -ne 'TaskbarMonitor') { throw "Refusing to clear '$InstallDir': folder must be named TaskbarMonitor." }
Start-Sleep -Seconds 1   # let the stopped processes release their files
if (Test-Path $InstallDir) { Get-ChildItem $InstallDir -Force | Remove-Item -Recurse -Force }
New-Item -ItemType Directory -Force -Path $InstallDir | Out-Null
# Copy the app, not the installer scripts or docs that sit next to it in the release zip.
Get-ChildItem $SourceDir -Force | Where-Object { $_.Name -notin 'scripts', 'docs', 'README.md', 'LICENSE' } |
    Copy-Item -Destination $InstallDir -Recurse -Force
Write-Host "Copied to $InstallDir"

# Start menu entry (all users), so the widget can be started or pinned from Start.
$lnkPath = Join-Path $env:ProgramData 'Microsoft\Windows\Start Menu\Programs\TaskbarMonitor.lnk'
$shell = New-Object -ComObject WScript.Shell
$lnk = $shell.CreateShortcut($lnkPath)
$lnk.TargetPath = Join-Path $InstallDir 'TaskbarMonitor.exe'
$lnk.WorkingDirectory = $InstallDir
$lnk.Description = 'Hardware readout on the secondary monitor taskbar'
$lnk.Save()
Write-Host "Start menu shortcut: $lnkPath"

if (-not $NoHelperTask) {
    $helper = Join-Path $InstallDir 'CpuTempHelper\TaskbarMonitor.CpuTempHelper.exe'
    $action    = New-ScheduledTaskAction -Execute $helper
    $trigger   = New-ScheduledTaskTrigger -AtLogOn -User $User
    $principal = New-ScheduledTaskPrincipal -UserId $User -LogonType Interactive -RunLevel Highest
    $settings  = New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries `
                   -ExecutionTimeLimit ([TimeSpan]::Zero) -MultipleInstances IgnoreNew -Priority 7
    Register-ScheduledTask -TaskName $TaskName -Action $action -Trigger $trigger -Principal $principal -Settings $settings `
        -Description 'Reads CPU temperature (LibreHardwareMonitorLib + PawnIO) for TaskbarMonitor. Read-only, local pipe only.' -Force | Out-Null
    Write-Host "Registered scheduled task '$TaskName' for $User. Start now with: Start-ScheduledTask -TaskName '$TaskName'"

    if (-not (Test-Path 'HKLM:\SYSTEM\CurrentControlSet\Services\PawnIO')) {
        Write-Warning "PawnIO driver service not detected. CPU temperature will show N/A until PawnIO is installed."
    }
}

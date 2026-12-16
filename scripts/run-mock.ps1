# Builds the project, then starts TaskbarMonitor with mock data and placement diagnostics.
# Output is saved to build.log and run.log in the project folder.
$ErrorActionPreference = 'Continue'
$root = Split-Path -Parent $PSScriptRoot
$buildLog = Join-Path $root 'build.log'
$runLog = Join-Path $root 'run.log'
Remove-Item $buildLog, $runLog -ErrorAction SilentlyContinue

"dotnet: $((Get-Command dotnet -ErrorAction SilentlyContinue).Source)" | Tee-Object -FilePath $buildLog
dotnet --list-sdks 2>&1 | Tee-Object -FilePath $buildLog -Append
$buildOk = $false
try {
    & (Join-Path $PSScriptRoot 'build.ps1') *>&1 | Tee-Object -FilePath $buildLog -Append
    $buildOk = $true
} catch {
    "BUILD ERROR: $($_.Exception.Message)" | Tee-Object -FilePath $buildLog -Append
}
$exe = Join-Path $root 'artifacts\publish\TaskbarMonitor\TaskbarMonitor.exe'
# Never fall back to an exe left over from an earlier build.
if (-not $buildOk -or -not (Test-Path $exe)) { "BUILD FAILED - see build.log (widget NOT started)" | Tee-Object -FilePath $buildLog -Append; return }

"BUILD OK - starting mock widget" | Tee-Object -FilePath $buildLog -Append
Start-Process -FilePath $exe -ArgumentList '--mock', '--diag'
Start-Sleep -Seconds 10
$appLog = Join-Path $env:LOCALAPPDATA 'TaskbarMonitor\taskbarmonitor.log'
if (Test-Path $appLog) { Copy-Item $appLog $runLog } else { "no app log at $appLog" | Out-File $runLog }
"Copied app log to run.log" | Tee-Object -FilePath $buildLog -Append

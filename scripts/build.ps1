<#
.SYNOPSIS
  Builds both executables into artifacts\publish\TaskbarMonitor (no elevation, no installation):
    TaskbarMonitor.exe            single self-contained file, runs without .NET installed
    CpuTempHelper\                optional elevated CPU-temperature helper (self-contained folder)
.NOTES
  Network access is limited to `dotnet restore` fetching the pinned packages from nuget.org.
  Use -Locked after the first run to require the committed packages.lock.json files.
#>
param([switch]$Locked)
$ErrorActionPreference = 'Stop'
# No telemetry from the build tooling either.
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_NOLOGO = '1'
$env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE = '1'
# A .NET 10 SDK is required (a runtime alone is not enough). Check before calling dotnet so the
# failure is a clear message rather than the dotnet host's "command could not be loaded" error.
$sdks = @(& dotnet --list-sdks 2>$null)
if (-not ($sdks | Where-Object { $_ -match '^10\.' })) {
    throw ".NET 10 SDK not found (installed SDKs: $(if ($sdks) { $sdks -join ', ' } else { 'none' })). " +
          "Install it from https://dotnet.microsoft.com/download/dotnet/10.0 or run: winget install Microsoft.DotNet.SDK.10"
}
$root = Split-Path -Parent $PSScriptRoot
$out  = Join-Path $root 'artifacts\publish\TaskbarMonitor'
$lock = @(); if ($Locked) { $lock = @('--locked-mode') }

# Catch malformed project/config XML up front: MSBuild's restore can fail on it without naming the file.
foreach ($f in Get-ChildItem $root -Recurse -File -Include *.csproj, *.props, *.config, *.manifest, *.slnx |
         Where-Object { $_.FullName -notmatch '\\(bin|obj|artifacts)\\' }) {
    try { [void][xml](Get-Content -LiteralPath $f.FullName -Raw) }
    catch { throw "Invalid XML in $($f.FullName): $($_.Exception.InnerException.Message)" }
}

dotnet restore "$root\TaskbarMonitor.slnx" @lock
if ($LASTEXITCODE) { throw "restore failed" }

# Start from an empty output folder so files from earlier builds (e.g. packages since excluded) can't linger.
if (Test-Path $out) {
    try { Remove-Item $out -Recurse -Force -ErrorAction Stop }
    catch { throw "Could not clear $out - is TaskbarMonitor still running? Close it (Stop TaskbarMonitor.cmd) and retry." }
}

dotnet publish "$root\src\TaskbarMonitor\TaskbarMonitor.csproj" -c Release --no-restore -o $out
if ($LASTEXITCODE) { throw "publish (main) failed" }

dotnet publish "$root\src\TaskbarMonitor.CpuTempHelper\TaskbarMonitor.CpuTempHelper.csproj" -c Release --no-restore -o (Join-Path $out 'CpuTempHelper')
if ($LASTEXITCODE) { throw "publish (helper) failed" }

# Put the double-click Start/Stop scripts next to the exe (they also end up in Program Files on install).
Copy-Item (Join-Path $root 'Start TaskbarMonitor.cmd'), (Join-Path $root 'Stop TaskbarMonitor.cmd') $out -Force

& (Join-Path $PSScriptRoot 'verify-build.ps1') -PublishDir $out

# Helper self-test, run UNELEVATED: __COMPAT_LAYER=RunAsInvoker makes Windows ignore the helper's
# requireAdministrator manifest for this one child process (it gets fewer rights, never more).
# It confirms the helper starts and LHM's CPU group works with the excluded packages absent.
$helperDir = Join-Path $out 'CpuTempHelper'
$env:__COMPAT_LAYER = 'RunAsInvoker'
try {
    $p = Start-Process -FilePath (Join-Path $helperDir 'TaskbarMonitor.CpuTempHelper.exe') -ArgumentList '--selftest' -Wait -PassThru
} finally { Remove-Item Env:__COMPAT_LAYER }
$helperLog = Join-Path $helperDir 'logs\cpu-temp-helper.log'
if (Test-Path $helperLog) { Get-Content $helperLog -Tail 1 }
if ($p.ExitCode -ne 0) { throw "helper self-test failed (exit $($p.ExitCode)); see $helperLog" }
# Keep the output clean: the self-test log must not be shipped or installed.
Remove-Item (Join-Path $helperDir 'logs') -Recurse -Force -ErrorAction SilentlyContinue
Write-Host "Output: $out"

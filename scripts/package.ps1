<#
.SYNOPSIS
  Builds and packages a release into artifacts\release (no elevation, no installation):
    TaskbarMonitor.exe                       portable single-file app - download and double-click
    TaskbarMonitor-<version>-win-x64.zip     app + optional CPU-temperature helper + installer scripts
    SHA256SUMS.txt                           checksums of both
.EXAMPLE
  .\scripts\package.ps1                 # version from Directory.Build.props
  .\scripts\package.ps1 -Version 1.0.1  # override (the release workflow passes the git tag)
#>
param([string]$Version, [switch]$Locked)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot

if (-not $Version) {
    $Version = ([xml](Get-Content (Join-Path $root 'Directory.Build.props') -Raw)).Project.PropertyGroup.Version |
        Where-Object { $_ } | Select-Object -First 1
}
$Version = $Version.TrimStart('v')
if ($Version -notmatch '^\d+\.\d+\.\d+([-.][0-9A-Za-z.-]+)?$') { throw "Invalid version '$Version'" }

& (Join-Path $PSScriptRoot 'build.ps1') -Locked:$Locked

$pub = Join-Path $root 'artifacts\publish\TaskbarMonitor'
$rel = Join-Path $root 'artifacts\release'
$stage = Join-Path $root 'artifacts\stage\TaskbarMonitor'
foreach ($d in $rel, (Split-Path -Parent $stage)) { if (Test-Path $d) { Remove-Item $d -Recurse -Force } }
New-Item -ItemType Directory -Force -Path $rel, $stage | Out-Null

# Zip contents: the built app, the installer scripts, README and LICENSE.
Copy-Item (Join-Path $pub '*') $stage -Recurse
New-Item -ItemType Directory -Path (Join-Path $stage 'scripts') | Out-Null
Copy-Item (Join-Path $root 'scripts\install.ps1'), (Join-Path $root 'scripts\uninstall.ps1') (Join-Path $stage 'scripts')
Copy-Item (Join-Path $root 'README.md'), (Join-Path $root 'LICENSE') $stage

$zip = Join-Path $rel "TaskbarMonitor-$Version-win-x64.zip"
Compress-Archive -Path (Join-Path $stage '*') -DestinationPath $zip -CompressionLevel Optimal
Copy-Item (Join-Path $pub 'TaskbarMonitor.exe') $rel

Get-ChildItem $rel -File | Where-Object Name -ne 'SHA256SUMS.txt' | ForEach-Object {
    "{0}  {1}" -f (Get-FileHash $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant(), $_.Name
} | Set-Content (Join-Path $rel 'SHA256SUMS.txt') -Encoding ascii

Get-ChildItem $rel | Format-Table Name, @{ n = 'MB'; e = { [math]::Round($_.Length / 1MB, 1) } } -AutoSize
Write-Host "Release files: $rel"

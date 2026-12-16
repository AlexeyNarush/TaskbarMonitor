<#
.SYNOPSIS
  Read-only checks on build output: fails if any driver file is shipped, flags any WinRing0 reference for review,
  and records a SHA-256 list of every binary.
#>
param([Parameter(Mandatory)][string]$PublishDir)
$ErrorActionPreference = 'Stop'
$fail = $false

$drivers = Get-ChildItem $PublishDir -Recurse -Include *.sys, *.inf, *.cat
if ($drivers) { Write-Warning "Driver files found in output:"; $drivers | ForEach-Object { Write-Warning "  $($_.FullName)" }; $fail = $true }

# Packages deliberately excluded from the elevated helper (see the helper .csproj) must not reappear.
foreach ($name in 'RAMSPDToolkit-NDD.dll', 'DiskInfoToolkit.dll', 'BlackSharp.Core.dll') {
    $hit = Get-ChildItem $PublishDir -Recurse -Filter $name
    if ($hit) { Write-Warning "Excluded package is back in the output: $($hit.FullName)"; $fail = $true }
}

# Byte-level search (ASCII and UTF-16LE) via a Latin-1 view of each file, which maps bytes 1:1 to chars.
$latin1 = [Text.Encoding]::GetEncoding(28591)
$ascii  = 'WinRing0'
$utf16  = -join ($ascii.ToCharArray() | ForEach-Object { "$_`0" })
foreach ($f in Get-ChildItem $PublishDir -Recurse -Include *.dll, *.exe) {
    $text = $latin1.GetString([IO.File]::ReadAllBytes($f.FullName))
    if ($text.IndexOf($ascii, [StringComparison]::OrdinalIgnoreCase) -ge 0 -or
        $text.IndexOf($utf16, [StringComparison]::OrdinalIgnoreCase) -ge 0) {
        # Not automatically a failure: a library may mention WinRing0 only to detect/clean up a legacy install.
        # It must be reviewed: confirm no WinRing0 driver is embedded or loaded (docs/SECURITY.md, check S3).
        Write-Warning "REVIEW: 'WinRing0' string present in $($f.FullName)"
    }
}

Get-ChildItem $PublishDir -Recurse -Include *.dll, *.exe |
    Get-FileHash -Algorithm SHA256 |
    Select-Object Hash, @{ n = 'File'; e = { $_.Path.Substring($PublishDir.Length).TrimStart('\') } } |
    Export-Csv (Join-Path $PublishDir 'binaries.sha256.csv') -NoTypeInformation

if ($fail) { throw "verify-build found problems (see warnings above)" }
Write-Host "verify-build: OK (no driver files, excluded packages absent). Hash list: binaries.sha256.csv"

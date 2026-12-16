# Dependencies

| Component | Version | Used by | Purpose | Notes |
|---|---|---|---|---|
| .NET runtime (Microsoft.NETCore.App) | 10.0.x (LTS, supported to Nov 2028), from the SDK pinned in `global.json` | both, bundled (self-contained) | Runtime | The base runtime only: no WindowsDesktop/WinForms/WPF. The main app is one compressed single-file exe, and the helper is a self-contained folder, so no .NET install is needed. .NET 8 reached end of support on 2026-11-10, so it isn't used. |
| .NET SDK | 10.0.100+, pinned in `global.json` (`latestFeature` roll-forward) | build | Build | `scripts/build.ps1` turns off CLI telemetry. |
| **LibreHardwareMonitorLib** | **[0.9.6] exact** (latest stable, Feb 2026) | helper only | CPU temperature through the PawnIO driver | MPL-2.0. 0.9.5+ replaced WinRing0 with PawnIO. Only `IsCpuEnabled` is turned on. |
| ↳ transitive packages shipped | resolved versions recorded in `packages.lock.json` | helper only | Pulled in by LHM: HidSharp, System.Management (+ System.CodeDom), System.IO.Ports, Mono.Posix.NETStandard, access-control packages | HidSharp and Mono.Posix are kept because LHM's always-loaded code refers to them. Commit the lock file and build with `-Locked` afterwards. |
| ↳ transitive packages **excluded** | RAMSPDToolkit-NDD 1.4.2, DiskInfoToolkit 1.1.2, BlackSharp.Core 1.0.7 | — | Only LHM's Memory (DIMM SPD) and Storage (SMART) groups use them, and neither group is enabled | Kept out of the output with `ExcludeAssets="all"`. `verify-build.ps1` fails if they reappear, and the build's helper self-test proves the helper runs without them. See SECURITY.md S3. |
| NVML (`nvml.dll`) | ships with the NVIDIA driver | main app | GPU temperature, utilisation, VRAM | Not redistributed. Loaded only by absolute path from `%WINDIR%\System32` (or the legacy `NVSMI` folder in Program Files). Only query functions are bound. |
| PawnIO driver | install yourself from the official source (pawnio.eu / namazso/PawnIO.Setup) | helper | Signed kernel driver that runs signed, sandboxed modules (e.g. AMD Family 17h SMN reads) | **Not** bundled or downloaded by this project. Optional: without it CPU temperature shows `N/A`. |

The main app has **no NuGet packages at all**. Everything there is Win32 P/Invoke, using `user32`,
`gdi32`, `kernel32`, `shcore` (all from System32) and `nvml.dll` from System32.

## Pinning procedure

1. The first `scripts\build.ps1` creates the helper's `packages.lock.json`. Review it, then commit it. The main app has no NuGet packages and no lock file: single-file publishing adds an SDK-version-specific `Microsoft.NET.ILLink.Tasks` package that would make a lock file break on every SDK update.
2. From then on, build with `scripts\build.ps1 -Locked`, so restore fails if anything would resolve
   differently from the committed lock file.
3. `NuGet.config` clears all sources except nuget.org and enables package source mapping.
4. Optional: `dotnet nuget trust repository nuget.org --configfile NuGet.config`, then set
   `signatureValidationMode=require` to reject unsigned packages.
5. `scripts\verify-build.ps1` records a SHA-256 for every shipped binary (`binaries.sha256.csv`). It fails
   the build if any `.sys`/`.inf`/`.cat` driver file is in the output, and flags any `WinRing0` string
   for review.

## Updating LibreHardwareMonitorLib

Change only the bracketed version, then run `dotnet restore --force-evaluate` to regenerate the lock
file, review the diff of transitive packages, rebuild, and re-run `verify-build.ps1`. Read the LHM
release notes for driver-backend changes before upgrading.

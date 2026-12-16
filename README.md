# TaskbarMonitor

A small, local-only hardware monitor for **Windows 11** that lives in the taskbar of your **second
monitor**, just left of the clock:

![TaskbarMonitor on the secondary taskbar](docs/screenshot.png)

```
CPU  80%  69°C   GPU  43%  66°C  │  10:39 AM
RAM  86% 27.4G   VRAM 81%  6.4G  │  2026-12-11
```

It shows CPU load and temperature, GPU load and temperature, and RAM and VRAM usage, refreshed once
per second, in the taskbar's own font and colours. There are no graphs, skins, plugins, accounts,
telemetry or network access. The app sends nothing anywhere.

---

## Contents

- [Features](#features)
- [Requirements](#requirements)
- [Quick start: just run it](#quick-start-just-run-it)
- [Full install, with CPU temperature](#full-install-with-cpu-temperature)
- [Using it](#using-it)
- [Command-line options](#command-line-options)
- [Uninstall](#uninstall)
- [Build from source](#build-from-source)
- [How it works](#how-it-works)
- [Security and privacy](#security-and-privacy)
- [Limitations and undocumented Windows behaviour](#limitations-and-undocumented-windows-behaviour)
- [Troubleshooting](#troubleshooting)
- [Project layout](#project-layout)
- [Making a release](#making-a-release)
- [Credits and licence](#credits-and-licence)

---

## Features

| | |
|---|---|
| **Where** | Only on the secondary monitor's taskbar, immediately left of the clock. Never on the primary taskbar, and it never covers application windows. |
| **What** | CPU % and °C, GPU % and °C, RAM % and GB used, VRAM % and GB used |
| **Refresh** | About once per second |
| **Look** | Taskbar font (Segoe UI Variable) and text colour, transparent background, follows light/dark mode and high contrast, sharp at any display scaling |
| **Alerts** | CPU °C turns **red** at ≥ 85 °C and GPU °C at ≥ 80 °C. The red clears 3 °C below the limit, so it doesn't flicker. |
| **Honest data** | A value that stops updating is dimmed with a `?` (stale). A value that can't be read shows a dimmed `N/A`. Right-click tells you why. |
| **Robust** | Survives Explorer restarts, monitor unplug/replug, display-scaling changes, theme changes and auto-hide |
| **Controls** | An icon in the main taskbar's hidden-icons area, plus a right-click menu on the widget: status, *Start with Windows*, open log, *Exit* |
| **Light** | One UI thread and two 1 Hz sensor threads; no .NET install needed for the portable exe |

## Requirements

- Windows 11 x64 with **two or more monitors**, and **Settings → Personalization → Taskbar → Taskbar
  behaviors → "Show my taskbar on all displays"** turned on
- For GPU values: an NVIDIA graphics card with the normal NVIDIA driver, which provides `nvml.dll`.
  Other GPUs show `N/A`.
- For CPU temperature (optional): the [PawnIO](https://pawnio.eu) driver and one administrator step.
  See [Full install](#full-install-with-cpu-temperature).

Developed and tested on an AMD Ryzen 7 5700X, an NVIDIA RTX 3070 Ti, 32 GB RAM, and two monitors with
the primary on the left and the secondary at 150 % scaling.

## Quick start: just run it

1. Open the [**Releases**](../../releases/latest) page and download **`TaskbarMonitor.exe`**.
2. Double-click it. No installation and no .NET runtime are needed: it's a single self-contained file.
3. The readout appears on your second monitor's taskbar, and a blue meter icon appears under the
   **^ "Show hidden icons"** arrow on your main taskbar.

Windows SmartScreen may warn the first time, because the exe isn't code-signed. Choose *More info →
Run anyway* if you trust the download; `SHA256SUMS.txt` on the release page lets you check the file.

In this mode CPU temperature shows `N/A`. Everything else works without administrator rights.

## Full install, with CPU temperature

Reading the CPU temperature needs kernel-level hardware access. TaskbarMonitor keeps that out of the
main app: a separate, small **helper** runs with administrator rights, reads only the CPU temperature,
and passes it to the app over a one-way local pipe.

1. **Install PawnIO** (a signed, sandboxed hardware-access driver) from an *administrator* PowerShell:
   ```powershell
   winget install --id namazso.PawnIO -e
   ```
2. **Download** `TaskbarMonitor-<version>-win-x64.zip` from [Releases](../../releases/latest) and extract it.
3. **Install** from an *administrator* PowerShell in the extracted folder. Read the script first; it's
   short and commented.
   ```powershell
   Get-Content .\scripts\install.ps1
   powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\install.ps1
   Start-ScheduledTask -TaskName 'TaskbarMonitor CPU Temperature Helper'
   ```
   This:
   - copies the app to `C:\Program Files\TaskbarMonitor` (an admin-only folder, so the elevated helper
     can't be swapped out by other programs);
   - adds a **TaskbarMonitor** Start menu entry;
   - registers the helper as a scheduled task that starts at sign-in with highest privileges.

   It changes no security settings and installs no drivers.
4. **Start the app** from Start → *TaskbarMonitor*. Then tick **Start with Windows** in its menu, or run
   this from a *normal* PowerShell:
   ```powershell
   & "C:\Program Files\TaskbarMonitor\TaskbarMonitor.exe" --autostart=on
   ```

Run the app from `C:\Program Files\TaskbarMonitor`. For safety, the helper only talks to the
`TaskbarMonitor.exe` in its own parent folder.

## Using it

**Reading the widget**

| Column | Meaning |
|---|---|
| `CPU 12%` | CPU load: share of time not idle, like Resource Monitor. Task Manager's figure is frequency-scaled and can read higher. |
| `45°C` (CPU) | CPU temperature. On AMD Ryzen this is *Tctl/Tdie*. Needs the helper. |
| `RAM 45% 14.2G` | Physical memory in use: percent and GiB |
| `GPU 8% 52°C` | NVIDIA GPU load and core temperature |
| `VRAM 16% 1.3G` | Video memory in use (NVML counts driver-reserved memory too) |
| dimmed `45°C?` | **Stale**: no fresh reading for more than 3.5 s; last known value shown |
| dimmed `N/A` | **Unavailable**: no reading for more than 15 s, or the sensor can't be read |
| **red** value | Temperature at or above its limit (CPU 85 °C, GPU 80 °C) |

**The menu.** Right-click the widget, or click the tray icon under **^**, to get:
- the exact current values and, for anything missing, the reason (for example
  `helper: pawnio_not_installed`);
- the taskbar, scaling and font in use;
- **Start with Windows**, a per-user on/off switch that doesn't need admin;
- **Open log folder**, which opens `%LOCALAPPDATA%\TaskbarMonitor`;
- **Exit**.

**Starting and stopping.** Use Start → *TaskbarMonitor*, or `Start TaskbarMonitor.cmd` /
`Stop TaskbarMonitor.cmd` next to the exe. Only one copy ever runs; starting a second one does nothing.

## Command-line options

| Option | Effect |
|---|---|
| *(none)* | Run with real sensors |
| `--mock` | Synthetic data that cycles through fresh, stale, unavailable and red states. Useful for checking placement and looks. |
| `--diag` | Also write the taskbar's window tree to the log on every attach (placement troubleshooting) |
| `--clock-reserve=N` | Reserve *N* DIPs for the clock instead of estimating it (if the widget overlaps the clock or leaves a gap) |
| `--exit` | Ask the running copy to exit |
| `--autostart=on` / `--autostart=off` | Add or remove the per-user startup entry (`HKCU\…\Run`) |

## Uninstall

1. Click the tray icon → untick **Start with Windows** → **Exit**. The command-line equivalent is
   `TaskbarMonitor.exe --autostart=off` followed by `--exit`.
2. If you did the full install, run this from an *administrator* PowerShell:
   ```powershell
   powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\uninstall.ps1
   ```
   It removes the scheduled task, the Start menu entry and `C:\Program Files\TaskbarMonitor`.
   PawnIO stays installed; remove it from *Settings → Apps* if nothing else uses it.
3. Optionally delete the log folder `%LOCALAPPDATA%\TaskbarMonitor`.

The portable exe leaves nothing behind except that log folder and, if you turned it on, the startup entry.

## Build from source

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)
(`winget install Microsoft.DotNet.SDK.10`) on Windows 11 x64. No admin rights are needed to build.

```powershell
git clone https://github.com/AlexeyNarush/TaskbarMonitor.git
cd TaskbarMonitor
powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\build.ps1     # → artifacts\publish\TaskbarMonitor
powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\package.ps1   # → artifacts\release (exe, zip, checksums)
```

`build.ps1` does more than compile:
1. Checks that the .NET 10 SDK is present and that every project/config XML file parses.
2. Restores packages using the committed `packages.lock.json` files (`-Locked` refuses any deviation).
3. Publishes the main app as one self-contained exe, and the helper into `CpuTempHelper\`.
4. Runs `verify-build.ps1`. It **fails** if any driver file (`.sys`/`.inf`/`.cat`) or one of the
   deliberately excluded packages ends up in the output, flags any `WinRing0` reference for review, and
   records SHA-256 hashes of every binary.
5. Starts the helper once **unelevated** in `--selftest` mode, to prove LibreHardwareMonitor's CPU code
   works without the excluded packages.

For a quick visual check, `run-mock.cmd` builds and starts the widget with `--mock` data. It writes
`build.log` and `run.log` next to itself.

## How it works

```
TaskbarMonitor.exe  (normal user rights, no NuGet packages)
 ├─ UI thread ── hidden host window: TaskbarCreated / display / theme messages, 1 s timer, menu, tray icon
 │              └─ widget: layered WS_CHILD window inside Shell_SecondaryTrayWnd, per-pixel alpha
 ├─ sensor thread ── GetSystemTimes (CPU %), GlobalMemoryStatusEx (RAM)
 ├─ sensor thread ── nvml.dll from System32 (GPU %, °C, VRAM)
 └─ pipe server ──── receives "T 45.3" lines; current-user-only, inbound only
          ▲
          │ one-way, once per second
CpuTempHelper\TaskbarMonitor.CpuTempHelper.exe  (optional, elevated, started by a scheduled task)
 └─ LibreHardwareMonitorLib 0.9.6, CPU group only → PawnIO driver
```

- **Placement.** Every second the app finds the taskbar window on the non-primary monitor, reads its
  size and scaling, and positions the widget left of the clock. Windows 11 doesn't expose the clock's
  position on secondary taskbars, so the app estimates it from your time and date format
  (`--clock-reserve` overrides the estimate). This polling is what makes Explorer restarts, unplugging
  and scaling changes just work.
- **Drawing.** Text is drawn with plain GDI in grayscale, and the coverage becomes the alpha channel.
  The result is crisp, antialiased text over the real taskbar material, with no extra graphics library.
- **Never blocking Explorer.** The widget is a child of Explorer's taskbar window, which ties the two
  programs' input handling together. So the UI thread never touches hardware, files or pipes; sensors
  and logging run on background threads.
- **Privilege split.** Only the optional helper runs elevated. It accepts no input at all: it only
  writes to the pipe.

More detail: [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md).

## Security and privacy

- **No network access, telemetry or automatic downloads.** No DLL injection into Explorer, no remote
  commands, no WinRing0.
- The main app never asks for admin rights. The helper is optional, reads only CPU temperature, uses
  only read operations, and checks that it's talking to the genuine `TaskbarMonitor.exe` before sending
  anything.
- Native DLLs load only from `System32`, by absolute path. The elevated helper is self-contained and
  ignores .NET startup hooks.
- **Dependencies are minimal and pinned.** The main app has none. The helper has one package,
  LibreHardwareMonitorLib at exactly 0.9.6. Three of its sub-packages that CPU-only monitoring never
  uses (SPD, disk and their utility library) are removed from the build, and the build fails if they
  come back.
- Logs stay on your PC: `%LOCALAPPDATA%\TaskbarMonitor`, capped at 512 KB.

Full review, including the accepted residual risks: [docs/SECURITY.md](docs/SECURITY.md).
Dependency list and pinning: [docs/DEPENDENCIES.md](docs/DEPENDENCIES.md).

## Limitations and undocumented Windows behaviour

Windows has **no supported API** for putting content in the taskbar. TaskbarMonitor relies on Explorer
behaviour that works today but could change in a Windows update:

- secondary taskbars being windows of class `Shell_SecondaryTrayWnd`;
- Explorer tolerating a child window from another process;
- the clock position, which is estimated;
- two registry values for the theme and the "show seconds" setting.

If a Windows update breaks placement, the app fails safe: it draws nothing, keeps running and logs why.
The full list is in [docs/ARCHITECTURE.md §4](docs/ARCHITECTURE.md).

Other limits:
- Windows 11, x64 only.
- With a left-aligned taskbar crowded with apps, the buttons can reach the widget area.
- GPU values are NVIDIA-only.
- CPU temperature needs the PawnIO driver.

## Troubleshooting

| Symptom | What to do |
|---|---|
| Nothing appears | You need two monitors and "Show my taskbar on all displays". The tray icon should still appear: click it to see the status. |
| Widget overlaps the clock or leaves a gap | Start it with `--clock-reserve=80` (try 70–100), then run it once with `--diag` and look at the log. |
| CPU °C is `N/A` | Click the tray icon. `helper not running`: start the scheduled task or re-run `install.ps1`. `pawnio_not_installed`: install PawnIO. Also make sure you run the app from `C:\Program Files\TaskbarMonitor`. |
| GPU values `N/A` | Needs an NVIDIA GPU and driver (`C:\Windows\System32\nvml.dll`). The menu shows the NVML error. |
| Values dimmed with `?` | A sensor stopped answering; it recovers on its own. Persistent? Check the log. |
| Something else | Tray icon → **Open log folder** → `taskbarmonitor.log`. The helper logs to `C:\Program Files\TaskbarMonitor\CpuTempHelper\logs`. |

## Project layout

```
src/TaskbarMonitor/                 the app (unprivileged, no packages)
  App.cs                            UI state machine: attach → layout → render; tray icon; menu
  Taskbar/TaskbarLocator.cs         every undocumented Explorer assumption, in one file
  Taskbar/TaskbarWidget.cs          the layered child window
  Taskbar/WidgetRenderer.cs         GDI text → premultiplied alpha; layout, colours, red alerts
  Taskbar/Theme.cs                  light/dark/high-contrast detection
  Sensors/                          CPU/RAM (Win32), NVML GPU, pipe server, mock data
src/TaskbarMonitor.CpuTempHelper/   optional elevated helper (LibreHardwareMonitorLib [0.9.6])
src/Shared/PipeContract.cs          the one-way pipe protocol and peer checks
scripts/                            build, verify, package, (admin) install / uninstall
docs/                               ARCHITECTURE, SECURITY, DEPENDENCIES, TESTING
.github/workflows/build.yml         CI build on every push; release on tags
```

## Making a release

Every push to `main` is built and verified by GitHub Actions on Windows. To publish a release with the
exe and zip attached:

```powershell
git tag v1.0.0
git push origin v1.0.0
```

The workflow builds from that tag and creates the GitHub Release with `TaskbarMonitor.exe`,
`TaskbarMonitor-1.0.0-win-x64.zip` and `SHA256SUMS.txt`.

## Credits and licence

- The approach of embedding a window in the secondary taskbar was studied from
  [TrafficMonitor](https://github.com/zhongyang219/TrafficMonitor) by zhongyang219. TaskbarMonitor is an
  independent implementation; no code or binaries from that project are included.
- CPU temperature: [LibreHardwareMonitor](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor)
  (MPL-2.0) with the [PawnIO](https://pawnio.eu) driver.
- GPU: NVIDIA NVML, part of the NVIDIA driver.

Released under the [MIT License](LICENSE). © 2026 Alexey Narush

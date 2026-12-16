# Verification checklist (milestones 2–7)

Everything here runs **unprivileged** unless marked ⚠ (needs your approval and an elevated prompt).
Logs: `%LOCALAPPDATA%\TaskbarMonitor\taskbarmonitor.log` (right-click the widget → *Open log folder*).

## 0. Build

```powershell
cd TaskbarMonitor
.\scripts\build.ps1          # restore + publish both exes to artifacts\publish\TaskbarMonitor
```

This code was written without a compiler available. If the build reports errors, send the output back
and they can be fixed.

## M2/M3 — mock widget and secondary-monitor placement

```powershell
$app = ".\artifacts\publish\TaskbarMonitor\TaskbarMonitor.exe"
& $app --mock --diag
```

| # | Check | Expected |
|---|---|---|
| P1 | Which monitor | The widget appears **only** on the right-hand (secondary) monitor's taskbar, never on the primary. |
| P2 | Position | It sits immediately left of the clock, with a small gap (about 20 px at 150 % scaling between our text and the clock text). If it overlaps the clock or leaves a large gap, note the pixel difference and try `--clock-reserve=N` (default estimate ≥ 88). |
| P3 | Vertical | Both lines are centred vertically like the clock's time and date. |
| P4 | Look | Same white/near-black text as the clock, transparent over the taskbar material, no dark box around it. The log line `Renderer configured: … font='Segoe UI Variable Text'` confirms the font. |
| P5 | States | Over a 40 s cycle: GPU °C shows dimmed **N/A** for about 6 s; CPU °C turns dimmed with a **?** for about 8 s (stale), then recovers. GPU °C swings 45–85 °C and turns **red** above 80 °C. |
| P6 | Focus | Clicking the widget never takes focus from the active window. Right-click shows the status menu. |
| P7 | Overlap | Maximise an app on the secondary monitor: the widget stays inside the taskbar and never covers the app. Turn on taskbar auto-hide: the widget hides and shows with the taskbar. |
| P8 | Diagnostics | The log contains `---- taskbar diagnostics ----` with every `Shell_SecondaryTrayWnd` child. **Please send this section back if P2 is off.** |

Exit with right-click → Exit, or `& $app --exit`.

## M4/M5 — native CPU/RAM and NVML GPU

```powershell
& $app
```

| # | Check | Expected |
|---|---|---|
| S1 | CPU % | Tracks Resource Monitor's CPU usage. It can read lower than Task Manager, which shows frequency-scaled "utility". |
| S2 | RAM | Used/total in the menu matches Task Manager → Memory "In use" / total (GiB). |
| S3 | GPU | The menu shows "NVIDIA GeForce RTX 3070 Ti". GPU % and °C match `nvidia-smi` within about 1 s. |
| S4 | VRAM | Close to `nvidia-smi --query-gpu=memory.used,memory.total --format=csv` (NVML counts reserved memory too). |
| S5 | CPU °C (no helper) | Dimmed `N/A`; the menu says "helper not running". |

## M6 — CPU temperature helper ⚠ optional

Before you start, install PawnIO yourself from its official site if you want CPU temperature.
Then, from an **elevated** PowerShell, after reading `scripts\install.ps1`:

```powershell
.\scripts\install.ps1           # copies to Program Files and registers the logon task (approval required)
Start-ScheduledTask -TaskName 'TaskbarMonitor CPU Temperature Helper'
```

From a **normal** prompt:

```powershell
& "$env:ProgramFiles\TaskbarMonitor\TaskbarMonitor.exe" --autostart=on
& "$env:ProgramFiles\TaskbarMonitor\TaskbarMonitor.exe"
```

| # | Check | Expected |
|---|---|---|
| T1 | CPU °C | Within ±1 °C of the LibreHardwareMonitor GUI's "Core (Tctl/Tdie)". For a 5700X, Tctl = Tdie. |
| T2 | Without PawnIO | The menu shows `helper: pawnio_not_installed`. |
| T3 | Helper stopped (`Stop-ScheduledTask`) | CPU °C turns stale (`?`) after 3.5 s, then `N/A` after 15 s. Other values are unaffected. |
| T4 | Privilege | Task Manager → Details → "Elevated" column: **No** for TaskbarMonitor.exe, Yes only for the helper. |

## M7 — startup, reconnection, errors

| # | Action | Expected |
|---|---|---|
| R1 | Restart Explorer: `taskkill /f /im explorer.exe; start explorer` | The widget comes back within about 2 s. The log shows `TaskbarCreated received`. |
| R2 | Win+P → "PC screen only", then "Extend" (or unplug and replug the right monitor) | The widget disappears, the app keeps running, and the widget comes back on the secondary taskbar. It never appears on the primary. |
| R3 | Change the secondary monitor's scale 100 % → 150 % → 100 % | The widget rescales and repositions within about 1 s, with crisp text. |
| R4 | Toggle Light/Dark mode | The text colour follows within about 1 s. |
| R5 | Turn High contrast on | The text uses the high-contrast window text colour. |
| R6 | Sign out and back in (autostart on) | The main app and helper both start. The widget appears once the secondary taskbar exists. |
| R7 | Second launch | Exits immediately (single instance). |
| R8 | 24 h soak | Private bytes are flat (target < 30 MB), CPU < 0.1 %, and the log stays under 512 KB. |
| R9 | `Get-NetTCPConnection -OwningProcess (Get-Process TaskbarMonitor*).Id` | No connections at any time. |

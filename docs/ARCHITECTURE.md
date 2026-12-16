# TaskbarMonitor — architecture

A small Windows 11 hardware readout embedded in the **secondary monitor's taskbar**, immediately left of
the clock:

```
CPU   12%  45°C    GPU   8%  52°C
RAM   45% 14.2G    VRAM 16%  1.3G
```

## 1. What we learned from TrafficMonitor (milestone 1)

Reference: `zhongyang219/TrafficMonitor`, master at commit `930f175` (2026-09-27). Read as source only;
none of its binaries were run and no code was copied. Its licence is the "Anti 996" licence (MIT-style
permissions plus a labour-law compliance condition). This project is an independent implementation and
credits TrafficMonitor as a design reference in the README.

| Topic | How TrafficMonitor does it | What we do |
|---|---|---|
| **Embedding** (`TaskBarDlg.cpp` `OnInitDialog`) | Creates a dialog, then `SetParent(dialog, taskbarHwnd)`. If that fails, it floats the window over the taskbar and forces it topmost when the taskbar has focus. It retries every 10 s and warns after repeated failures. | `CreateWindowEx(WS_CHILD, parent = taskbar)` directly. If that fails we don't fall back to a floating window, because a topmost window could cover application content. We retry with backoff and log. |
| **Finding the secondary taskbar** (`TaskbarHelper.cpp`) | `EnumWindows` for class `Shell_SecondaryTrayWnd`, sorted by monitor, with the index chosen by the user. | Same class name. We drop any window that sits on the primary monitor and pick the left-most secondary monitor, so no setting is needed. |
| **Win11 position** (`Win11TaskbarDlg.cpp` `AdjustTaskbarWndPos`) | `TrayNotifyWnd` gives the clock edge on the primary taskbar. On a Win11 secondary taskbar that window doesn't exist, so it hard-codes **88 DIP** for the clock area. It centres vertically using the Start button's height (to handle touch-mode taskbars). | We use a `ClockButton`/`TrayNotifyWnd` child if one exists. Otherwise we **measure** the user's actual short time and date strings, add padding, and use at least 88 DIP. `--clock-reserve=N` overrides this. |
| **Explorer restart** (`TrafficMonitorDlg.cpp`) | `RegisterWindowMessage("TaskbarCreated")`, then closes and reopens the taskbar window. | Same documented broadcast, received by a hidden *top-level* host window (a child window never sees broadcasts), plus a 1 s check of `IsWindow`/`GetParent`. |
| **DPI** | Gets the DPI from the monitor under the taskbar rect. `WM_DPICHANGED` is debounced with a 500 ms timer. | PerMonitorV2 manifest. Every tick reads `GetDpiForMonitor(MonitorFromWindow(taskbar))` and rebuilds the font and bitmap when it changes. |
| **Display changes** | `WM_DISPLAYCHANGE` sets off a re-check every 2 s. | `WM_DISPLAYCHANGE` marks the layout dirty. The 1 s poll handles unplugging: the secondary taskbar is destroyed, our child goes with it, and we wait until it comes back. |
| **Transparency** | Colour key (`LWA_COLORKEY`) for GDI, or `UpdateLayeredWindowIndirect` with D2D/DirectComposition. Avoids a pure-black key on Win11 because it broke right-click menus. | Per-pixel alpha with `UpdateLayeredWindow`: GDI grayscale coverage becomes alpha, so there's no extra rendering library. Falls back to a colour key (RGB 1,1,1) if Windows refuses. The background alpha is 1, not 0, so the menu still receives clicks. |
| **Theme** (`WindowsSettingHelper.cpp`) | Registry `SystemUsesLightTheme`, `TaskbarAl`, `MMTaskbarEnabled`. | `SystemUsesLightTheme`, `ShowSecondsInSystemClock`, and high contrast via `SPI_GETHIGHCONTRAST`. Re-read on `WM_SETTINGCHANGE` and every 10 s. |
| **Sensors** | LibreHardwareMonitorLib in-process (the whole app may run elevated). | Native APIs and NVML in the unprivileged process. LHM only in a separate, optional, elevated helper. |

## 2. Process model

```
┌───────────────────────────── TaskbarMonitor.exe (asInvoker, never elevated, 0 NuGet deps) ─────────────────────────────┐
│ UI thread (must never block — it shares an input queue with Explorer's taskbar)                                        │
│   Host window (hidden top-level): TaskbarCreated / WM_DISPLAYCHANGE / WM_SETTINGCHANGE, 1 s WM_TIMER, context menu      │
│   Widget (WS_CHILD of Shell_SecondaryTrayWnd, layered): renders latest Snapshot                                       │
│ Thread "NativeSensors": GetSystemTimes (CPU %), GlobalMemoryStatusEx (RAM)                                            │
│ Thread "NvmlSensors":   nvml.dll from System32 → GPU %, GPU °C, VRAM                                                   │
│ Thread "CpuTempPipe":   named-pipe SERVER, DACL = current user only, IN direction only                               │
└─────────────────────────────────────────────────────────▲─────────────────────────────────────────────────────────────┘
                                                          │  "T 45.3\n" once per second (write-only from the helper)
┌──────────────── CpuTempHelper\TaskbarMonitor.CpuTempHelper.exe (optional, elevated, self-contained) ───────────────────┐
│ LibreHardwareMonitorLib 0.9.6, IsCpuEnabled only → PawnIO driver (installed separately by the user)                  │
│ Pipe CLIENT, OUT direction only; sends only if the server is TaskbarMonitor.exe from the parent folder                │
│ Started by a per-user "at logon, highest privileges" scheduled task (scripts/install.ps1, run only with approval)     │
└───────────────────────────────────────────────────────────────────────────────────────────────────────────────────────┘
```

Why the elevated side is the pipe **client**: an elevated process's default owner is `Administrators`.
A pipe it created would refuse the unprivileged reader, or would need a hand-built DACL. Letting the
unprivileged app own the pipe gives a simple current-user-only DACL. Because the elevated helper never
reads, nothing can send it commands.

## 3. UI tick (every 1 s, UI thread)

1. **Attach**: if there's no widget, or its parent is gone, find `Shell_SecondaryTrayWnd` on a
   non-primary monitor and create the child window. If there's no secondary taskbar we stay idle and
   **never** fall back to the primary taskbar.
2. **Layout**: read the taskbar's client rect, monitor DPI and any clock child. Anchor =
   clock-child left edge, or `width − clockReserve`. Widget x = anchor − 9 DIP − width, vertically
   centred. `SetWindowPos` is called only when something changed.
3. **Render**: take `SensorHub.Current` (a lock-protected copy, which never waits on hardware). Each
   value is drawn as **fresh**, **stale** (older than 3.5 s: dimmed, with a `?` suffix) or
   **unavailable** (no value, an error, or older than 15 s: dimmed `N/A`). Right-click shows the exact
   reason for each value.

Temperatures turn **red** at ≥ 85 °C (CPU) or ≥ 80 °C (GPU) and return to normal 3 °C below that, so a
value hovering at the limit doesn't flicker. In high-contrast mode the user's colours are kept.

The widget's width is fixed for a given DPI (measured from worst-case strings such as `100%?`), so it
doesn't shift as the numbers change.

## 4. Reliance on undocumented or unsupported Windows behaviour

None of this is a supported extension point. Microsoft does not provide an API for third-party content
in the Windows 11 taskbar.

| # | Behaviour | Where | If it changes |
|---|---|---|---|
| U1 | Secondary taskbars are top-level windows of class `Shell_SecondaryTrayWnd` | `TaskbarLocator` | Widget never attaches; log says "no secondary-monitor taskbar found". |
| U2 | Cross-process `WS_CHILD` in Explorer's taskbar window is tolerated and drawn above the XAML island | `TaskbarWidget` | Creation fails (logged with the Win32 error) or the widget is hidden behind taskbar content. |
| U3 | A cross-process parent/child **attaches input queues**. This is documented behaviour, but the consequence is that a hung UI thread can stall taskbar input. | design rule | Mitigated: the UI thread does no I/O, takes no locks held by sensor threads during I/O, and makes no hardware calls. |
| U4 | `UpdateLayeredWindow` works on a layered child of the taskbar | `TaskbarWidget.Present` | Automatic fallback to `LWA_COLORKEY` (logged). |
| U5 | The Win11 secondary taskbar has no Win32 clock window. Clock width is estimated from the locale time/date strings + ~32 DIP padding (minimum 88 DIP, TrafficMonitor's figure). Newer builds (24H2/25H2 multi-monitor tray updates) may add icons next to the clock. | `WidgetRenderer.EstimateClockReservePx` | Widget overlaps or leaves a gap next to the clock → use `--clock-reserve=N` and report the `--diag` log. |
| U6 | Registry values `SystemUsesLightTheme`, `ShowSecondsInSystemClock` | `ThemeInfo` | Text colour or clock estimate is wrong; defaults are used. |
| U7 | The Windows 11 clock font is "Segoe UI Variable Text" at the system message-font size | `WidgetRenderer.CreateTaskbarFont` | Slight visual mismatch only. |

Documented APIs used: `TaskbarCreated`, `GetDpiForMonitor`, `SystemParametersInfoForDpi`,
`UpdateLayeredWindow`, layered child windows (Windows 8+), `GetSystemTimes`, `GlobalMemoryStatusEx`,
NVML, named pipes.

## 5. "Do not overlap application content"

Because the widget is a child of the taskbar, Windows clips it to the taskbar and hides it whenever the
taskbar is hidden: auto-hide, full-screen apps, or the monitor going away. It can never cover an
application window. Inside the taskbar it takes about 210 px (at 100 % scaling) to the left of the clock.
With a left-aligned taskbar holding very many pinned or running apps, the buttons could reach it.
Explorer gives no way to detect that on the XAML taskbar, so it's a known limitation.

## 6. Resource budget (design targets, to be measured — see TESTING.md)

* One UI thread and two 1 Hz sensor threads at BelowNormal priority, plus one pipe thread that is idle
  until the helper connects.
* About 210×32 px of 32-bpp bitmap. The font is rebuilt only on DPI or system-font changes.
* Workstation, non-concurrent GC; no WinForms, WPF or System.Drawing.
* Target: < 0.1 % CPU and < 30 MB private memory for the main app.

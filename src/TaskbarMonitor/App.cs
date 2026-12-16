using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using TaskbarMonitor.Sensors;
using TaskbarMonitor.Taskbar;

namespace TaskbarMonitor;

internal sealed record Options(bool Mock, bool Diag, int? ClockReserveDip);

/// <summary>
/// UI-thread state machine. A hidden top-level "host" window receives broadcast messages
/// (TaskbarCreated, WM_DISPLAYCHANGE, WM_SETTINGCHANGE) that a child window would never see,
/// drives a 1-second timer and owns the context menu.
///
/// Every tick: (1) make sure the widget is attached to a live secondary taskbar, (2) recompute layout
/// from current taskbar geometry / DPI / theme, (3) render the latest sensor snapshot.
/// Polling geometry every second is what makes Explorer restarts, monitor unplug/replug, DPI changes and
/// taskbar auto-hide robust without relying on any undocumented notification.
/// </summary>
internal sealed unsafe class App : IDisposable
{
    public const string HostClassName = "TaskbarMonitor.Host";
    private const nuint TickTimerId = 1;
    private const uint TickMs = 1_000;
    private const double GapDip = 16;        // space between widget and the clock button (24 px at 150 %), tuned by eye on request
    private const long ThemeRefreshMs = 10_000;
    private const int MenuExit = 1, MenuOpenLog = 2, MenuAutostart = 3;
    private const uint WM_TRAY = Native.WM_APP + 2; // notification-area icon callback
    private const uint TrayIconId = 1;

    private static App? s_app; // WndProcs are static; there is exactly one App per process.

    private readonly Options _options;
    private readonly ISensorHub _sensors;
    private readonly WidgetRenderer _renderer = new();
    private readonly TaskbarWidget _widget = new();
    private readonly nint _instance = Native.GetModuleHandleW(null);
    private readonly uint _taskbarCreatedMsg;

    private nint _host;
    private ThemeInfo _theme;
    private long _themeReadTick;
    private long _nextAttachTick;
    private int _attachFailures;
    private bool _layoutDirty = true;
    private TaskbarInfo? _taskbar;
    private nint _trayIcon;
    private bool _trayAdded;

    public App(Options options)
    {
        _options = options;
        _sensors = options.Mock ? new MockSensorHub() : new SensorHub();
        _taskbarCreatedMsg = Native.RegisterWindowMessageW("TaskbarCreated"); // documented shell broadcast
        s_app = this;
    }

    public int Run()
    {
        RegisterHostClass();
        TaskbarWidget.RegisterClass(_instance, &WidgetProc);

        _host = Native.CreateWindowExW(Native.WS_EX_TOOLWINDOW, HostClassName, "TaskbarMonitor", Native.WS_POPUP,
            0, 0, 0, 0, 0, 0, _instance, 0);
        if (_host == 0) throw new InvalidOperationException($"host window creation failed ({Marshal.GetLastPInvokeError()})");

        _theme = ThemeInfo.Read();
        _themeReadTick = Environment.TickCount64;
        AddTrayIcon();
        _sensors.Start();
        if (_options.Diag) TaskbarLocator.DumpToLog();

        Tick();
        Native.SetTimer(_host, TickTimerId, TickMs, 0);

        while (Native.GetMessageW(out var msg, 0, 0, 0) > 0)
        {
            Native.TranslateMessage(msg);
            Native.DispatchMessageW(msg);
        }
        return 0;
    }

    // ------------------------------------------------------------------ tick

    private void Tick()
    {
        try
        {
            if (Environment.TickCount64 - _themeReadTick > ThemeRefreshMs) RefreshTheme();
            if (!EnsureAttached()) return;
            if (!UpdateLayout()) return;
            _renderer.Render(_sensors.Current, _theme, _widget.Mode);
            _widget.Present(_renderer, _theme.TextColor);
        }
        catch (Exception ex)
        {
            Log.Error("Tick failed: " + ex);
            _widget.Destroy();
            _layoutDirty = true;
            _nextAttachTick = Environment.TickCount64 + 5_000;
        }
    }

    private bool EnsureAttached()
    {
        if (_widget.Hwnd != 0 && !_widget.IsAlive)
        {
            Log.Change("Widget", "taskbar or widget went away; detaching");
            _widget.Destroy();
            _taskbar = null;
        }
        if (_widget.Hwnd != 0) return true;

        long now = Environment.TickCount64;
        if (now < _nextAttachTick) return false;

        var tb = TaskbarLocator.FindSecondaryTaskbar();
        if (tb is null)
        {
            Log.Change("Taskbar", "no secondary-monitor taskbar found (single monitor, or 'show taskbar on all displays' is off); waiting");
            _nextAttachTick = now + 2_000;
            return false;
        }

        if (!_widget.Create(tb.Hwnd, _instance))
        {
            _attachFailures++;
            _nextAttachTick = now + Math.Min(30_000, 2_000 * _attachFailures);
            return false;
        }

        _attachFailures = 0;
        _taskbar = tb;
        _layoutDirty = true;
        Log.Change("Taskbar", $"secondary taskbar 0x{tb.Hwnd:X} rect={tb.WindowRect} monitor={tb.MonitorRect} dpi={tb.Dpi}");
        if (_options.Diag) TaskbarLocator.DumpToLog();
        return true;
    }

    private bool UpdateLayout()
    {
        var tb = TaskbarLocator.Describe(_widget.ParentTaskbar);
        if (tb is null)
        {
            Log.Change("Widget", "taskbar no longer on a secondary monitor; detaching");
            _widget.Destroy();
            _taskbar = null;
            return false;
        }

        bool geometryChanged = _taskbar is null || tb.Dpi != _taskbar.Dpi ||
                               tb.ClientRect.Width != _taskbar.ClientRect.Width ||
                               tb.ClientRect.Height != _taskbar.ClientRect.Height ||
                               tb.ClockLeftClientX != _taskbar.ClockLeftClientX;
        if (geometryChanged && _taskbar is not null)
            Log.Info($"Taskbar geometry changed: rect={tb.WindowRect} dpi={tb.Dpi} clockChild={tb.ClockLeftClientX?.ToString(CultureInfo.InvariantCulture) ?? "none"}");

        _taskbar = tb;
        _renderer.Configure(tb.Dpi);

        int reserve = _options.ClockReserveDip is int dip
            ? Native.Scale(dip, tb.Dpi)
            : _renderer.EstimateClockReservePx(_theme.ShowSeconds);
        int anchor = tb.ClockLeftClientX ?? (tb.ClientRect.Width - reserve);

        int w = _renderer.Width, h = Math.Min(_renderer.Height, tb.ClientRect.Height);
        int x = anchor - (int)Math.Round(GapDip * tb.Dpi / 96.0) - w;
        int y = Math.Max(0, (tb.ClientRect.Height - h) / 2);
        if (x < 0) { Log.Change("Layout", "taskbar too narrow for widget", warn: true); x = 0; }

        _widget.SetBounds(x, y, w, h, force: _layoutDirty || geometryChanged);
        if (_layoutDirty || geometryChanged)
            Log.Change("Layout", $"x={x} y={y} w={w} h={h} anchor={anchor} ({(tb.ClockLeftClientX is null ? $"estimated clock reserve {reserve}px" : "clock child window")})");
        _layoutDirty = false;
        return true;
    }

    private void RefreshTheme()
    {
        var t = ThemeInfo.Read();
        _themeReadTick = Environment.TickCount64;
        if (t != _theme)
        {
            Log.Info($"Theme changed: light={t.LightTaskbar} highContrast={t.HighContrast} seconds={t.ShowSeconds}");
            _theme = t;
            _layoutDirty = true;
        }
    }

    // ------------------------------------------------------------------ notification-area icon

    /// <summary>
    /// Adds a small icon to the primary taskbar's notification area (on Windows 11 new icons land in the
    /// "hidden icons" overflow by default). Left- or right-click opens the same menu as the widget, so the
    /// app can be controlled even when the widget is not attached. Documented Shell_NotifyIcon API.
    /// The tooltip is static on purpose: Shell_NotifyIcon is a synchronous call into Explorer, so it is
    /// only used on startup, after Explorer restarts, and at exit.
    /// </summary>
    private void AddTrayIcon()
    {
        if (_trayIcon == 0)
        {
            nint small = 0;
            if (Environment.ProcessPath is string exe && Native.ExtractIconExW(exe, 0, null, &small, 1) > 0 && small != 0)
                _trayIcon = small;
            else
                _trayIcon = Native.LoadIconW(0, 32512 /* IDI_APPLICATION */);
        }

        var nid = NewTrayData();
        nid.UFlags = Native.NIF_MESSAGE | Native.NIF_ICON | Native.NIF_TIP;
        nid.UCallbackMessage = WM_TRAY;
        nid.HIcon = _trayIcon;
        nid.SetTip("TaskbarMonitor - click for status and options");
        _trayAdded = Native.Shell_NotifyIconW(Native.NIM_ADD, ref nid);
        if (!_trayAdded) Log.Change("Tray", "notification-area icon could not be added (will retry after Explorer restarts)", warn: true);
        else Log.Change("Tray", "notification-area icon added");
    }

    private void RemoveTrayIcon()
    {
        if (!_trayAdded) return;
        var nid = NewTrayData();
        Native.Shell_NotifyIconW(Native.NIM_DELETE, ref nid);
        _trayAdded = false;
    }

    private NOTIFYICONDATAW NewTrayData() => new()
    {
        CbSize = (uint)sizeof(NOTIFYICONDATAW),
        HWnd = _host,
        UID = TrayIconId,
    };

    // ------------------------------------------------------------------ context menu

    private void ShowMenu()
    {
        var s = _sensors.Current;
        nint menu = Native.CreatePopupMenu();
        try
        {
            void Info(string text) => Native.AppendMenuW(menu, Native.MF_STRING | Native.MF_GRAYED, 0, text);

            Info($"CPU load: {Describe(s.CpuLoad, v => $"{v.Value:0}%")}");
            Info($"CPU temperature: {Describe(s.CpuTemp, v => $"{v.Value:0.0} °C")}  [{s.CpuTempSource}]");
            Info($"RAM: {Describe(s.Ram, v => $"{Gib(v.Value):0.0} / {Gib(v.Total):0.0} GiB")}");
            Info($"GPU: {(string.IsNullOrEmpty(s.GpuName) ? "(none)" : s.GpuName)}");
            Info($"GPU load: {Describe(s.GpuLoad, v => $"{v.Value:0}%")}   temperature: {Describe(s.GpuTemp, v => $"{v.Value:0} °C")}");
            Info($"VRAM: {Describe(s.Vram, v => $"{Gib(v.Value):0.0} / {Gib(v.Total):0.0} GiB")}");
            if (_taskbar is not null)
                Info($"Taskbar 0x{_taskbar.Hwnd:X}, {_taskbar.Dpi} DPI, font '{_renderer.FontFace}', {_widget.Mode}");
            if (_taskbar is null)
                Info("Widget: waiting for the secondary-monitor taskbar");
            Native.AppendMenuW(menu, Native.MF_SEPARATOR, 0, null);
            Native.AppendMenuW(menu, Native.MF_STRING | (Autostart.IsEnabled() ? Native.MF_CHECKED : 0), (nuint)MenuAutostart, "Start with Windows");
            Native.AppendMenuW(menu, Native.MF_STRING, (nuint)MenuOpenLog, "Open log folder");
            Native.AppendMenuW(menu, Native.MF_STRING, (nuint)MenuExit, "Exit");

            Native.GetCursorPos(out var pt);
            Native.SetForegroundWindow(_host); // required so the menu closes when clicking elsewhere
            int cmd = Native.TrackPopupMenu(menu, Native.TPM_RETURNCMD | Native.TPM_RIGHTBUTTON | Native.TPM_BOTTOMALIGN | Native.TPM_NONOTIFY,
                pt.X, pt.Y, 0, _host, 0);
            Native.PostMessageW(_host, 0 /* WM_NULL */, 0, 0);

            if (cmd == MenuExit) Native.PostMessageW(_host, Native.WM_CLOSE, 0, 0);
            else if (cmd == MenuOpenLog) OpenLogFolder();
            else if (cmd == MenuAutostart) Autostart.Set(!Autostart.IsEnabled());
        }
        finally { Native.DestroyMenu(menu); }
    }

    private static void OpenLogFolder()
    {
        try
        {
            Directory.CreateDirectory(Log.Directory);
            // explorer.exe from System32's parent (the Windows directory), by absolute path.
            string explorer = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
            Process.Start(new ProcessStartInfo(explorer) { ArgumentList = { Log.Directory }, UseShellExecute = false });
        }
        catch (Exception ex) { Log.Warn("Open log folder failed: " + ex.Message); }
    }

    private static double Gib(double bytes) => bytes / (1024.0 * 1024 * 1024);

    private static string Describe(Reading r, Func<Reading, string> fmt) => ReadingPolicy.Classify(r) switch
    {
        Freshness.Fresh => fmt(r),
        Freshness.Stale => $"{fmt(r)} (stale, {r.AgeMs / 1000.0:0.0} s old)",
        _ => "unavailable" + (r.Error is null ? (r.Tick == 0 ? "" : $" (no update for {r.AgeMs / 1000} s)") : $" ({r.Error})"),
    };

    // ------------------------------------------------------------------ window procedures

    private void RegisterHostClass()
    {
        var wc = new WNDCLASSEXW
        {
            CbSize = (uint)sizeof(WNDCLASSEXW),
            LpfnWndProc = (nint)(delegate* unmanaged<nint, uint, nint, nint, nint>)&HostProc,
            HInstance = _instance,
            LpszClassName = Marshal.StringToHGlobalUni(HostClassName),
        };
        if (Native.RegisterClassExW(ref wc) == 0)
            throw new InvalidOperationException($"RegisterClassEx({HostClassName}) failed ({Marshal.GetLastPInvokeError()})");
    }

    [UnmanagedCallersOnly]
    private static nint HostProc(nint hwnd, uint msg, nint wParam, nint lParam)
    {
        var app = s_app;
        try
        {
            if (app is not null)
            {
                if (msg == app._taskbarCreatedMsg && msg != 0)
                {
                    Log.Info("TaskbarCreated received (Explorer restarted); re-attaching");
                    app._widget.Destroy();
                    app._taskbar = null;
                    app._nextAttachTick = 0;
                    app._layoutDirty = true;
                    app._trayAdded = false; // the old notification area is gone; add the icon again
                    app.AddTrayIcon();
                    app.Tick();
                    return 0;
                }

                switch (msg)
                {
                    case WM_TRAY:
                        // Legacy callback format: lParam carries the mouse message.
                        if ((uint)lParam is Native.WM_RBUTTONUP or Native.WM_LBUTTONUP) app.ShowMenu();
                        return 0;
                    case Native.WM_TIMER when wParam == (nint)TickTimerId:
                        app.Tick();
                        return 0;
                    case Native.WM_DISPLAYCHANGE:
                    case Native.WM_DPICHANGED:
                        Log.Info($"Display change message 0x{msg:X}");
                        app._layoutDirty = true;
                        app._nextAttachTick = 0;
                        return 0;
                    case Native.WM_SETTINGCHANGE:
                        app.RefreshTheme(); // theme, high contrast, clock format and taskbar settings
                        app._renderer.Invalidate(); // system font / text scaling may have changed
                        app._layoutDirty = true;
                        return Native.DefWindowProcW(hwnd, msg, wParam, lParam);
                    case Native.WM_ENDSESSION when wParam != 0:
                        app.Shutdown();
                        return 0;
                    case Native.WM_CLOSE:
                        app.Shutdown();
                        return 0;
                    case Native.WM_DESTROY:
                        Native.PostQuitMessage(0);
                        return 0;
                }
            }
        }
        catch (Exception ex) { Log.Error("HostProc: " + ex); }
        return Native.DefWindowProcW(hwnd, msg, wParam, lParam);
    }

    [UnmanagedCallersOnly]
    private static nint WidgetProc(nint hwnd, uint msg, nint wParam, nint lParam)
    {
        var app = s_app;
        try
        {
            if (app is not null)
            {
                switch (msg)
                {
                    // The messages below are handled here instead of DefWindowProc because, for a child window,
                    // DefWindowProc forwards them to the parent with SendMessage - i.e. a synchronous call into
                    // Explorer that would block this thread if Explorer were busy.
                    case Native.WM_MOUSEACTIVATE:
                        return Native.MA_NOACTIVATE; // never steal focus from the user's window
                    case Native.WM_SETCURSOR:
                        Native.SetCursor(Native.LoadCursorW(0, Native.IDC_ARROW));
                        return 1;
                    case Native.WM_MOUSEWHEEL:
                    case Native.WM_MOUSEHWHEEL:
                        return 0;
                    case Native.WM_RBUTTONUP:
                        app.ShowMenu();
                        return 0;
                    case Native.WM_PAINT:
                        app._widget.Paint(app._renderer);
                        return 0;
                    case Native.WM_DESTROY:
                        if (hwnd == app._widget.Hwnd)
                        {
                            // Normal when Explorer restarts or the monitor is disconnected: the taskbar destroys
                            // its children. Do NOT quit; the next tick re-attaches when a taskbar is available.
                            Log.Change("Widget", "widget window destroyed");
                            app._widget.Forget();
                            app._layoutDirty = true;
                        }
                        return 0;
                }
            }
        }
        catch (Exception ex) { Log.Error("WidgetProc: " + ex); }
        return Native.DefWindowProcW(hwnd, msg, wParam, lParam);
    }

    private void Shutdown()
    {
        Log.Info("Shutting down");
        Native.KillTimer(_host, TickTimerId);
        RemoveTrayIcon();
        _widget.Destroy();
        if (_host != 0) { Native.DestroyWindow(_host); _host = 0; }
    }

    public void Dispose()
    {
        _sensors.Dispose();
        _renderer.Dispose();
    }
}

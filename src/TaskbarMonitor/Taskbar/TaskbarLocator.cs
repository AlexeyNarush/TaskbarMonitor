using System.Runtime.InteropServices;

namespace TaskbarMonitor.Taskbar;

/// <summary>Geometry of the target taskbar, in physical pixels.</summary>
internal sealed record TaskbarInfo(
    nint Hwnd,
    RECT WindowRect,     // screen coordinates
    POINT ClientOrigin,  // screen position of the taskbar's client (0,0)
    RECT ClientRect,     // client coordinates
    nint Monitor,
    RECT MonitorRect,
    uint Dpi,
    int? ClockLeftClientX); // left edge of a clock/tray child window, if the taskbar exposes one

/// <summary>
/// Everything that depends on UNDOCUMENTED Explorer internals lives in this file:
///  * Secondary-monitor taskbars are top-level windows of class "Shell_SecondaryTrayWnd"
///    (primary is "Shell_TrayWnd"). Window class names are an implementation detail of Explorer.
///  * On Windows 11 the secondary taskbar is a XAML island; it has no Win32 child for the clock, so the
///    clock's position cannot be queried and is estimated (see WidgetRenderer.EstimateClockReservePx).
///    If a "ClockButton" or "TrayNotifyWnd" child does exist (Windows 10-style taskbars, ExplorerPatcher,
///    future builds) its left edge is used instead.
/// </summary>
internal static unsafe class TaskbarLocator
{
    public const string SecondaryTaskbarClass = "Shell_SecondaryTrayWnd";
    private static readonly string[] ClockChildClasses = { "ClockButton", "TrayNotifyWnd" };

    // EnumWindows / EnumChildWindows callbacks are only ever invoked synchronously on the UI thread.
    private static List<nint>? s_collect;

    /// <summary>
    /// Finds the taskbar on a non-primary monitor. With several secondary monitors, picks the one whose
    /// monitor is left-most (then top-most) so the choice is deterministic.
    /// Returns null if "Show my taskbar on all displays" is off or only one monitor is connected.
    /// </summary>
    public static TaskbarInfo? FindSecondaryTaskbar()
    {
        TaskbarInfo? best = null;
        foreach (var hwnd in EnumTopLevel())
        {
            if (Native.GetClassName(hwnd) != SecondaryTaskbarClass) continue;
            var info = Describe(hwnd);
            if (info is null) continue;
            if (best is null ||
                info.MonitorRect.Left < best.MonitorRect.Left ||
                (info.MonitorRect.Left == best.MonitorRect.Left && info.MonitorRect.Top < best.MonitorRect.Top))
                best = info;
        }
        return best;
    }

    /// <summary>Re-reads geometry for a known taskbar. Null if it is gone or now on the primary monitor.</summary>
    public static TaskbarInfo? Describe(nint hwnd)
    {
        if (!Native.IsWindow(hwnd)) return null;
        nint monitor = Native.MonitorFromWindow(hwnd, Native.MONITOR_DEFAULTTONULL);
        if (monitor == 0) return null;

        var mi = new MONITORINFO { CbSize = (uint)sizeof(MONITORINFO) };
        if (!Native.GetMonitorInfoW(monitor, ref mi)) return null;
        if ((mi.DwFlags & Native.MONITORINFOF_PRIMARY) != 0) return null; // only the secondary display

        if (!Native.GetWindowRect(hwnd, out var wr) || !Native.GetClientRect(hwnd, out var cr)) return null;
        if (cr.Width <= 0 || cr.Height <= 0) return null;

        var origin = new POINT();
        Native.ClientToScreen(hwnd, ref origin);

        return new TaskbarInfo(hwnd, wr, origin, cr, monitor, mi.RcMonitor, Native.GetMonitorDpi(monitor),
            FindClockLeft(hwnd, origin, cr));
    }

    private static int? FindClockLeft(nint taskbar, POINT origin, RECT client)
    {
        int? left = null;
        foreach (var child in EnumChildren(taskbar))
        {
            string cls = Native.GetClassName(child);
            if (Array.IndexOf(ClockChildClasses, cls) < 0 || !Native.IsWindowVisible(child)) continue;
            if (!Native.GetWindowRect(child, out var r) || r.Width <= 0) continue;
            int x = r.Left - origin.X;
            if (x > client.Width / 2 && (left is null || x < left)) left = x; // right half only
        }
        return left;
    }

    /// <summary>Writes the taskbar window tree to the log (for --diag and placement troubleshooting).</summary>
    public static void DumpToLog()
    {
        Log.Info("---- taskbar diagnostics ----");
        foreach (var hwnd in EnumTopLevel())
        {
            string cls = Native.GetClassName(hwnd);
            if (cls is not ("Shell_TrayWnd" or SecondaryTaskbarClass)) continue;

            Native.GetWindowRect(hwnd, out var wr);
            nint mon = Native.MonitorFromWindow(hwnd, Native.MONITOR_DEFAULTTONEAREST);
            var mi = new MONITORINFO { CbSize = (uint)sizeof(MONITORINFO) };
            Native.GetMonitorInfoW(mon, ref mi);
            Log.Info($"{cls} hwnd=0x{hwnd:X} rect={wr} visible={Native.IsWindowVisible(hwnd)} " +
                     $"monitor={mi.RcMonitor} primary={(mi.DwFlags & Native.MONITORINFOF_PRIMARY) != 0} dpi={Native.GetMonitorDpi(mon)}");

            foreach (var child in EnumChildren(hwnd))
            {
                Native.GetWindowRect(child, out var cr);
                Log.Info($"    child 0x{child:X} parent=0x{Native.GetParent(child):X} class={Native.GetClassName(child)} " +
                         $"rect={cr} visible={Native.IsWindowVisible(child)}");
            }
        }
        Log.Info("---- end taskbar diagnostics ----");
    }

    private static List<nint> EnumTopLevel()
    {
        s_collect = new List<nint>();
        try { Native.EnumWindows(&Collect, 0); return s_collect; }
        finally { s_collect = null; }
    }

    private static List<nint> EnumChildren(nint parent)
    {
        s_collect = new List<nint>();
        try { Native.EnumChildWindows(parent, &Collect, 0); return s_collect; }
        finally { s_collect = null; }
    }

    [UnmanagedCallersOnly]
    private static int Collect(nint hwnd, nint lParam)
    {
        s_collect?.Add(hwnd);
        return 1; // continue
    }
}

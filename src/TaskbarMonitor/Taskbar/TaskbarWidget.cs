using System.Runtime.InteropServices;

namespace TaskbarMonitor.Taskbar;

/// <summary>
/// The visible widget: a layered WS_CHILD window whose parent is the secondary taskbar.
///
/// UNDOCUMENTED / UNSUPPORTED BEHAVIOUR relied on here:
///  * Parenting a window into another process's window (Explorer's taskbar). CreateWindowEx/SetParent
///    allow it, but Microsoft does not support third-party content inside the taskbar, and a cross-process
///    parent/child relationship attaches the two threads' input queues. If this thread blocks, taskbar
///    input can stall. Therefore the UI thread never touches hardware, files, pipes or the network.
///  * Layered child windows (WS_EX_LAYERED on WS_CHILD) are documented for Windows 8+, but using
///    UpdateLayeredWindow on a child hosted by Explorer's XAML taskbar is not a documented scenario.
///    If it fails we fall back to colour-key transparency.
///  * Z-order among the taskbar's own children (the XAML island) is not a contract; we re-assert HWND_TOP
///    whenever the layout changes.
/// No code is injected into Explorer; this window is owned and painted entirely by our process.
/// </summary>
internal sealed unsafe class TaskbarWidget
{
    public const string ClassName = "TaskbarMonitor.Widget";

    public nint Hwnd { get; private set; }
    public nint ParentTaskbar { get; private set; }
    public RenderMode Mode { get; private set; } = RenderMode.PerPixelAlpha;
    private RECT _lastBounds;

    public bool IsAlive => Hwnd != 0 && Native.IsWindow(Hwnd) && Native.IsWindow(ParentTaskbar) &&
                           Native.GetParent(Hwnd) == ParentTaskbar;

    public static void RegisterClass(nint instance, delegate* unmanaged<nint, uint, nint, nint, nint> wndProc)
    {
        var wc = new WNDCLASSEXW
        {
            CbSize = (uint)sizeof(WNDCLASSEXW),
            LpfnWndProc = (nint)wndProc,
            HInstance = instance,
            HCursor = Native.LoadCursorW(0, Native.IDC_ARROW),
            LpszClassName = Marshal.StringToHGlobalUni(ClassName), // lives for the process lifetime
        };
        if (Native.RegisterClassExW(ref wc) == 0)
            throw new InvalidOperationException($"RegisterClassEx({ClassName}) failed ({Marshal.GetLastPInvokeError()})");
    }

    public bool Create(nint taskbar, nint instance)
    {
        // WS_EX_NOPARENTNOTIFY: no WM_PARENTNOTIFY round-trip into Explorer on create/destroy.
        const int exStyle = Native.WS_EX_LAYERED | Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE | Native.WS_EX_NOPARENTNOTIFY;
        const int style = Native.WS_CHILD | Native.WS_CLIPSIBLINGS;
        nint hwnd = Native.CreateWindowExW(exStyle, ClassName, "TaskbarMonitor", style, 0, 0, 1, 1, taskbar, 0, instance, 0);
        if (hwnd == 0)
        {
            Log.Change("Widget", $"CreateWindowEx as child of taskbar 0x{taskbar:X} failed ({Marshal.GetLastPInvokeError()})", warn: true);
            return false;
        }
        Hwnd = hwnd;
        ParentTaskbar = taskbar;
        Mode = RenderMode.PerPixelAlpha;
        _lastBounds = default;
        Log.Change("Widget", $"attached 0x{hwnd:X} to secondary taskbar 0x{taskbar:X}");
        return true;
    }

    /// <summary>Moves/resizes in the taskbar's client coordinates. Only calls into USER when something changed.</summary>
    public void SetBounds(int x, int y, int w, int h, bool force)
    {
        var b = new RECT { Left = x, Top = y, Right = x + w, Bottom = y + h };
        if (!force && b.Left == _lastBounds.Left && b.Top == _lastBounds.Top &&
            b.Right == _lastBounds.Right && b.Bottom == _lastBounds.Bottom) return;
        _lastBounds = b;
        // HWND_TOP (0): keep above the taskbar's XAML content.
        Native.SetWindowPos(Hwnd, 0, x, y, w, h, Native.SWP_NOACTIVATE | Native.SWP_SHOWWINDOW | Native.SWP_NOOWNERZORDER);
        Log.Debug($"Widget bounds {b}");
    }

    /// <summary>Pushes the renderer's bitmap to the screen.</summary>
    public void Present(WidgetRenderer renderer, uint textColor)
    {
        if (Mode == RenderMode.PerPixelAlpha)
        {
            var size = new SIZE { Cx = renderer.Width, Cy = renderer.Height };
            var src = new POINT();
            var blend = new BLENDFUNCTION
            {
                BlendOp = Native.AC_SRC_OVER,
                SourceConstantAlpha = 255,
                AlphaFormat = Native.AC_SRC_ALPHA,
            };
            if (Native.UpdateLayeredWindow(Hwnd, 0, null, &size, renderer.Dc, &src, 0, &blend, Native.ULW_ALPHA))
                return;

            int err = Marshal.GetLastPInvokeError();
            Log.Warn($"UpdateLayeredWindow failed ({err}); falling back to colour-key rendering");
            Mode = RenderMode.ColorKey;
            Native.SetLayeredWindowAttributes(Hwnd, WidgetRenderer.KeyFor(textColor), 0, Native.LWA_COLORKEY);
            return; // caller re-renders in colour-key mode on the next tick
        }

        Native.SetLayeredWindowAttributes(Hwnd, WidgetRenderer.KeyFor(textColor), 0, Native.LWA_COLORKEY);
        Native.InvalidateRect(Hwnd, 0, false);
    }

    /// <summary>WM_PAINT handler, used only in colour-key mode.</summary>
    public void Paint(WidgetRenderer? renderer)
    {
        nint hdc = Native.BeginPaint(Hwnd, out var ps);
        if (hdc != 0 && renderer is not null && Mode == RenderMode.ColorKey)
            Native.BitBlt(hdc, 0, 0, renderer.Width, renderer.Height, renderer.Dc, 0, 0, Native.SRCCOPY);
        Native.EndPaint(Hwnd, ps);
    }

    public void Destroy()
    {
        if (Hwnd != 0 && Native.IsWindow(Hwnd)) Native.DestroyWindow(Hwnd);
        Forget();
    }

    /// <summary>Called when the window was destroyed externally (e.g. Explorer restarted and took its children).</summary>
    public void Forget()
    {
        Hwnd = 0;
        ParentTaskbar = 0;
        _lastBounds = default;
    }
}

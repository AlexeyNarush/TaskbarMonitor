// Minimal Win32 interop for TaskbarMonitor. Only documented, public Win32 APIs are declared here.
// Undocumented *behaviour* (taskbar window classes, layout) is isolated in Taskbar/TaskbarLocator.cs.
using System.Runtime.InteropServices;

namespace TaskbarMonitor;

[StructLayout(LayoutKind.Sequential)]
internal struct RECT
{
    public int Left, Top, Right, Bottom;
    public readonly int Width => Right - Left;
    public readonly int Height => Bottom - Top;
    public override readonly string ToString() => $"({Left},{Top})-({Right},{Bottom}) {Width}x{Height}";
}

[StructLayout(LayoutKind.Sequential)]
internal struct POINT { public int X, Y; }

[StructLayout(LayoutKind.Sequential)]
internal struct SIZE { public int Cx, Cy; }

[StructLayout(LayoutKind.Sequential)]
internal struct MSG
{
    public nint Hwnd;
    public uint Message;
    public nint WParam;
    public nint LParam;
    public uint Time;
    public POINT Pt;
    public uint LPrivate;
}

[StructLayout(LayoutKind.Sequential)]
internal struct WNDCLASSEXW
{
    public uint CbSize;
    public uint Style;
    public nint LpfnWndProc;
    public int CbClsExtra;
    public int CbWndExtra;
    public nint HInstance;
    public nint HIcon;
    public nint HCursor;
    public nint HbrBackground;
    public nint LpszMenuName;
    public nint LpszClassName;
    public nint HIconSm;
}

[StructLayout(LayoutKind.Sequential)]
internal struct MONITORINFO
{
    public uint CbSize;
    public RECT RcMonitor;
    public RECT RcWork;
    public uint DwFlags;
}

[StructLayout(LayoutKind.Sequential)]
internal struct BLENDFUNCTION
{
    public byte BlendOp;
    public byte BlendFlags;
    public byte SourceConstantAlpha;
    public byte AlphaFormat;
}

[StructLayout(LayoutKind.Sequential)]
internal struct BITMAPINFOHEADER
{
    public uint BiSize;
    public int BiWidth;
    public int BiHeight;
    public ushort BiPlanes;
    public ushort BiBitCount;
    public uint BiCompression;
    public uint BiSizeImage;
    public int BiXPelsPerMeter;
    public int BiYPelsPerMeter;
    public uint BiClrUsed;
    public uint BiClrImportant;
}

[StructLayout(LayoutKind.Sequential)]
internal struct BITMAPINFO
{
    public BITMAPINFOHEADER Header;
    public uint Colors; // one RGBQUAD, unused for 32bpp BI_RGB
}

// Face name kept as ushort[] (UTF-16 code units) so the struct stays blittable.
[StructLayout(LayoutKind.Sequential)]
internal unsafe struct LOGFONTW
{
    public int LfHeight, LfWidth, LfEscapement, LfOrientation, LfWeight;
    public byte LfItalic, LfUnderline, LfStrikeOut, LfCharSet, LfOutPrecision, LfClipPrecision, LfQuality, LfPitchAndFamily;
    public fixed ushort LfFaceName[32];

    public string FaceName
    {
        get
        {
            fixed (ushort* p = LfFaceName) return new string((char*)p);
        }
        set
        {
            fixed (ushort* p = LfFaceName)
            {
                int n = Math.Min(value.Length, 31);
                for (int i = 0; i < n; i++) p[i] = value[i];
                p[n] = 0;
            }
        }
    }
}

[StructLayout(LayoutKind.Sequential)]
internal struct NONCLIENTMETRICSW
{
    public uint CbSize;
    public int IBorderWidth, IScrollWidth, IScrollHeight, ICaptionWidth, ICaptionHeight;
    public LOGFONTW LfCaptionFont;
    public int ISmCaptionWidth, ISmCaptionHeight;
    public LOGFONTW LfSmCaptionFont;
    public int IMenuWidth, IMenuHeight;
    public LOGFONTW LfMenuFont;
    public LOGFONTW LfStatusFont;
    public LOGFONTW LfMessageFont;
    public int IPaddedBorderWidth;
}

// Character fields declared as ushort to keep the struct blittable (no ANSI/Unicode ambiguity).
[StructLayout(LayoutKind.Sequential)]
internal struct TEXTMETRICW
{
    public int TmHeight, TmAscent, TmDescent, TmInternalLeading, TmExternalLeading, TmAveCharWidth,
        TmMaxCharWidth, TmWeight, TmOverhang, TmDigitizedAspectX, TmDigitizedAspectY;
    public ushort TmFirstChar, TmLastChar, TmDefaultChar, TmBreakChar;
    public byte TmItalic, TmUnderlined, TmStruckOut, TmPitchAndFamily, TmCharSet;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct PAINTSTRUCT
{
    public nint Hdc;
    public int FErase;
    public RECT RcPaint;
    public int FRestore;
    public int FIncUpdate;
    public fixed byte RgbReserved[32];
}

[StructLayout(LayoutKind.Sequential)]
internal struct HIGHCONTRASTW
{
    public uint CbSize;
    public uint DwFlags;
    public nint LpszDefaultScheme;
}

// NOTIFYICONDATAW (Vista+ layout). Text fields as ushort buffers to stay blittable.
[StructLayout(LayoutKind.Sequential)]
internal unsafe struct NOTIFYICONDATAW
{
    public uint CbSize;
    public nint HWnd;
    public uint UID;
    public uint UFlags;
    public uint UCallbackMessage;
    public nint HIcon;
    public fixed ushort SzTip[128];
    public uint DwState;
    public uint DwStateMask;
    public fixed ushort SzInfo[256];
    public uint UTimeoutOrVersion;
    public fixed ushort SzInfoTitle[64];
    public uint DwInfoFlags;
    public Guid GuidItem;
    public nint HBalloonIcon;

    public void SetTip(string text)
    {
        fixed (ushort* p = SzTip)
        {
            int n = Math.Min(text.Length, 127);
            for (int i = 0; i < n; i++) p[i] = text[i];
            p[n] = 0;
        }
    }
}

[StructLayout(LayoutKind.Sequential)]
internal struct MEMORYSTATUSEX
{
    public uint DwLength;
    public uint DwMemoryLoad;
    public ulong UllTotalPhys, UllAvailPhys, UllTotalPageFile, UllAvailPageFile,
        UllTotalVirtual, UllAvailVirtual, UllAvailExtendedVirtual;
}

[StructLayout(LayoutKind.Sequential)]
internal struct SYSTEMTIME
{
    public ushort Year, Month, DayOfWeek, Day, Hour, Minute, Second, Milliseconds;
}

internal static unsafe class Native
{
    // Window styles / messages / flags
    public const int WS_CHILD = 0x40000000;
    public const int WS_POPUP = unchecked((int)0x80000000);
    public const int WS_CLIPSIBLINGS = 0x04000000;
    public const int WS_EX_LAYERED = 0x00080000;
    public const int WS_EX_TOOLWINDOW = 0x00000080;
    public const int WS_EX_NOACTIVATE = 0x08000000;
    public const int WS_EX_NOPARENTNOTIFY = 0x00000004;

    public const uint WM_DESTROY = 0x0002;
    public const uint WM_CLOSE = 0x0010;
    public const uint WM_PAINT = 0x000F;
    public const uint WM_QUERYENDSESSION = 0x0011;
    public const uint WM_ENDSESSION = 0x0016;
    public const uint WM_SETTINGCHANGE = 0x001A;
    public const uint WM_SETCURSOR = 0x0020;
    public const uint WM_MOUSEACTIVATE = 0x0021;
    public const uint WM_MOUSEWHEEL = 0x020A;
    public const uint WM_MOUSEHWHEEL = 0x020E;
    public const int IDC_ARROW = 32512;
    public const uint WM_DISPLAYCHANGE = 0x007E;
    public const uint WM_TIMER = 0x0113;
    public const uint WM_RBUTTONUP = 0x0205;
    public const uint WM_DPICHANGED = 0x02E0;
    public const uint WM_APP = 0x8000;
    public const nint MA_NOACTIVATE = 3;

    public const uint SWP_NOZORDER = 0x0004;
    public const uint SWP_NOACTIVATE = 0x0010;
    public const uint SWP_SHOWWINDOW = 0x0040;
    public const uint SWP_NOOWNERZORDER = 0x0200;

    public const uint ULW_ALPHA = 0x2;
    public const byte AC_SRC_OVER = 0x0;
    public const byte AC_SRC_ALPHA = 0x1;
    public const uint LWA_COLORKEY = 0x1;

    public const uint MF_STRING = 0x0;
    public const uint MF_GRAYED = 0x1;
    public const uint MF_SEPARATOR = 0x800;
    public const uint MF_CHECKED = 0x8;

    public const uint NIM_ADD = 0, NIM_MODIFY = 1, NIM_DELETE = 2;
    public const uint NIF_MESSAGE = 0x1, NIF_ICON = 0x2, NIF_TIP = 0x4;
    public const uint WM_LBUTTONUP = 0x0202;
    public const uint TPM_RIGHTBUTTON = 0x2;
    public const uint TPM_BOTTOMALIGN = 0x20;
    public const uint TPM_NONOTIFY = 0x80;
    public const uint TPM_RETURNCMD = 0x100;

    public const uint MONITOR_DEFAULTTONULL = 0;
    public const uint MONITOR_DEFAULTTONEAREST = 2;
    public const uint MONITORINFOF_PRIMARY = 1;
    public const int MDT_EFFECTIVE_DPI = 0;

    public const uint SPI_GETNONCLIENTMETRICS = 0x0029;
    public const uint SPI_GETHIGHCONTRAST = 0x0042;
    public const uint HCF_HIGHCONTRASTON = 0x1;
    public const int COLOR_WINDOWTEXT = 8;

    public const byte ANTIALIASED_QUALITY = 4;
    public const int TRANSPARENT = 1;
    public const uint SRCCOPY = 0x00CC0020;

    public const uint TIME_NOSECONDS = 0x2;
    public const uint DATE_SHORTDATE = 0x1;

    public const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;

    // ---- user32 ----
    [DllImport("user32.dll", ExactSpelling = true, SetLastError = true)]
    public static extern ushort RegisterClassExW(ref WNDCLASSEXW wc);

    [DllImport("user32.dll", ExactSpelling = true, SetLastError = true, CharSet = CharSet.Unicode)]
    public static extern nint CreateWindowExW(int exStyle, string className, string? windowName, int style,
        int x, int y, int width, int height, nint parent, nint menu, nint instance, nint param);

    [DllImport("user32.dll", ExactSpelling = true)]
    public static extern nint DefWindowProcW(nint hwnd, uint msg, nint wParam, nint lParam);

    [DllImport("user32.dll", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool DestroyWindow(nint hwnd);

    [DllImport("user32.dll", ExactSpelling = true)]
    public static extern int GetMessageW(out MSG msg, nint hwnd, uint min, uint max);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool TranslateMessage(in MSG msg);

    [DllImport("user32.dll", ExactSpelling = true)]
    public static extern nint DispatchMessageW(in MSG msg);

    [DllImport("user32.dll", ExactSpelling = true)]
    public static extern void PostQuitMessage(int exitCode);

    [DllImport("user32.dll", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool PostMessageW(nint hwnd, uint msg, nint wParam, nint lParam);

    [DllImport("user32.dll", ExactSpelling = true, CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern uint RegisterWindowMessageW(string name);

    [DllImport("user32.dll", ExactSpelling = true, CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern nint FindWindowW(string? className, string? windowName);

    [DllImport("user32.dll", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool EnumWindows(delegate* unmanaged<nint, nint, int> callback, nint lParam);

    [DllImport("user32.dll", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool EnumChildWindows(nint parent, delegate* unmanaged<nint, nint, int> callback, nint lParam);

    [DllImport("user32.dll", ExactSpelling = true, SetLastError = true)]
    public static extern int GetClassNameW(nint hwnd, char* buffer, int maxCount);

    [DllImport("user32.dll", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool GetWindowRect(nint hwnd, out RECT rect);

    [DllImport("user32.dll", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool GetClientRect(nint hwnd, out RECT rect);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool ClientToScreen(nint hwnd, ref POINT pt);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool IsWindow(nint hwnd);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool IsWindowVisible(nint hwnd);

    [DllImport("user32.dll", ExactSpelling = true)]
    public static extern nint GetParent(nint hwnd);

    [DllImport("user32.dll", ExactSpelling = true)]
    public static extern uint GetWindowThreadProcessId(nint hwnd, out uint processId);

    [DllImport("user32.dll", ExactSpelling = true)]
    public static extern nint MonitorFromWindow(nint hwnd, uint flags);

    [DllImport("user32.dll", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool GetMonitorInfoW(nint monitor, ref MONITORINFO info);

    [DllImport("user32.dll", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool SetWindowPos(nint hwnd, nint insertAfter, int x, int y, int cx, int cy, uint flags);

    [DllImport("user32.dll", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool UpdateLayeredWindow(nint hwnd, nint hdcDst, POINT* pptDst, SIZE* psize,
        nint hdcSrc, POINT* pptSrc, uint crKey, BLENDFUNCTION* pblend, uint flags);

    [DllImport("user32.dll", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool SetLayeredWindowAttributes(nint hwnd, uint crKey, byte alpha, uint flags);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool InvalidateRect(nint hwnd, nint rect, [MarshalAs(UnmanagedType.Bool)] bool erase);

    [DllImport("user32.dll", ExactSpelling = true)]
    public static extern nint BeginPaint(nint hwnd, out PAINTSTRUCT ps);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool EndPaint(nint hwnd, in PAINTSTRUCT ps);

    [DllImport("user32.dll", ExactSpelling = true, SetLastError = true)]
    public static extern nuint SetTimer(nint hwnd, nuint id, uint elapseMs, nint timerProc);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool KillTimer(nint hwnd, nuint id);

    [DllImport("user32.dll", ExactSpelling = true)]
    public static extern nint GetDC(nint hwnd);

    [DllImport("user32.dll", ExactSpelling = true)]
    public static extern int ReleaseDC(nint hwnd, nint hdc);

    [DllImport("user32.dll", ExactSpelling = true)]
    public static extern nint LoadCursorW(nint instance, nint cursorName);

    [DllImport("user32.dll", ExactSpelling = true)]
    public static extern nint SetCursor(nint cursor);

    [DllImport("user32.dll", ExactSpelling = true)]
    public static extern nint CreatePopupMenu();

    [DllImport("user32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool AppendMenuW(nint menu, uint flags, nuint id, string? text);

    [DllImport("user32.dll", ExactSpelling = true)]
    public static extern int TrackPopupMenu(nint menu, uint flags, int x, int y, int reserved, nint hwnd, nint rect);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool DestroyMenu(nint menu);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool SetForegroundWindow(nint hwnd);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool GetCursorPos(out POINT pt);

    [DllImport("user32.dll", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool SystemParametersInfoForDpi(uint action, uint param, void* pvParam, uint winIni, uint dpi);

    [DllImport("user32.dll", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool SystemParametersInfoW(uint action, uint param, void* pvParam, uint winIni);

    [DllImport("user32.dll", ExactSpelling = true)]
    public static extern uint GetSysColor(int index);

    [DllImport("user32.dll", ExactSpelling = true)]
    public static extern nint LoadIconW(nint instance, nint iconName);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool DestroyIcon(nint icon);

    // ---- shell32 ----
    [DllImport("shell32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool Shell_NotifyIconW(uint message, ref NOTIFYICONDATAW data);

    [DllImport("shell32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    public static extern uint ExtractIconExW(string file, int index, nint* large, nint* small, uint count);

    // ---- shcore ----
    [DllImport("shcore.dll", ExactSpelling = true)]
    public static extern int GetDpiForMonitor(nint monitor, int dpiType, out uint dpiX, out uint dpiY);

    // ---- gdi32 ----
    [DllImport("gdi32.dll", ExactSpelling = true)]
    public static extern nint CreateCompatibleDC(nint hdc);

    [DllImport("gdi32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool DeleteDC(nint hdc);

    [DllImport("gdi32.dll", ExactSpelling = true, SetLastError = true)]
    public static extern nint CreateDIBSection(nint hdc, in BITMAPINFO bmi, uint usage, out nint bits, nint section, uint offset);

    [DllImport("gdi32.dll", ExactSpelling = true)]
    public static extern nint SelectObject(nint hdc, nint obj);

    [DllImport("gdi32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool DeleteObject(nint obj);

    [DllImport("gdi32.dll", ExactSpelling = true)]
    public static extern nint CreateFontIndirectW(in LOGFONTW lf);

    [DllImport("gdi32.dll", ExactSpelling = true)]
    public static extern uint SetTextColor(nint hdc, uint color);

    [DllImport("gdi32.dll", ExactSpelling = true)]
    public static extern int SetBkMode(nint hdc, int mode);

    [DllImport("gdi32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool TextOutW(nint hdc, int x, int y, string text, int count);

    [DllImport("gdi32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool GetTextExtentPoint32W(nint hdc, string text, int count, out SIZE size);

    [DllImport("gdi32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool GetTextMetricsW(nint hdc, out TEXTMETRICW tm);

    [DllImport("gdi32.dll", ExactSpelling = true)]
    public static extern int GetTextFaceW(nint hdc, int count, char* name);

    [DllImport("gdi32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool GdiFlush();

    [DllImport("gdi32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool BitBlt(nint dst, int x, int y, int w, int h, nint src, int sx, int sy, uint rop);

    // ---- kernel32 ----
    [DllImport("kernel32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    public static extern nint GetModuleHandleW(string? name);

    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool GetSystemTimes(out long idle, out long kernel, out long user);

    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX status);

    [DllImport("kernel32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    public static extern int GetTimeFormatEx(string? locale, uint flags, in SYSTEMTIME time, string? format, char* buffer, int size);

    [DllImport("kernel32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    public static extern int GetDateFormatEx(string? locale, uint flags, in SYSTEMTIME date, string? format, char* buffer, int size, string? calendar);

    // ---- helpers ----
    public static string GetClassName(nint hwnd)
    {
        char* buf = stackalloc char[256];
        int n = GetClassNameW(hwnd, buf, 256);
        return n > 0 ? new string(buf, 0, n) : string.Empty;
    }

    public static uint GetMonitorDpi(nint monitor)
    {
        if (monitor != 0 && GetDpiForMonitor(monitor, MDT_EFFECTIVE_DPI, out uint x, out _) == 0 && x > 0)
            return x;
        return 96;
    }

    public static int Scale(int dip, uint dpi) => (int)Math.Round(dip * dpi / 96.0);

    public static uint Rgb(byte r, byte g, byte b) => (uint)(r | (g << 8) | (b << 16)); // COLORREF
}

using System.Globalization;
using System.Runtime.InteropServices;
using TaskbarMonitor.Sensors;

namespace TaskbarMonitor.Taskbar;

internal enum RenderMode
{
    /// <summary>Per-pixel alpha via UpdateLayeredWindow: antialiased text over the real taskbar material.</summary>
    PerPixelAlpha,
    /// <summary>Fallback if UpdateLayeredWindow is refused for the child window: colour-key transparency.</summary>
    ColorKey,
}

/// <summary>
/// Draws the two-line readout into a 32-bpp DIB using plain GDI (no extra dependencies).
///
/// Technique: text is drawn white-on-black with grayscale antialiasing; the resulting coverage becomes
/// the alpha channel and is multiplied by the theme text colour (premultiplied BGRA). Dimmed text
/// (stale / unavailable values) is drawn in gray, which simply yields a lower alpha.
///
/// Layout (fixed width so the widget does not jitter as numbers change):
///     CPU   12%  45°C    GPU   8%  52°C
///     RAM   45% 14.2G    VRAM 16%  1.3G
/// </summary>
internal sealed unsafe class WidgetRenderer : IDisposable
{
    private const byte FullCoverage = 0xFF, DimCoverage = 0x78;

    // Temperature alerts: the value turns red at or above "hot" and returns to normal below hot - 3 °C
    // (hysteresis, so a reading hovering at the limit doesn't flicker).
    //   CPU 85 °C: Ryzen 7 5700X Tjmax is 90 °C.   GPU 80 °C: RTX 3070 Ti starts boost-throttling around 83 °C.
    private const double CpuHotC = 85, GpuHotC = 80, HotHysteresisC = 3;
    private bool _cpuHot, _gpuHot;

    // Alert text colours (Windows 11 "critical" palette): light red on the dark taskbar, dark red on the light one.
    private static readonly uint AlertOnDark = Native.Rgb(0xFF, 0x63, 0x63);
    private static readonly uint AlertOnLight = Native.Rgb(0xC4, 0x2B, 0x1C);
    private static readonly string Degree = "°C";
    public static readonly uint ColorKeyRef = Native.Rgb(1, 1, 1);
    public static readonly uint ColorKeyAltRef = Native.Rgb(2, 2, 2);

    private nint _dc, _bitmap, _oldBitmap, _font, _oldFont;
    private uint* _bits;
    private uint _dpi;
    private int _lineH;
    private int _labelWA, _labelWB, _pctW, _absW, _cellGap, _groupGap, _pad;
    private int _sepGap, _sepW; // vertical divider at the right edge, separating the readout from the clock
    private const byte SeparatorCoverage = 0xA0; // ≈63 % of the text colour: visible but quieter than the text

    public int Width { get; private set; }
    public int Height { get; private set; }
    public nint Dc => _dc;
    public string FontFace { get; private set; } = "";

    /// <summary>Forces font/bitmap re-creation on the next <see cref="Configure"/> (e.g. after a system font change).</summary>
    public void Invalidate() => _dpi = 0;

    /// <summary>(Re)creates font and bitmap for the given DPI. Cheap; call when DPI changes.</summary>
    public void Configure(uint dpi)
    {
        if (_dc != 0 && dpi == _dpi) return;
        ReleaseResources();
        _dpi = dpi;

        _dc = Native.CreateCompatibleDC(0);
        if (_dc == 0) throw new InvalidOperationException("CreateCompatibleDC failed");

        _font = CreateTaskbarFont(dpi, out string face);
        FontFace = face;
        _oldFont = Native.SelectObject(_dc, _font);
        Native.SetBkMode(_dc, Native.TRANSPARENT);

        Native.GetTextMetricsW(_dc, out var tm);
        _lineH = tm.TmHeight;

        _labelWA = Math.Max(Measure("CPU"), Measure("RAM"));
        _labelWB = Math.Max(Measure("GPU"), Measure("VRAM"));
        _pctW = Max(Measure("100%?"), Measure("N/A"));
        _absW = Max(Measure("100" + Degree + "?"), Measure("99.9G?"), Measure("N/A"));
        _cellGap = Native.Scale(2, dpi);   // tightened on request (was 5)
        _groupGap = Native.Scale(8, dpi);  // tightened on request (was 12)
        _pad = Native.Scale(4, dpi);

        _sepGap = Native.Scale(3, dpi);
        _sepW = Math.Max(1, (int)(dpi / 96));   // 1 px at 100-150 %, 2 px at 200 %: stays crisp
        Width = _pad + _labelWA + _cellGap + _pctW + _cellGap + _absW + _groupGap
              + _labelWB + _cellGap + _pctW + _cellGap + _absW + _pad + _sepGap + _sepW;
        Height = 2 * _lineH;

        var bmi = new BITMAPINFO
        {
            Header = new BITMAPINFOHEADER
            {
                BiSize = (uint)sizeof(BITMAPINFOHEADER),
                BiWidth = Width,
                BiHeight = -Height, // top-down
                BiPlanes = 1,
                BiBitCount = 32,
                BiCompression = 0, // BI_RGB
            },
        };
        _bitmap = Native.CreateDIBSection(_dc, bmi, 0, out nint bits, 0, 0);
        if (_bitmap == 0) throw new InvalidOperationException($"CreateDIBSection failed ({Marshal.GetLastPInvokeError()})");
        _bits = (uint*)bits;
        _oldBitmap = Native.SelectObject(_dc, _bitmap);

        Log.Info($"Renderer configured: dpi={dpi} font='{face}' size={Width}x{Height}");
    }

    /// <summary>
    /// Estimated width reserved for the Windows 11 secondary-taskbar clock, measured from the user's actual
    /// short time/date formats. HEURISTIC: Explorer does not expose the clock bounds on secondary taskbars.
    /// Constants approximate Windows 11 padding (≈12 DIP each side of the text plus ≈8 DIP for the
    /// show-desktop strip), never less than the 88 DIP TrafficMonitor uses empirically.
    /// Calibrated on 2026-12-11 against a 3840x2160 @150% secondary taskbar (Windows build 26300): with
    /// 12+12+12 the widget's text sat ≈35 px left of the clock text; 12+12+8 plus a 2 DIP gap brings that
    /// to ≈20 px while staying clear of the clock button.
    /// </summary>
    public int EstimateClockReservePx(bool showSeconds)
    {
        var st = new SYSTEMTIME { Year = 2000, Month = 12, Day = 28, DayOfWeek = 4, Hour = 22, Minute = 58, Second = 58 };
        char* buf = stackalloc char[128];

        int n = Native.GetTimeFormatEx(null, showSeconds ? 0 : Native.TIME_NOSECONDS, st, null, buf, 128);
        string time = n > 1 ? new string(buf, 0, n - 1) : "22:58";
        n = Native.GetDateFormatEx(null, Native.DATE_SHORTDATE, st, null, buf, 128, null);
        string date = n > 1 ? new string(buf, 0, n - 1) : "2000-12-28";

        int text = Math.Max(Measure(time), Measure(date));
        return Math.Max(text + Native.Scale(24 + 8, _dpi), Native.Scale(88, _dpi));
    }

    public void Render(Snapshot s, ThemeInfo theme, RenderMode mode)
    {
        int pixels = Width * Height;
        new Span<uint>(_bits, pixels).Clear();

        int y0 = 0, y1 = _lineH;
        int x = _pad;
        _cpuHot = IsHot(s.CpuTemp, CpuHotC, _cpuHot);
        _gpuHot = IsHot(s.GpuTemp, GpuHotC, _gpuHot);
        DrawGroup(ref x, y0, y1, _labelWA, "CPU", "RAM",
            Percent(s.CpuLoad), Temperature(s.CpuTemp) with { Alert = _cpuHot }, MemoryPercent(s.Ram), Gigabytes(s.Ram));
        x += _groupGap;
        DrawGroup(ref x, y0, y1, _labelWB, "GPU", "VRAM",
            Percent(s.GpuLoad), Temperature(s.GpuTemp) with { Alert = _gpuHot }, MemoryPercent(s.Vram), Gigabytes(s.Vram));

        Native.GdiFlush();
        DrawSeparator();
        // High contrast: keep the user's chosen colours; never substitute red.
        uint alert = theme.HighContrast ? theme.TextColor : theme.LightTaskbar ? AlertOnLight : AlertOnDark;
        Compose(theme.TextColor, alert, mode, pixels);
    }

    private void DrawGroup(ref int x, int y0, int y1, int labelW, string label0, string label1,
        Cell pct0, Cell abs0, Cell pct1, Cell abs1)
    {
        DrawLeft(label0, x, y0, FullCoverage);
        DrawLeft(label1, x, y1, FullCoverage);
        x += labelW + _cellGap;
        DrawRight(pct0, x + _pctW, y0);
        DrawRight(pct1, x + _pctW, y1);
        x += _pctW + _cellGap;
        DrawRight(abs0, x + _absW, y0);
        DrawRight(abs1, x + _absW, y1);
        x += _absW;
    }

    /// <summary>Divider line at the right edge, 60 % of the widget height, vertically centred.</summary>
    private void DrawSeparator()
    {
        uint gray = (uint)SeparatorCoverage * 0x010101u; // R = G = B = coverage, read as normal text by Compose
        int h = Height * 3 / 5, top = (Height - h) / 2;
        for (int y = top; y < top + h; y++)
            for (int x = Width - _sepW; x < Width; x++)
                _bits[y * Width + x] = gray;
    }

    private void DrawLeft(string text, int x, int y, byte coverage)
    {
        Native.SetTextColor(_dc, Native.Rgb(coverage, coverage, coverage));
        Native.TextOutW(_dc, x, y, text, text.Length);
    }

    /// <summary>
    /// Alert text is drawn in pure red (R = coverage, G = B = 0) instead of gray, which marks those pixels
    /// so <see cref="Compose"/> can colour them with the alert colour instead of the normal text colour.
    /// </summary>
    private void DrawRight(Cell cell, int right, int y)
    {
        byte c = cell.Dim ? DimCoverage : FullCoverage;
        Native.SetTextColor(_dc, cell.Alert ? Native.Rgb(c, 0, 0) : Native.Rgb(c, c, c));
        Native.TextOutW(_dc, right - Measure(cell.Text), y, cell.Text, cell.Text.Length);
    }

    private void Compose(uint colorRef, uint alertRef, RenderMode mode, int pixels)
    {
        uint r = colorRef & 0xFF, g = (colorRef >> 8) & 0xFF, b = (colorRef >> 16) & 0xFF;
        uint ar = alertRef & 0xFF, ag = (alertRef >> 8) & 0xFF, ab = (alertRef >> 16) & 0xFF;
        uint* p = _bits;

        if (mode == RenderMode.PerPixelAlpha)
        {
            for (int i = 0; i < pixels; i++)
            {
                uint px = p[i];
                uint red = (px >> 16) & 0xFF, green = (px >> 8) & 0xFF;
                bool isAlert = green == 0 && red != 0;   // drawn in pure red by DrawRight
                uint a = isAlert ? red : green;          // grayscale coverage
                if (a == 0)
                {
                    // alpha 1 (not 0) on the background keeps the whole rectangle hit-testable for the menu
                    p[i] = 0x01000000u;
                    continue;
                }
                uint cr = isAlert ? ar : r, cg = isAlert ? ag : g, cb = isAlert ? ab : b;
                p[i] = (a << 24) | ((cr * a / 255) << 16) | ((cg * a / 255) << 8) | (cb * a / 255);
            }
        }
        else
        {
            uint key = KeyFor(colorRef);
            uint keyPx = ((key & 0xFF) << 16) | (key & 0xFF00) | ((key >> 16) & 0xFF);
            uint textPx = (r << 16) | (g << 8) | b;
            uint alertPx = (ar << 16) | (ag << 8) | ab;
            for (int i = 0; i < pixels; i++)
            {
                uint red = (p[i] >> 16) & 0xFF, green = (p[i] >> 8) & 0xFF;
                p[i] = green >= 0x70 ? textPx : (green == 0 && red >= 0x70) ? alertPx : keyPx;
            }
        }
    }

    private static bool IsHot(in Reading r, double hotC, bool wasHot)
    {
        if (ReadingPolicy.Classify(r) == Freshness.Unavailable) return false;
        return wasHot ? r.Value >= hotC - HotHysteresisC : r.Value >= hotC;
    }

    public static uint KeyFor(uint textColorRef) => textColorRef == ColorKeyRef ? ColorKeyAltRef : ColorKeyRef;

    // ---- formatting ----

    private readonly record struct Cell(string Text, bool Dim, bool Alert = false);

    private static Cell Format(in Reading r, Func<Reading, string> format)
    {
        return ReadingPolicy.Classify(r) switch
        {
            Freshness.Fresh => new Cell(format(r), false),
            Freshness.Stale => new Cell(format(r) + "?", true),
            _ => new Cell("N/A", true),
        };
    }

    private static Cell Percent(in Reading r) =>
        Format(r, x => x.Value.ToString("0", CultureInfo.InvariantCulture) + "%");

    private static Cell Temperature(in Reading r) =>
        Format(r, x => x.Value.ToString("0", CultureInfo.InvariantCulture) + Degree);

    private static Cell MemoryPercent(in Reading r) =>
        Format(r, x => x.Total > 0 ? (100.0 * x.Value / x.Total).ToString("0", CultureInfo.InvariantCulture) + "%" : "N/A");

    private static Cell Gigabytes(in Reading r) =>
        Format(r, x =>
        {
            double gib = x.Value / (1024.0 * 1024 * 1024);
            return gib.ToString(gib >= 99.95 ? "0" : "0.0", CultureInfo.InvariantCulture) + "G";
        });

    // ---- GDI helpers ----

    private int Measure(string s) => Native.GetTextExtentPoint32W(_dc, s, s.Length, out var sz) ? sz.Cx : 0;

    private static int Max(params int[] values) => values.Max();

    /// <summary>
    /// The taskbar clock uses the system message font family; on Windows 11 that is rendered with
    /// "Segoe UI Variable". Prefer it when installed, otherwise use the system message font as-is.
    /// </summary>
    private static nint CreateTaskbarFont(uint dpi, out string face)
    {
        var ncm = new NONCLIENTMETRICSW { CbSize = (uint)sizeof(NONCLIENTMETRICSW) };
        LOGFONTW lf;
        if (Native.SystemParametersInfoForDpi(Native.SPI_GETNONCLIENTMETRICS, ncm.CbSize, &ncm, 0, dpi))
            lf = ncm.LfMessageFont;
        else
        {
            lf = default;
            lf.LfHeight = -Native.Scale(12, dpi);
            lf.LfWeight = 400;
            lf.FaceName = "Segoe UI";
        }
        lf.LfQuality = Native.ANTIALIASED_QUALITY; // grayscale AA: coverage maps cleanly to alpha

        string systemFace = lf.FaceName;
        var preferred = lf;
        preferred.FaceName = "Segoe UI Variable Text";
        nint font = Native.CreateFontIndirectW(preferred);
        if (font != 0 && ActualFace(font) == "Segoe UI Variable Text")
        {
            face = "Segoe UI Variable Text";
            return font;
        }
        if (font != 0) Native.DeleteObject(font);

        face = systemFace;
        return Native.CreateFontIndirectW(lf);
    }

    private static string ActualFace(nint font)
    {
        nint dc = Native.CreateCompatibleDC(0);
        try
        {
            nint old = Native.SelectObject(dc, font);
            char* buf = stackalloc char[64];
            int n = Native.GetTextFaceW(dc, 64, buf);
            Native.SelectObject(dc, old);
            return n > 1 ? new string(buf, 0, n - 1) : "";
        }
        finally { Native.DeleteDC(dc); }
    }

    private void ReleaseResources()
    {
        if (_dc != 0)
        {
            if (_oldBitmap != 0) Native.SelectObject(_dc, _oldBitmap);
            if (_oldFont != 0) Native.SelectObject(_dc, _oldFont);
            Native.DeleteDC(_dc);
        }
        if (_bitmap != 0) Native.DeleteObject(_bitmap);
        if (_font != 0) Native.DeleteObject(_font);
        _dc = _bitmap = _oldBitmap = _font = _oldFont = 0;
        _bits = null;
    }

    public void Dispose() => ReleaseResources();
}

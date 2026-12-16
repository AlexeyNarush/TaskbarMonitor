using Microsoft.Win32;

namespace TaskbarMonitor.Taskbar;

/// <summary>Colours and font that approximate the Windows 11 taskbar clock.</summary>
internal readonly record struct ThemeInfo(uint TextColor, bool HighContrast, bool LightTaskbar, bool ShowSeconds)
{
    /// <summary>
    /// Reads the current taskbar appearance.
    /// UNDOCUMENTED (registry, stable since Windows 10 1903 but not a contract):
    ///   HKCU\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize\SystemUsesLightTheme (0 = dark taskbar)
    ///   HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced\ShowSecondsInSystemClock
    /// High contrast uses the documented SPI_GETHIGHCONTRAST / GetSysColor.
    /// </summary>
    public static unsafe ThemeInfo Read()
    {
        bool showSeconds = ReadDword(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "ShowSecondsInSystemClock", 0) != 0;

        var hc = new HIGHCONTRASTW { CbSize = (uint)sizeof(HIGHCONTRASTW) };
        if (Native.SystemParametersInfoW(Native.SPI_GETHIGHCONTRAST, hc.CbSize, &hc, 0) &&
            (hc.DwFlags & Native.HCF_HIGHCONTRASTON) != 0)
        {
            return new ThemeInfo(Native.GetSysColor(Native.COLOR_WINDOWTEXT), true, false, showSeconds);
        }

        bool light = ReadDword(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "SystemUsesLightTheme", 0) != 0;
        // Windows 11 taskbar text: near-black on the light taskbar, white on the dark/accent taskbar.
        uint text = light ? Native.Rgb(0x1A, 0x1A, 0x1A) : Native.Rgb(0xFF, 0xFF, 0xFF);
        return new ThemeInfo(text, false, light, showSeconds);
    }

    private static int ReadDword(string subKey, string name, int fallback)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(subKey, writable: false);
            return key?.GetValue(name) is int v ? v : fallback;
        }
        catch
        {
            return fallback;
        }
    }
}

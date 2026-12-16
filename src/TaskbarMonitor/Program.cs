using System.Globalization;
using System.Runtime.InteropServices;

// Load native DLLs referenced by [DllImport] only from System32 (mitigates DLL planting).
[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]

namespace TaskbarMonitor;

internal static class Program
{
    /// <summary>
    /// Usage:
    ///   TaskbarMonitor.exe                     run
    ///   TaskbarMonitor.exe --mock              run with synthetic data (milestone 2/3 testing)
    ///   TaskbarMonitor.exe --diag              also log the taskbar window tree on every attach
    ///   TaskbarMonitor.exe --clock-reserve=N   reserve N DIPs for the clock instead of estimating
    ///   TaskbarMonitor.exe --exit              ask a running instance to exit
    ///   TaskbarMonitor.exe --autostart=on|off  add/remove the per-user (HKCU\...\Run) startup entry
    /// </summary>
    private static int Main(string[] args)
    {
        bool mock = false, diag = false, exit = false;
        int? clockReserve = null;
        string? autostart = null;

        foreach (var a in args)
        {
            if (a == "--mock") mock = true;
            else if (a == "--diag") diag = true;
            else if (a == "--exit") exit = true;
            else if (a.StartsWith("--clock-reserve=", StringComparison.Ordinal) &&
                     int.TryParse(a.AsSpan("--clock-reserve=".Length), NumberStyles.None, CultureInfo.InvariantCulture, out int n) &&
                     n is >= 0 and <= 600)
                clockReserve = n;
            else if (a.StartsWith("--autostart=", StringComparison.Ordinal)) autostart = a["--autostart=".Length..];
            else { Log.Warn($"Unknown argument ignored: {a}"); }
        }

        if (exit) return SignalExit();
        if (autostart is not null) return SetAutostart(autostart, mock, diag, clockReserve);

        using var mutex = new Mutex(initiallyOwned: true, @"Local\TaskbarMonitor.Main", out bool createdNew);
        if (!createdNew)
        {
            Log.Info("Another instance is already running; exiting");
            return 0;
        }

        Log.Verbose = diag;
        Log.Info($"Starting {Environment.ProcessPath} pid={Environment.ProcessId} mock={mock} diag={diag} clockReserve={clockReserve?.ToString(CultureInfo.InvariantCulture) ?? "auto"} os={Environment.OSVersion.Version}");

        try
        {
            using var app = new App(new Options(mock, diag, clockReserve));
            return app.Run();
        }
        catch (Exception ex)
        {
            Log.Error("Fatal: " + ex);
            return 1;
        }
        finally
        {
            Log.Flush();
        }
    }

    private static int SignalExit()
    {
        nint host = Native.FindWindowW(App.HostClassName, null);
        if (host == 0) return 0;
        Native.PostMessageW(host, Native.WM_CLOSE, 0, 0);
        return 0;
    }

    private static int SetAutostart(string mode, bool mock, bool diag, int? clockReserve)
    {
        if (mode is not ("on" or "off")) return 2;
        var args = new List<string>();
        if (mock) args.Add("--mock");
        if (diag) args.Add("--diag");
        if (clockReserve is int r) args.Add($"--clock-reserve={r.ToString(CultureInfo.InvariantCulture)}");
        return Autostart.Set(mode == "on", string.Join(' ', args)) ? 0 : 1;
    }
}

using System.Runtime.InteropServices;

namespace TaskbarMonitor.Sensors;

/// <summary>
/// CPU utilisation from GetSystemTimes deltas and physical memory from GlobalMemoryStatusEx.
/// Both are documented kernel32 APIs that need no privileges.
/// Note: this is time-based utilisation (like Resource Monitor / "% Processor Time"). Task Manager's
/// default CPU figure uses "% Processor Utility", which is frequency-scaled and can read higher.
/// </summary>
internal sealed class NativeCpuMemorySensor
{
    private long _lastIdle, _lastKernel, _lastUser;
    private bool _primed;

    public Reading ReadCpuLoad()
    {
        if (!Native.GetSystemTimes(out long idle, out long kernel, out long user))
            return Reading.Fail($"GetSystemTimes failed ({Marshal.GetLastPInvokeError()})");

        long dIdle = idle - _lastIdle;
        long dTotal = (kernel - _lastKernel) + (user - _lastUser); // kernel time includes idle time
        _lastIdle = idle; _lastKernel = kernel; _lastUser = user;

        if (!_primed) { _primed = true; return Reading.Fail("warming up"); }
        if (dTotal <= 0) return Reading.Fail("no CPU time elapsed");

        double load = 100.0 * (dTotal - dIdle) / dTotal;
        return Reading.Ok(Math.Clamp(load, 0, 100));
    }

    public static Reading ReadMemory()
    {
        var ms = new MEMORYSTATUSEX { DwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
        if (!Native.GlobalMemoryStatusEx(ref ms))
            return Reading.Fail($"GlobalMemoryStatusEx failed ({Marshal.GetLastPInvokeError()})");
        double total = ms.UllTotalPhys;
        double used = ms.UllTotalPhys - ms.UllAvailPhys;
        return Reading.Ok(used, total);
    }
}

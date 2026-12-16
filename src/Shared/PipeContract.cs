// Shared between TaskbarMonitor (unprivileged pipe server, reader) and
// TaskbarMonitor.CpuTempHelper (elevated pipe client, writer).
//
// Direction is deliberately one-way: the elevated helper only ever WRITES to the pipe and never reads,
// so the unprivileged side has no channel to send commands into the elevated process.
using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;

namespace TaskbarMonitor.Shared;

internal static class PipeContract
{
    public const string MainExeName = "TaskbarMonitor.exe";
    public const string HelperExeName = "TaskbarMonitor.CpuTempHelper.exe";

    // Install layout (see scripts/install.ps1). The main app is a single-file exe and the helper is a
    // self-contained folder with its own runtime, so they live in separate folders:
    //   <root>\TaskbarMonitor.exe
    //   <root>\CpuTempHelper\TaskbarMonitor.CpuTempHelper.exe
    public const string HelperFolder = "CpuTempHelper";

    public static string ExpectedHelperPath(string mainBaseDir) => Path.Combine(mainBaseDir, HelperFolder, HelperExeName);

    public static string ExpectedMainPath(string helperBaseDir) =>
        Path.GetFullPath(Path.Combine(helperBaseDir, "..", MainExeName));
    public const int MaxLineBytes = 64;
    public const double MinCelsius = -40, MaxCelsius = 150;

    /// <summary>Per-user pipe name. The elevated helper runs under the same user SID, so both sides agree.</summary>
    public static string PipeName()
    {
        using var id = WindowsIdentity.GetCurrent();
        return "TaskbarMonitor.CpuTemp." + (id.User?.Value ?? "unknown");
    }

    // Protocol: ASCII lines terminated by '\n', each at most MaxLineBytes.
    //   "T <celsius>"   e.g. "T 45.3"  - CPU temperature in degrees Celsius (invariant culture)
    //   "S <status>"    e.g. "S no_sensor" - helper status when no temperature is available
    public static byte[] FormatTemperature(double celsius) =>
        Encoding.ASCII.GetBytes("T " + celsius.ToString("0.0", CultureInfo.InvariantCulture) + "\n");

    public static byte[] FormatStatus(string status)
    {
        var sb = new StringBuilder("S ");
        foreach (char c in status)
            if (sb.Length < MaxLineBytes - 2 && (char.IsAsciiLetterOrDigit(c) || c == '_')) sb.Append(c);
        return Encoding.ASCII.GetBytes(sb.Append('\n').ToString());
    }

    public static bool TryParse(ReadOnlySpan<byte> line, out double celsius, out string? status)
    {
        celsius = double.NaN;
        status = null;
        if (line.Length < 3 || line.Length > MaxLineBytes || line[1] != (byte)' ') return false;
        foreach (byte b in line) if (b < 0x20 || b > 0x7E) return false;

        var payload = Encoding.ASCII.GetString(line[2..]);
        switch ((char)line[0])
        {
            case 'T':
                return double.TryParse(payload, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
                           CultureInfo.InvariantCulture, out celsius)
                       && double.IsFinite(celsius) && celsius >= MinCelsius && celsius <= MaxCelsius;
            case 'S':
                status = payload;
                return true;
            default:
                return false;
        }
    }

    /// <summary>Full image path of a process, using only PROCESS_QUERY_LIMITED_INFORMATION.</summary>
    public static unsafe string? GetProcessImagePath(uint pid)
    {
        nint h = OpenProcess(0x1000 /* PROCESS_QUERY_LIMITED_INFORMATION */, false, pid);
        if (h == 0) return null;
        try
        {
            char* buf = stackalloc char[1024];
            uint size = 1024;
            return QueryFullProcessImageNameW(h, 0, buf, ref size) ? new string(buf, 0, (int)size) : null;
        }
        finally { CloseHandle(h); }
    }

    public static bool PathEquals(string? a, string? b) =>
        a is not null && b is not null &&
        string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);

    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    private static extern nint OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, uint pid);

    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern unsafe bool QueryFullProcessImageNameW(nint process, uint flags, char* buffer, ref uint size);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(nint h);

    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool GetNamedPipeClientProcessId(SafeHandle pipe, out uint clientProcessId);

    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool GetNamedPipeServerProcessId(SafeHandle pipe, out uint serverProcessId);
}

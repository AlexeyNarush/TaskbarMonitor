using System.IO.Pipes;
using LibreHardwareMonitor.Hardware;
using Microsoft.Win32;
using TaskbarMonitor.Shared;

namespace TaskbarMonitor.CpuTempHelper;

/// <summary>
/// Elevated, single-purpose helper: reads the CPU temperature with LibreHardwareMonitorLib (PawnIO backend)
/// and writes it, once per second, to the unprivileged TaskbarMonitor process over a local named pipe.
///
/// Attack-surface rules:
///  * Only the CPU hardware group is enabled (no motherboard/SuperIO, storage, controllers, fan control).
///  * Read-only: sensors are read; no LHM "Control" or write API is used.
///  * Write-only pipe client: never reads from the pipe, so it accepts no input of any kind.
///  * Sends data only if the pipe server is TaskbarMonitor.exe from the parent install folder.
///  * No network, no downloads, no driver installation (PawnIO must be installed by the user).
///  * Logs only to its own install folder (intended: admin-writable Program Files), never to a
///    user-writable path, to avoid symlink/redirect tricks against an elevated writer.
/// </summary>
internal static class Program
{
    private static readonly string[] PreferredSensors =
    {
        "Core (Tctl/Tdie)", // AMD Zen (Ryzen 7 5700X reports this)
        "Core (Tdie)",
        "Core (Tctl)",
        "CPU Package",      // Intel
        "Core Max",
        "Core Average",
    };

    private static readonly string LogPath = Path.Combine(AppContext.BaseDirectory, "logs", "cpu-temp-helper.log");

    private static int Main(string[] args)
    {
        if (args.Length == 1 && args[0] == "--selftest") return SelfTest();

        using var mutex = new Mutex(true, @"Local\TaskbarMonitor.CpuTempHelper", out bool createdNew);
        if (!createdNew) return 0;

        if (!Environment.IsPrivilegedProcess)
        {
            Log("Not elevated; PawnIO requires administrator rights. Exiting.");
            return 2;
        }

        string expectedServer = PipeContract.ExpectedMainPath(AppContext.BaseDirectory);
        string pipeName = PipeContract.PipeName();
        Log($"Starting. pipe={pipeName} expectedServer={expectedServer} pawnioService={PawnIoServicePresent()}");

        var computer = new Computer { IsCpuEnabled = true };
        try { computer.Open(); }
        catch (Exception ex) { Log("Computer.Open failed: " + ex.Message); }
        AppDomain.CurrentDomain.ProcessExit += (_, _) => { try { computer.Close(); } catch { } };

        while (true)
        {
            try
            {
                using var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.Out, PipeOptions.None);
                pipe.Connect(5_000);

                if (!PipeContract.GetNamedPipeServerProcessId(pipe.SafePipeHandle, out uint pid) ||
                    !PipeContract.PathEquals(PipeContract.GetProcessImagePath(pid), expectedServer))
                {
                    Log($"Pipe server pid {pid} is not {expectedServer}; not sending data.");
                    Thread.Sleep(10_000);
                    continue;
                }

                Log("Connected to TaskbarMonitor.");
                while (pipe.IsConnected)
                {
                    byte[] line = ReadTemperatureLine(computer);
                    pipe.Write(line, 0, line.Length);
                    pipe.Flush();
                    Thread.Sleep(1_000);
                }
            }
            catch (TimeoutException) { /* main app not running yet */ }
            catch (IOException) { Log("Pipe closed."); }
            catch (Exception ex) { Log("Unexpected: " + ex.Message); }

            Thread.Sleep(3_000);
        }
    }

    /// <summary>
    /// Build-time check (scripts/build.ps1 runs it unelevated): opens LHM with the CPU group only, reads
    /// the sensors once, and records which third-party assemblies were actually loaded. Proves the helper
    /// works without the excluded packages. Without elevation/PawnIO the temperature itself may be absent.
    /// Exit code 0 = LHM opened and updated without errors.
    /// </summary>
    private static int SelfTest()
    {
        try
        {
            var computer = new Computer { IsCpuEnabled = true };
            computer.Open();
            int cpus = 0, temps = 0;
            foreach (var hw in computer.Hardware)
            {
                if (hw.HardwareType != HardwareType.Cpu) continue;
                cpus++;
                hw.Update();
                foreach (var s in hw.Sensors)
                    if (s.SensorType == SensorType.Temperature) temps++;
            }
            computer.Close();

            var loaded = AppDomain.CurrentDomain.GetAssemblies()
                .Select(a => a.GetName().Name ?? "")
                .Where(n => !n.StartsWith("System", StringComparison.Ordinal) && !n.StartsWith("Microsoft", StringComparison.Ordinal) &&
                            n is not ("netstandard" or "mscorlib"))
                .OrderBy(n => n);
            Log($"SELFTEST OK: cpuHardware={cpus} temperatureSensors={temps} elevated={Environment.IsPrivilegedProcess} " +
                $"pawnio={PawnIoServicePresent()} thirdPartyAssembliesLoaded=[{string.Join(", ", loaded)}]");
            return 0;
        }
        catch (Exception ex)
        {
            Log("SELFTEST FAILED: " + ex);
            return 3;
        }
    }

    private static byte[] ReadTemperatureLine(Computer computer)
    {
        try
        {
            ISensor? best = null;
            int bestRank = int.MaxValue;

            foreach (var hw in computer.Hardware)
            {
                if (hw.HardwareType != HardwareType.Cpu) continue;
                hw.Update();
                foreach (var s in hw.Sensors)
                {
                    if (s.SensorType != SensorType.Temperature || s.Value is null) continue;
                    int rank = Array.IndexOf(PreferredSensors, s.Name);
                    if (rank < 0) rank = PreferredSensors.Length; // any other CPU temperature, as last resort
                    if (rank < bestRank) { best = s; bestRank = rank; }
                }
            }

            if (best?.Value is float v && float.IsFinite(v) && v >= PipeContract.MinCelsius && v <= PipeContract.MaxCelsius)
                return PipeContract.FormatTemperature(v);

            return PipeContract.FormatStatus(PawnIoServicePresent() ? "no_sensor" : "pawnio_not_installed");
        }
        catch (Exception ex)
        {
            Log("Sensor read failed: " + ex.Message);
            return PipeContract.FormatStatus("read_error");
        }
    }

    /// <summary>Detects an installed PawnIO driver service (read-only registry check; nothing is installed).</summary>
    private static bool PawnIoServicePresent()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\PawnIO", writable: false);
            return key is not null;
        }
        catch { return false; }
    }

    private static string? _lastLog;

    private static void Log(string message)
    {
        if (message == _lastLog) return;
        _lastLog = message;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(LogPath)!);
            var fi = new FileInfo(LogPath);
            if (fi.Exists && fi.Length > 256 * 1024) File.Delete(LogPath);
            File.AppendAllText(LogPath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {message}{Environment.NewLine}");
        }
        catch { /* never fail because of logging */ }
    }
}

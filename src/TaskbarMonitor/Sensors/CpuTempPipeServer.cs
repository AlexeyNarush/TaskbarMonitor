using System.IO.Pipes;
using TaskbarMonitor.Shared;

namespace TaskbarMonitor.Sensors;

/// <summary>
/// Receives CPU temperature from the optional elevated helper process.
///
/// This (unprivileged) process owns the pipe as server so the pipe's DACL is "current user only"
/// (PipeOptions.CurrentUserOnly) and the elevated helper connects as a write-only client.
/// The connecting process must be CpuTempHelper\TaskbarMonitor.CpuTempHelper.exe under this app's folder;
/// other clients are dropped. Input is parsed strictly (bounded line length, numeric range check).
/// </summary>
internal sealed class CpuTempPipeServer
{
    private readonly string _expectedClientPath = PipeContract.ExpectedHelperPath(AppContext.BaseDirectory);

    private readonly object _gate = new();
    private Reading _latest = Reading.Fail("helper not running");
    private volatile string _source = "helper not connected";

    // Reading is a multi-field struct, so guard it to avoid torn reads across threads.
    public Reading Latest { get { lock (_gate) return _latest; } private set { lock (_gate) _latest = value; } }
    public string Source => _source;

    public void Start()
    {
        var t = new Thread(Run) { IsBackground = true, Name = "CpuTempPipe", Priority = ThreadPriority.BelowNormal };
        t.Start();
    }

    private void Run()
    {
        string pipeName = PipeContract.PipeName();
        while (true)
        {
            try
            {
                using var server = new NamedPipeServerStream(pipeName, PipeDirection.In, 1,
                    PipeTransmissionMode.Byte, PipeOptions.CurrentUserOnly);
                server.WaitForConnection();

                if (!VerifyClient(server)) { Thread.Sleep(2_000); continue; }

                _source = "LibreHardwareMonitor helper";
                Log.Change("CpuTempPipe", "helper connected");
                ReadLoop(server);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                // UnauthorizedAccess/IOException here usually means another process already owns the pipe name.
                Log.Change("CpuTempPipe", "pipe error: " + ex.Message, warn: true);
                Thread.Sleep(5_000);
            }
            catch (Exception ex)
            {
                Log.Error("CpuTempPipe unexpected: " + ex);
                Thread.Sleep(5_000);
            }

            _source = "helper not connected";
            if (!Latest.HasValue) Latest = Reading.Fail("helper not running"); // keep last value; it ages to stale/expired
            Log.Change("CpuTempPipe", "helper disconnected");
        }
    }

    private bool VerifyClient(NamedPipeServerStream server)
    {
        if (!PipeContract.GetNamedPipeClientProcessId(server.SafePipeHandle, out uint pid))
        {
            Log.Warn("CpuTempPipe: cannot identify client process; dropping");
            return false;
        }
        string? path = PipeContract.GetProcessImagePath(pid);
        if (!PipeContract.PathEquals(path, _expectedClientPath))
        {
            Log.Warn($"CpuTempPipe: rejected client pid {pid} ({path ?? "unknown path"}); expected {_expectedClientPath}");
            return false;
        }
        return true;
    }

    private void ReadLoop(NamedPipeServerStream server)
    {
        Span<byte> line = stackalloc byte[PipeContract.MaxLineBytes];
        byte[] chunk = new byte[256];
        int len = 0;
        bool discarding = false;

        while (server.IsConnected)
        {
            int n = server.Read(chunk, 0, chunk.Length);
            if (n <= 0) return; // client closed

            for (int i = 0; i < n; i++)
            {
                byte b = chunk[i];
                if (b == (byte)'\n')
                {
                    if (!discarding) Handle(line[..len]);
                    len = 0;
                    discarding = false;
                }
                else if (discarding) { }
                else if (len < line.Length) line[len++] = b;
                else { discarding = true; Log.Change("CpuTempPipe", "oversized line dropped", warn: true); }
            }
        }
    }

    private void Handle(ReadOnlySpan<byte> line)
    {
        if (!PipeContract.TryParse(line, out double celsius, out string? status))
        {
            Log.Change("CpuTempPipe", "malformed line dropped", warn: true);
            return;
        }
        if (status is null)
            Latest = Reading.Ok(celsius);
        else
        {
            Latest = Reading.Fail("helper: " + status);
            Log.Change("CpuTempHelperStatus", status);
        }
    }
}

using System.Collections.Concurrent;

namespace TaskbarMonitor;

/// <summary>
/// Tiny local file logger. Writes only to %LOCALAPPDATA%\TaskbarMonitor; size-capped; no network.
/// Callers (including the UI thread) only enqueue; a background thread does the file I/O, so logging can
/// never stall the taskbar. Repeated identical messages per key are suppressed.
/// </summary>
internal static class Log
{
    private const long MaxBytes = 512 * 1024;
    private const int MaxQueued = 1_000;
    private static readonly object Gate = new();
    private static readonly Dictionary<string, string> LastByKey = new();
    private static readonly ConcurrentQueue<string> Queue = new();
    private static readonly AutoResetEvent Signal = new(false);
    private static int _started;

    public static bool Verbose { get; set; }

    public static string Directory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TaskbarMonitor");

    public static void Info(string message) => Write("INFO", message);
    public static void Warn(string message) => Write("WARN", message);
    public static void Error(string message) => Write("ERROR", message);
    public static void Debug(string message) { if (Verbose) Write("DEBUG", message); }

    /// <summary>Logs only when the message for <paramref name="key"/> differs from the previous one.</summary>
    public static void Change(string key, string message, bool warn = false)
    {
        lock (Gate)
        {
            if (LastByKey.TryGetValue(key, out var last) && last == message) return;
            LastByKey[key] = message;
        }
        Write(warn ? "WARN" : "INFO", $"{key}: {message}");
    }

    private static void Write(string level, string message)
    {
        if (Queue.Count >= MaxQueued) return; // drop rather than grow without bound
        Queue.Enqueue($"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} [{level}] {message}{Environment.NewLine}");
        if (Interlocked.Exchange(ref _started, 1) == 0)
            new Thread(WriterLoop) { IsBackground = true, Name = "Log", Priority = ThreadPriority.BelowNormal }.Start();
        Signal.Set();
    }

    private static void WriterLoop()
    {
        string? path = null;
        while (true)
        {
            Signal.WaitOne(2_000);
            if (Queue.IsEmpty) continue;
            try
            {
                if (path is null)
                {
                    System.IO.Directory.CreateDirectory(Directory);
                    path = Path.Combine(Directory, "taskbarmonitor.log");
                }
                var fi = new FileInfo(path);
                if (fi.Exists && fi.Length > MaxBytes) File.Move(path, path + ".old", overwrite: true);

                using var w = new StreamWriter(path, append: true);
                while (Queue.TryDequeue(out var line)) w.Write(line);
            }
            catch
            {
                // Logging must never take the app down; drop what we could not write.
                while (Queue.TryDequeue(out _)) { }
            }
        }
    }

    /// <summary>Gives the writer a moment to flush at shutdown.</summary>
    public static void Flush(int timeoutMs = 500)
    {
        long end = Environment.TickCount64 + timeoutMs;
        while (!Queue.IsEmpty && Environment.TickCount64 < end) { Signal.Set(); Thread.Sleep(20); }
    }
}

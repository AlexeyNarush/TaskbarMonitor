using System.Runtime.InteropServices;

namespace TaskbarMonitor.Sensors;

/// <summary>
/// Read-only NVIDIA GPU monitoring through NVML (nvml.dll, shipped with the NVIDIA display driver).
///
/// Security: the library is loaded only by absolute path from %WINDIR%\System32 (admin-writable only),
/// with a fallback to the legacy NVSMI folder under Program Files. No search-path loading.
/// Only query functions are resolved; no NVML "set" functions are ever bound.
/// Must be used from a single (background) thread.
/// </summary>
internal sealed unsafe class NvmlGpuSensor : IDisposable
{
    [StructLayout(LayoutKind.Sequential)]
    private struct NvmlUtilization { public uint Gpu; public uint Memory; }

    [StructLayout(LayoutKind.Sequential)]
    private struct NvmlMemory { public ulong Total; public ulong Free; public ulong Used; }

    private const int NVML_SUCCESS = 0;
    private const int NVML_ERROR_NOT_SUPPORTED = 3;
    private const int NVML_TEMPERATURE_GPU = 0;
    private const long RetryInitMs = 15_000;

    private nint _lib;
    private nint _device;
    private bool _initialized;
    private long _nextInitTick;

    private delegate* unmanaged[Cdecl]<int> _init;
    private delegate* unmanaged[Cdecl]<int> _shutdown;
    private delegate* unmanaged[Cdecl]<int, byte*> _errorString;
    private delegate* unmanaged[Cdecl]<uint*, int> _getCount;
    private delegate* unmanaged[Cdecl]<uint, nint*, int> _getHandleByIndex;
    private delegate* unmanaged[Cdecl]<nint, byte*, uint, int> _getName;
    private delegate* unmanaged[Cdecl]<nint, int, uint*, int> _getTemperature;
    private delegate* unmanaged[Cdecl]<nint, NvmlUtilization*, int> _getUtilization;
    private delegate* unmanaged[Cdecl]<nint, NvmlMemory*, int> _getMemory;

    public string Name { get; private set; } = "";
    public string Status { get; private set; } = "not initialised";

    public void Poll(out Reading load, out Reading temp, out Reading vram)
    {
        if (!_initialized && !TryInitialize())
        {
            load = temp = vram = Reading.Fail(Status);
            return;
        }

        uint t;
        int rc = _getTemperature(_device, NVML_TEMPERATURE_GPU, &t);
        temp = rc == NVML_SUCCESS ? Reading.Ok(t) : Reading.Fail(Describe(rc));
        bool lost = NeedsReinit(rc);

        NvmlUtilization u;
        rc = _getUtilization(_device, &u);
        load = rc == NVML_SUCCESS ? Reading.Ok(u.Gpu) : Reading.Fail(Describe(rc));
        lost |= NeedsReinit(rc);

        NvmlMemory m;
        rc = _getMemory(_device, &m);
        vram = rc == NVML_SUCCESS ? Reading.Ok(m.Used, m.Total) : Reading.Fail(Describe(rc));
        lost |= NeedsReinit(rc);

        if (lost)
        {
            Log.Warn($"NVML: device/driver lost ({Describe(rc)}); will re-initialise");
            Shutdown();
            _nextInitTick = Environment.TickCount64 + 2_000;
        }
    }

    private bool TryInitialize()
    {
        if (Environment.TickCount64 < _nextInitTick) return false;
        _nextInitTick = Environment.TickCount64 + RetryInitMs;

        try
        {
            if (_lib == 0 && !LoadLibrary()) return false;

            int rc = _init();
            if (rc != NVML_SUCCESS) { Status = "nvmlInit: " + Describe(rc); Log.Change("NVML", Status, warn: true); return false; }

            uint count;
            rc = _getCount(&count);
            if (rc != NVML_SUCCESS || count == 0)
            {
                Status = rc != NVML_SUCCESS ? "device count: " + Describe(rc) : "no NVIDIA GPU found";
                _shutdown();
                Log.Change("NVML", Status, warn: true);
                return false;
            }

            nint dev;
            rc = _getHandleByIndex(0, &dev);
            if (rc != NVML_SUCCESS) { Status = "device handle: " + Describe(rc); _shutdown(); Log.Change("NVML", Status, warn: true); return false; }

            byte* nameBuf = stackalloc byte[96];
            Name = _getName(dev, nameBuf, 96) == NVML_SUCCESS ? Marshal.PtrToStringUTF8((nint)nameBuf) ?? "" : "NVIDIA GPU";

            _device = dev;
            _initialized = true;
            Status = "ok";
            Log.Change("NVML", $"ok, {count} device(s), using #0 '{Name}'");
            return true;
        }
        catch (Exception ex)
        {
            Status = "NVML error: " + ex.Message;
            Log.Change("NVML", Status, warn: true);
            return false;
        }
    }

    private bool LoadLibrary()
    {
        string[] candidates =
        {
            Path.Combine(Environment.SystemDirectory, "nvml.dll"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "NVIDIA Corporation", "NVSMI", "nvml.dll"),
        };

        foreach (var path in candidates)
        {
            if (!File.Exists(path)) continue;
            if (!NativeLibrary.TryLoad(path, out var lib)) continue;
            try
            {
                _init = (delegate* unmanaged[Cdecl]<int>)NativeLibrary.GetExport(lib, "nvmlInit_v2");
                _shutdown = (delegate* unmanaged[Cdecl]<int>)NativeLibrary.GetExport(lib, "nvmlShutdown");
                _errorString = (delegate* unmanaged[Cdecl]<int, byte*>)NativeLibrary.GetExport(lib, "nvmlErrorString");
                _getCount = (delegate* unmanaged[Cdecl]<uint*, int>)NativeLibrary.GetExport(lib, "nvmlDeviceGetCount_v2");
                _getHandleByIndex = (delegate* unmanaged[Cdecl]<uint, nint*, int>)NativeLibrary.GetExport(lib, "nvmlDeviceGetHandleByIndex_v2");
                _getName = (delegate* unmanaged[Cdecl]<nint, byte*, uint, int>)NativeLibrary.GetExport(lib, "nvmlDeviceGetName");
                _getTemperature = (delegate* unmanaged[Cdecl]<nint, int, uint*, int>)NativeLibrary.GetExport(lib, "nvmlDeviceGetTemperature");
                _getUtilization = (delegate* unmanaged[Cdecl]<nint, NvmlUtilization*, int>)NativeLibrary.GetExport(lib, "nvmlDeviceGetUtilizationRates");
                _getMemory = (delegate* unmanaged[Cdecl]<nint, NvmlMemory*, int>)NativeLibrary.GetExport(lib, "nvmlDeviceGetMemoryInfo");
                _lib = lib;
                Log.Info($"NVML loaded from {path}");
                return true;
            }
            catch (EntryPointNotFoundException ex)
            {
                Log.Warn($"NVML at {path} is missing an export: {ex.Message}");
                NativeLibrary.Free(lib);
            }
        }

        Status = "nvml.dll not found (NVIDIA driver not installed?)";
        Log.Change("NVML", Status, warn: true);
        return false;
    }

    private static bool NeedsReinit(int rc) => rc is 1 or 9 or 15 or 16 or 17 or 18 or 999;

    private string Describe(int rc)
    {
        if (rc == NVML_ERROR_NOT_SUPPORTED) return "not supported";
        try
        {
            if (_errorString != null)
            {
                var s = Marshal.PtrToStringUTF8((nint)_errorString(rc));
                if (!string.IsNullOrEmpty(s)) return s;
            }
        }
        catch { /* fall through */ }
        return $"NVML error {rc}";
    }

    private void Shutdown()
    {
        if (_initialized)
        {
            try { _shutdown(); } catch { /* ignore */ }
            _initialized = false;
            _device = 0;
        }
    }

    public void Dispose()
    {
        Shutdown();
        // The library is intentionally not freed: NVML keeps internal threads and unloading it while
        // any are alive is unsafe. The OS releases it at process exit.
    }
}

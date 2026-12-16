namespace TaskbarMonitor.Sensors;

/// <summary>
/// Owns all sensor sources and their background threads. The UI thread only calls <see cref="Current"/>,
/// which never blocks on hardware: a hung driver call shows up as stale readings, not as a frozen taskbar.
/// (This matters because the widget is a child of Explorer's taskbar window; see docs/ARCHITECTURE.md.)
/// </summary>
internal interface ISensorHub : IDisposable
{
    void Start();
    Snapshot Current { get; }
}

internal sealed class SensorHub : ISensorHub
{
    private const int IntervalMs = 1_000;

    private readonly object _gate = new();
    private readonly NativeCpuMemorySensor _native = new();
    private readonly NvmlGpuSensor _nvml = new();
    private readonly CpuTempPipeServer _cpuTemp = new();
    private readonly CancellationTokenSource _cts = new();

    private Reading _cpuLoad = Reading.None, _ram = Reading.None;
    private Reading _gpuLoad = Reading.None, _gpuTemp = Reading.None, _vram = Reading.None;
    private string _gpuName = "";

    public void Start()
    {
        StartWorker("NativeSensors", () =>
        {
            var cpu = _native.ReadCpuLoad();
            var ram = NativeCpuMemorySensor.ReadMemory();
            lock (_gate) { _cpuLoad = cpu; _ram = ram; }
        });

        StartWorker("NvmlSensors", () =>
        {
            _nvml.Poll(out var load, out var temp, out var vram);
            lock (_gate) { _gpuLoad = load; _gpuTemp = temp; _vram = vram; _gpuName = _nvml.Name; }
        }, cleanup: _nvml.Dispose); // NVML is only ever touched from its own thread

        _cpuTemp.Start();
    }

    public Snapshot Current
    {
        get
        {
            lock (_gate)
                return new Snapshot(_cpuLoad, _cpuTemp.Latest, _ram, _gpuLoad, _gpuTemp, _vram, _gpuName, _cpuTemp.Source);
        }
    }

    private void StartWorker(string name, Action poll, Action? cleanup = null)
    {
        var token = _cts.Token;
        var thread = new Thread(() =>
        {
            while (!token.IsCancellationRequested)
            {
                long start = Environment.TickCount64;
                try { poll(); }
                catch (Exception ex) { Log.Change(name, "poll failed: " + ex.Message, warn: true); }
                int elapsed = (int)(Environment.TickCount64 - start);
                token.WaitHandle.WaitOne(Math.Max(50, IntervalMs - elapsed));
            }
            try { cleanup?.Invoke(); } catch { /* best effort at shutdown */ }
        })
        { IsBackground = true, Name = name, Priority = ThreadPriority.BelowNormal };
        thread.Start();
    }

    public void Dispose()
    {
        // Workers observe cancellation and run their cleanup on their own thread; process exit does the rest.
        _cts.Cancel();
    }
}

/// <summary>Synthetic data for milestone 2/3 testing (--mock). Exercises fresh, stale and unavailable states.</summary>
internal sealed class MockSensorHub : ISensorHub
{
    private readonly long _t0 = Environment.TickCount64;
    private long _frozenCpuTempTick;

    public void Start() { }

    public Snapshot Current
    {
        get
        {
            double t = (Environment.TickCount64 - _t0) / 1000.0;
            int phase = (int)(t % 40);
            const double gib = 1024.0 * 1024 * 1024;

            Reading cpuTemp;
            if (phase < 30) { cpuTemp = Reading.Ok(45 + 10 * Math.Sin(t / 7)); _frozenCpuTempTick = cpuTemp.Tick; }
            else cpuTemp = new Reading(47.5, double.NaN, _frozenCpuTempTick, null); // stops updating -> stale

            var gpuTemp = (phase is >= 20 and < 26) ? Reading.Fail("mock: sensor unavailable") : Reading.Ok(65 + 20 * Math.Sin(t / 5)); // 45-85 °C: crosses the 80 °C red threshold

            return new Snapshot(
                CpuLoad: Reading.Ok(50 + 49 * Math.Sin(t / 3)),
                CpuTemp: cpuTemp,
                Ram: Reading.Ok((14 + 2 * Math.Sin(t / 11)) * gib, 32 * gib),
                GpuLoad: Reading.Ok(50 + 50 * Math.Sin(t / 4)),
                GpuTemp: gpuTemp,
                Vram: Reading.Ok((1.3 + Math.Sin(t / 9)) * gib, 8 * gib),
                GpuName: "Mock GPU",
                CpuTempSource: "mock");
        }
    }

    public void Dispose() { }
}

# Security and reliability review (milestone 8)

Scope: all source in `src/`, the scripts in `scripts/`, and the dependency set. This is a desk review of
code that has not yet been compiled or run (see TESTING.md). Findings marked **open** need you to confirm
something on the target machine.

## Requirements traceability

| Requirement | Status | Where / how |
|---|---|---|
| No WinRing0 | Met | LHM 0.9.6 uses PawnIO. `verify-build.ps1` fails on any shipped `.sys` and flags `WinRing0` strings for review (S3). |
| Don't disable Defender / Memory Integrity / driver policy | Met | Nothing in the code or scripts touches security settings. PawnIO is a signed driver that works with HVCI on. |
| No telemetry, analytics, network, auto-download | Met | No sockets or HTTP in either exe. Only `dotnet restore` reaches the network (nuget.org). Build CLI telemetry is turned off. Verify with TESTING R9. |
| No DLL injection into Explorer | Met | Only a child **window** owned by our process. No hooks, `CreateRemoteThread`, `SetWindowsHookEx`, or `WriteProcessMemory`. |
| No remote command execution | Met | The only IPC is a local named pipe, DACL current-user-only, carrying one-way numeric data. The elevated side never reads. |
| Minimal, pinned dependencies | Met | Main app: 0 packages. Helper: 1 package, exact version, lock file, source mapping. |
| No elevated actions without approval | Met | Only `scripts/install.ps1` / `uninstall.ps1` elevate (`#Requires -RunAsAdministrator`). Nothing auto-elevates or installs drivers. |
| Main app unprivileged | Met | `asInvoker` manifest. It never launches the helper. |
| Read-only hardware access | Met | NVML: only `Get*` functions are bound. LHM: CPU group only, `ISensor.Value` reads only, no `IControl`. (Zen SMN reads write an index register in PCI config space as part of how a read works; nothing writes to MSRs or SMU.) |
| Privileged access isolated | Met | A separate process with its own folder and runtime, plus a write-only pipe. |

## Findings

**S1 — The elevated helper inherits the user's environment (residual risk, accepted).**
The logon task runs as *you* with highest privileges, so user-writable environment variables
(for example `CORECLR_ENABLE_PROFILING`/`CORECLR_PROFILER_PATH`) could load code into the elevated process.
Mitigations already in place:
- The helper is self-contained, so `DOTNET_ROOT` and global runtime resolution are bypassed.
- `StartupHookSupport=false`.
- The binaries live in Program Files, so their files can't be replaced.

Microsoft does not treat same-user UAC elevation as a security boundary. Any user-level malware could
already prompt for or ride a UAC elevation, so this doesn't widen exposure much. If you want a hard
boundary, the alternative is a LocalSystem Windows service with a fixed environment, at the cost of more
install machinery. Not done, for simplicity.

**S2 — The helper binary location must be admin-only (fixed by design).** A logon task running with
highest privileges, pointed at a user-writable path, is a classic privilege-escalation path.
`install.ps1` copies to `%ProgramFiles%\TaskbarMonitor` and warns if `-InstallDir` is elsewhere. The
helper writes its log only to `CpuTempHelper\logs` inside that protected folder, never to `%LOCALAPPDATA%`,
which avoids symlink tricks against an elevated writer.

**S3 — Transitive LHM packages (resolved: three removed).** `verify-build` flagged the string `WinRing0` in
`RAMSPDToolkit-NDD.dll`. Findings, from the DLL and the LHM source at tag `v0.9.6` (commit `3d331e3`):
- RAMSPDToolkit-NDD ("no driver distributed") is a library for reading memory-module SPD over SMBus. It
  defines a *driver interface* (`IWinRing0Driver`, `IPawnIODriver`) that the host application must fill
  in. It contains no driver binary.
- The LHM source contains no `WinRing0` reference at all. LHM gives RAMSPDToolkit its own PawnIO-based
  driver (`RAMSPDToolkitDriver.cs`), so even LHM's memory monitoring never uses WinRing0.
- RAMSPDToolkit is used only by LHM's `MemoryGroup`/`DimmMemory`, DiskInfoToolkit only by `StorageGroup`,
  and BlackSharp.Core only by those two packages and storage code. None of this is reachable with only
  `IsCpuEnabled`.

Action taken: all three are excluded from the helper's output (`ExcludeAssets="all"`), so they cannot be
loaded into the elevated process. Mono.Posix stays, because LHM's `OpCode.Open()` always runs and refers to
it. HidSharp stays, because the always-used `Identifier` type refers to it. `verify-build.ps1` fails if an
excluded DLL reappears. The build runs the helper unelevated with `--selftest` and fails if LHM can't open
the CPU group without them. Re-check this list whenever LHM is upgraded.

**S4 — Pipe trust (mitigated).**
- Server: `PipeOptions.CurrentUserOnly`, one instance, inbound only.
- Each side checks the other's image path with `GetNamedPipe{Client,Server}ProcessId` +
  `QueryFullProcessImageName`.
- Lines are capped at 64 bytes, must be printable ASCII, and temperatures must be finite and within
  -40…150 °C.
- A same-user process could still squat the pipe name (denial of service, or receiving temperatures).
  That's harmless and logged.

**S5 — DLL planting (mitigated).**
- `DefaultDllImportSearchPaths(System32)` applies to all P/Invokes.
- NVML is loaded by absolute path only.
- `explorer.exe` (Open log folder) is started by absolute path, without the shell.

**S6 — Explorer stability (mitigated; inherent risk documented as U3).** The cross-process child window
shares an input queue with the taskbar. To keep that safe:
- The UI thread does no hardware, pipe or file I/O. Logging is queued to a background thread.
- The UI thread makes no cross-process `SendMessage` calls. `GetWindowRect`, `GetClassName` and
  `EnumChildWindows` don't send messages.
- The widget is created with `WS_EX_NOPARENTNOTIFY` and handles `WM_SETCURSOR`, `WM_MOUSEACTIVATE` and
  the mouse-wheel messages itself. For a child window, DefWindowProc would forward those to the parent,
  which here means a synchronous call into Explorer.
- Every window procedure catches all exceptions.
- Registry reads for the theme (every 10 s) are the only blocking calls left, and they're in-memory hive
  reads.

**S7 — Resource bounds.**
- The log file is capped at 512 KB, and the log queue at 1,000 lines.
- Repeated messages are de-duplicated.
- GDI objects are released whenever the DPI changes, and menus are destroyed after use.
- NVML init failures are rate-limited to one attempt every 15 s.
- Window creation failures back off up to 30 s.

**S8 — Stale or wrong data is never shown as fresh.** Every reading carries its own timestamp:
- More than 3.5 s old: dimmed, with `?`.
- More than 15 s old, or with an error: `N/A`.

A hung driver call therefore shows up as stale values instead of frozen numbers.

**S9 — Build supply chain (open, optional).** Package signature enforcement is described in
DEPENDENCIES.md but not on by default, because it requires a trusted-signer entry generated on your
machine.

**S10 — Compilation status (open).** The code was written without a compiler available. Expect a few
compile fixes on the first `build.ps1`.

**S11 — Distribution (added for 1.0.0).** Release binaries are built by GitHub Actions from the tagged
commit:
- The workflow uses only `actions/checkout` and `actions/setup-dotnet` (official GitHub actions) plus the
  runner's own `gh` CLI. There's no third-party release action.
- Checkout doesn't keep the token, and the job's write permission is used only by the tag-only release
  step.
- `SHA256SUMS.txt` accompanies every release.

The exe isn't code-signed, so SmartScreen may warn. Signing needs a certificate the project doesn't
have.

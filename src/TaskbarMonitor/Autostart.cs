using Microsoft.Win32;

namespace TaskbarMonitor;

/// <summary>Per-user "start with Windows" entry (HKCU\...\Run). Never touches machine-wide settings.</summary>
internal static class Autostart
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunValue = "TaskbarMonitor";

    public static bool IsEnabled()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey, writable: false);
            return key?.GetValue(RunValue) is string s && s.Length > 0;
        }
        catch { return false; }
    }

    /// <summary>Enables (pointing at this exe, plus optional arguments) or disables the entry.</summary>
    public static bool Set(bool enable, string extraArgs = "")
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey, writable: true);
            if (!enable)
            {
                key.DeleteValue(RunValue, throwOnMissingValue: false);
                Log.Info("Autostart removed");
                return true;
            }
            string cmd = $"\"{Environment.ProcessPath}\"" + (extraArgs.Length > 0 ? " " + extraArgs : "");
            key.SetValue(RunValue, cmd, RegistryValueKind.String);
            Log.Info($"Autostart set: {cmd}");
            return true;
        }
        catch (Exception ex)
        {
            Log.Error("Autostart change failed: " + ex.Message);
            return false;
        }
    }
}

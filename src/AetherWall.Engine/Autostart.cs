using AetherWall.Core;
using Microsoft.Win32;

namespace AetherWall.Engine;

/// <summary>
/// "Start with Windows", the plain per-user way: one value under HKCU\...\Run, the same place the
/// Startup tab of Task Manager lists. No service, no scheduled task, no administrator rights; turning
/// it off removes the value again. What starts is the engine (wallpapers and tray icon), never the window.
/// </summary>
public sealed class Autostart(string runKeyPath, string approvedKeyPath, string valueName)
{
    /// <summary>The real entry. A development profile (AETHERWALL_HOME) gets its own value name.</summary>
    public static Autostart Default { get; } = new(
        @"Software\Microsoft\Windows\CurrentVersion\Run",
        @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run",
        "AetherWall" + AppPaths.InstanceSuffix);

    public static string CommandFor(string exePath)
    {
        if (string.Equals(Path.GetFileName(exePath), EngineHost.NativeExeName, StringComparison.OrdinalIgnoreCase))
        {
            return $"\"{exePath}\"";
        }

        var dir = Path.GetDirectoryName(exePath);
        if (!string.IsNullOrEmpty(dir))
        {
            var nativeEngine = Path.Combine(dir, EngineHost.NativeExeName);
            if (File.Exists(nativeEngine))
            {
                return $"\"{nativeEngine}\"";
            }
        }

        return $"\"{exePath}\" {EngineHost.CommandLineSwitch}";
    }

    /// <summary>True when Windows will start AetherWall at sign-in.</summary>
    public bool IsEnabled()
    {
        using var run = Registry.CurrentUser.OpenSubKey(runKeyPath);
        if (run?.GetValue(valueName) is not string { Length: > 0 })
        {
            return false;
        }

        // Task Manager does not delete the entry when the user disables it there: it flags it here instead.
        using var approved = Registry.CurrentUser.OpenSubKey(approvedKeyPath);
        return approved?.GetValue(valueName) is not byte[] { Length: > 0 } flags || (flags[0] & 1) == 0;
    }

    public void Enable(string exePath)
    {
        using (var run = Registry.CurrentUser.CreateSubKey(runKeyPath))
        {
            run.SetValue(valueName, CommandFor(exePath), RegistryValueKind.String);
        }

        // The user just asked for it here: a "disabled" flag left behind by Task Manager must not win.
        using var approved = Registry.CurrentUser.OpenSubKey(approvedKeyPath, writable: true);
        approved?.DeleteValue(valueName, throwOnMissingValue: false);
    }

    public void Disable()
    {
        using (var run = Registry.CurrentUser.OpenSubKey(runKeyPath, writable: true))
        {
            run?.DeleteValue(valueName, throwOnMissingValue: false);
        }

        using var approved = Registry.CurrentUser.OpenSubKey(approvedKeyPath, writable: true);
        approved?.DeleteValue(valueName, throwOnMissingValue: false);
    }

    /// <summary>
    /// The portable .exe can be moved: if the entry exists but points somewhere else, point it here.
    /// Returns true when it had to be corrected. Does nothing when autostart is off.
    /// </summary>
    public bool RepairPath(string exePath)
    {
        using var run = Registry.CurrentUser.OpenSubKey(runKeyPath, writable: true);
        if (run?.GetValue(valueName) is not string current
            || string.Equals(current, CommandFor(exePath), StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        run.SetValue(valueName, CommandFor(exePath), RegistryValueKind.String);
        return true;
    }
}

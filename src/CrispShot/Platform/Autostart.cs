using System;
using Microsoft.Win32;

namespace CrispShot.Platform;

/// <summary>The HKCU Run value (PLAN rule 5: written only when the user turns on "Start with Windows").</summary>
public static class Autostart
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    public static string ValueName => AppInfo.Name;

    /// <summary>True when the Run value exists (it may point at an older copy of the exe; see
    /// <see cref="RegisteredCommand"/>).</summary>
    public static bool IsEnabled => RegisteredCommand != null;

    public static string? RegisteredCommand
    {
        get
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(RunKey, false);
                return key?.GetValue(ValueName) as string;
            }
            catch (Exception ex)
            {
                Log.Warn("Could not read the autostart registry value.", ex);
                return null;
            }
        }
    }

    public static string ExpectedCommand => "\"" + Paths.ExePath + "\"";

    /// <summary>True when the Run value points at this exe.</summary>
    public static bool PointsToThisExe =>
        string.Equals(RegisteredCommand?.Trim().Trim('"'), Paths.ExePath, StringComparison.OrdinalIgnoreCase);

    public static bool Set(bool enabled)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey);
            if (key == null) return false;
            if (enabled) key.SetValue(ValueName, ExpectedCommand, RegistryValueKind.String);
            else if (key.GetValue(ValueName) != null) key.DeleteValue(ValueName, false);
            Log.Info("Start with Windows " + (enabled ? "enabled." : "disabled."));
            return true;
        }
        catch (Exception ex)
        {
            Log.Error("Could not change the autostart registry value.", ex);
            return false;
        }
    }
}

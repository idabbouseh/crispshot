using System;
using CrispShot.Core.CommandLine;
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

    /// <summary>The quoted exe path plus <c>--autostart</c>, so a sign-in start stays in the tray.</summary>
    public static string ExpectedCommand => AutostartCommand.Build(Paths.ExePath);

    /// <summary>True when the Run value points at this exe.</summary>
    public static bool PointsToThisExe => AutostartCommand.PointsTo(RegisteredCommand, Paths.ExePath);

    /// <summary>Rewrites a Run value that starts this exe without <c>--autostart</c> (written by
    /// v0.1), which would otherwise open the main window at every sign-in. An entry for another
    /// copy is left alone; the settings page explains that one.</summary>
    public static void RepairIfNeeded()
    {
        string? command = RegisteredCommand;
        if (command == null || !AutostartCommand.PointsTo(command, Paths.ExePath) || AutostartCommand.HasAutostartFlag(command)) return;
        Log.Info("Adding the sign-in argument to the Start with Windows entry.");
        Set(true);
    }

    /// <summary>After this copy took over from an older one: an existing entry that starts the
    /// older copy is pointed at this exe. Nothing is added when there is no entry.</summary>
    public static void PointAtThisExe()
    {
        string? command = RegisteredCommand;
        if (command == null || (AutostartCommand.PointsTo(command, Paths.ExePath) && AutostartCommand.HasAutostartFlag(command))) return;
        Log.Info("Pointing the Start with Windows entry at this copy after taking over.");
        Set(true);
    }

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

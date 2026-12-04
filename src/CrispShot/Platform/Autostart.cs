using System;
using CrispShot.Core.CommandLine;
using CrispShot.Core.Packaging;
using Microsoft.Win32;

namespace CrispShot.Platform;

/// <summary>"Start with Windows". The portable exe uses the HKCU Run value (PLAN rule 5: written
/// only when the user turns it on); the Store package uses its manifest's startup task instead and
/// never reads or writes the Run value (<see cref="PackagedStartup"/>).</summary>
public static class Autostart
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    public static string ValueName => AppInfo.Name;

    /// <summary>True when the startup task is on (package) or the Run value exists (portable; it
    /// may point at an older copy of the exe, see <see cref="RegisteredCommand"/>).</summary>
    public static bool IsEnabled => PackageInfo.IsPackaged ? PackagedStartup.IsEnabled : RegisteredCommand != null;

    /// <summary>The switch's state for the settings page and the welcome: always changeable for
    /// the portable exe; for the package, Windows settings or policy may own it.</summary>
    public static StartupToggleState Toggle =>
        PackageInfo.IsPackaged ? PackagedStartup.Describe() : new StartupToggleState(IsEnabled, true, null);

    /// <summary>The Run value's command; always null for the Store package, which does not use it.</summary>
    public static string? RegisteredCommand => PackageInfo.IsPackaged ? null : RunValue;

    /// <summary>The Run value as stored in the registry, whatever the edition (self-test access).</summary>
    public static string? RunValue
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
    public static bool PointsToThisExe => PackageInfo.IsPackaged || AutostartCommand.PointsTo(RegisteredCommand, Paths.ExePath);

    /// <summary>Rewrites a Run value that starts this exe without <c>--autostart</c> (written by
    /// v0.1), which would otherwise open the main window at every sign-in. An entry for another
    /// copy is left alone; the settings page explains that one.</summary>
    public static void RepairIfNeeded()
    {
        if (!PackageInfo.Edition.UsesRunKey) return;
        string? command = RegisteredCommand;
        if (command == null || !AutostartCommand.PointsTo(command, Paths.ExePath) || AutostartCommand.HasAutostartFlag(command)) return;
        Log.Info("Adding the sign-in argument to the Start with Windows entry.");
        Set(true);
    }

    /// <summary>After this copy took over from an older one: an existing entry that starts the
    /// older copy is pointed at this exe. Nothing is added when there is no entry.</summary>
    public static void PointAtThisExe()
    {
        if (!PackageInfo.Edition.UsesRunKey) return;
        string? command = RegisteredCommand;
        if (command == null || (AutostartCommand.PointsTo(command, Paths.ExePath) && AutostartCommand.HasAutostartFlag(command))) return;
        Log.Info("Pointing the Start with Windows entry at this copy after taking over.");
        Set(true);
    }

    public static bool Set(bool enabled)
    {
        if (PackageInfo.Edition.UsesStartupTask) return PackagedStartup.Set(enabled);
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
